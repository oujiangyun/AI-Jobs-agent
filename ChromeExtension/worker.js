// 鱼泡直聘与 BOSS 直聘共用一个扩展：按当前站点连接不同的 WPF 通道，页面规则由 WPF 下发。
const pause = ms => new Promise(resolve => setTimeout(resolve, ms));

const platforms = {
  yupao: {
    channel: "yupao",
    origin: "https://www.yupao.com",
    home: "https://www.yupao.com/",
    jobPath: /^\/zhaogong\/\d+\/[\w-]+\.html$/,
    name: "鱼泡",
    isChatPath: path => path === "/chat/",
    inspect: inspectYupaoPage
  },
  boss: {
    channel: "boss",
    origin: "https://www.zhipin.com",
    home: "https://www.zhipin.com/",
    jobPath: /^\/job_detail\/[^/]+\.html$/,
    name: "BOSS 直聘",
    isChatPath: path => path === "/web/geek/chat" || path.startsWith("/web/geek/chat/"),
    sameTabChat: true,
    // BOSS 搜索列表右侧自带职位详情，不新开标签页：先选中卡片，再读右侧面板。
    inlineDetail: true,
    inspect: inspectBossPage
  }
};

const sessions = {
  yupao: { port: undefined, tabId: undefined },
  boss: { port: undefined, tabId: undefined }
};

function platformOf(address) {
  if (!address) return undefined;
  return Object.values(platforms).find(platform => address === platform.origin || address.startsWith(platform.origin + "/"));
}

function chatAddress(platform, address) {
  if (!address || !address.startsWith(platform.home)) return false;
  try { return platform.isChatPath(new URL(address).pathname); } catch { return false; }
}

chrome.action.onClicked.addListener(tab => {
  const platform = platformOf(tab.url);
  if (!platform) {
    chrome.tabs.create({ url: platforms.yupao.home });
    return;
  }
  connect(platform, tab.id);
});

function connect(platform, tabId) {
  const session = sessions[platform.channel];
  if (session.port) session.port.close();
  session.tabId = tabId;
  const connection = new WebSocket(`ws://127.0.0.1:39751/${platform.channel}`);
  session.port = connection;
  chrome.action.setBadgeText({ text: "…" });
  connection.onclose = () => {
    if (connection !== session.port) return;
    session.port = undefined;
    chrome.action.setBadgeText({ text: "×" });
    chrome.action.setTitle({ title: `${platform.name}连接已断开，请启动新版 WPF 后重新点击扩展` });
  };
  connection.onmessage = async event => {
    let response;
    try {
      const command = JSON.parse(event.data);
      if (command.operation === "ping") {
        chrome.action.setBadgeText({ text: "OK" });
        chrome.action.setTitle({ title: `已连接 AI Jobs Agent · ${platform.name}` });
        response = { ok: true };
      } else {
        response = await execute(platform, session, command);
      }
    } catch {
      response = { ok: false, message: `请检查${platform.name}标签页、登录状态和扩展权限。` };
    }
    if (connection === session.port && connection.readyState === WebSocket.OPEN)
      connection.send(JSON.stringify(response));
  };
}

async function execute(platform, session, command) {
  if (command.operation === "autoGreeting") return autoGreeting(platform, session, command);
  if (["inspect", "fillGreeting", "sendGreeting"].includes(command.operation)) {
    const connected = await chrome.tabs.get(session.tabId);
    const [active] = await chrome.tabs.query({ active: true, windowId: connected.windowId });
    if (platformOf(active?.url) !== platform)
      return { ok: false, blocked: true, message: "请在连接扩展的 Chrome 窗口切到目标岗位或对应会话。" };
    const sending = command.operation === "sendGreeting";
    if (sending && (command.tabId !== active.id || !command.documentId || !command.ticket))
      return { ok: false, blocked: true, message: "会话已切换，请重新核对。" };
    if (sending) return sendPreparedGreeting(platform, command, false);
    const result = await inspectTab(platform, active.id, command.operation, command);
    if (command.operation === "fillGreeting" && result.result.ok)
      return { ...result.result, tabId: active.id, documentId: result.documentId };
    return result.result;
  }
  if (command.operation === "openGreeting") {
    await openJob(platform, session, command.url);
    return { ok: true };
  }
  const detail = command.operation === "detail";
  if (!detail && command.operation !== "search") throw Error();
  if (detail && (!command.url.startsWith(platform.home) || !platform.jobPath.test(new URL(command.url).pathname))) throw Error();
  let tab;
  if (!detail || platform.inlineDetail) tab = await chrome.tabs.get(session.tabId);
  else tab = await chrome.tabs.create({ url: command.url, active: false });
  try {
    return await readPage(platform, session, command, tab, detail);
  } finally {
    if (detail && command.temporary && !platform.inlineDetail) {
      const current = await chrome.tabs.get(tab.id).catch(() => null);
      if (current && !current.active && current.url === command.url) await chrome.tabs.remove(tab.id);
    }
  }
}

async function openJob(platform, session, address) {
  const url = new URL(address);
  if (url.origin !== new URL(platform.home).origin || !platform.jobPath.test(url.pathname) || url.href !== url.origin + url.pathname)
    throw Error();
  const connected = await chrome.tabs.get(session.tabId);
  return chrome.tabs.create({ windowId: connected.windowId, url: url.href, active: true });
}

async function inspectTab(platform, id, mode, command, documentId) {
  const target = { tabId: id };
  if (documentId) target.documentIds = [documentId];
  const [result] = await chrome.scripting.executeScript({ target, func: platform.inspect, args: [mode, command, ""] });
  return result;
}

async function autoGreeting(platform, session, command) {
  const blocked = message => ({ ok: false, blocked: true, message });
  if (command.action !== "send_greeting" || !command.title || !command.company || !command.description ||
      typeof command.greeting !== "string" || !command.greeting.trim() ||
      command.greeting.length > 300 || /[\r\n]/.test(command.greeting))
    return blocked("请先核对岗位、公司、JD 和单行招呼语。");
  const job = await openJob(platform, session, command.url);
  const deadline = Date.now() + 12000;
  let entered = false;
  let jobDocument;
  let lastMessage = "未找到可核对的沟通入口。";
  while (Date.now() < deadline) {
    await pause(300);
    const tabs = await chrome.tabs.query({ windowId: job.windowId });
    const current = tabs.find(t => t.active);
    if (!current || (current.id !== job.id && (!entered || current.openerTabId !== job.id)))
      return { ok: false, blocked: !entered, message: "Chrome 已切换到其他标签，请核对会话。" };
    if (current.status !== "complete") continue;
    const chat = chatAddress(platform, current.url);
    if (current.url !== command.url && !(entered && chat))
      return { ok: false, blocked: !entered, message: "页面已跳转，请检查登录与验证状态。" };
    if (!entered) {
      const { result, documentId } = await inspectTab(platform, job.id, "startChat", command);
      if (result.clicked) {
        entered = true;
        jobDocument = documentId;
        lastMessage = "已点击沟通入口，未能核实对应会话。";
      } else if (result.message) return blocked(result.message);
      continue;
    }
    const { result, documentId } = await inspectTab(platform, current.id, "fillGreeting", command, chat ? undefined : jobDocument);
    if (result.ok && result.ticket && documentId) {
      await pause(350);
      return sendPreparedGreeting(platform, { ...command, tabId: current.id, documentId, ticket: result.ticket }, true);
    }
    if (result.message) lastMessage = result.message;
    // BOSS 点「立即沟通」后由同一标签页跳转会话，跳转完成前继续轮询。
    if (result.stop && !(platform.sameTabChat && !chat)) break;
  }
  return { ok: false, blocked: !entered, message: lastMessage };
}

async function sendPreparedGreeting(platform, command, entered) {
  const { tabId, documentId } = command;
  const active = await chrome.tabs.get(tabId);
  if (!active.active) return { ok: false, blocked: !entered, message: "会话已切换，请核对发送结果。" };
  const { result } = await inspectTab(platform, tabId, "sendGreeting", command, documentId);
  if (!result.clicked) return { ...result, blocked: !entered };
  // 只轮询原会话的状态，绝不重放发送动作。
  const deadline = Date.now() + 8000;
  while (Date.now() < deadline) {
    await pause(400);
    const check = await inspectTab(platform, tabId, "inspect", command, documentId);
    if (check.documentId !== documentId || !check.result.ok) break;
    if (check.result.receipt) return check.result;
  }
  return { ok: false, message: "已点击发送，未取得明确回执，请人工核对。" };
}

async function readPage(platform, session, command, tab, detail) {
  if (!detail && platform.jobPath.test(new URL(tab.url).pathname)) {
    tab = await chrome.tabs.create({ url: platform.home });
    session.tabId = tab.id;
    for (let i = 0; i < 20 && tab.status !== "complete"; i++) {
      await pause(250);
      tab = await chrome.tabs.get(session.tabId);
    }
  }
  let target = tab.id;
  const inspect = async (mode, baseline = "") => {
    const [result] = await chrome.scripting.executeScript({
      target: { tabId: target }, func: platform.inspect, args: [mode, command, baseline]
    });
    return result.result;
  };
  let baseline = "";
  if (!detail) {
    const start = await inspect("start");
    if (start.message) return start;
    baseline = start.baseline;
  }
  // 内嵌详情（BOSS）：先在当前列表页选中目标卡片，等右侧面板渲染出该岗位。
  if (detail && platform.inlineDetail) {
    for (let i = 0; i < 12; i++) {
      const current = await chrome.tabs.get(target);
      if (current.status !== "complete") { await pause(300); continue; }
      let selected;
      try { selected = await inspect("selectCard"); } catch { selected = undefined; }
      if (selected?.message) return selected;
      if (selected?.ok) break;
      await pause(450);
    }
  }
  const deadline = Date.now() + 15000;
  while (Date.now() < deadline) {
    await pause(350);
    const current = await chrome.tabs.get(target);
    if (current.status !== "complete") continue;
    try {
      const result = await inspect(command.operation, baseline);
      if (result.ok || result.message) return result;
    } catch {
      // 搜索后页面可能仍在切换。
    }
  }
  return { ok: false, message: detail
    ? platform.inlineDetail ? "未在搜索列表右侧核实到该岗位详情，请重新选中对应岗位卡片。" : "未找到可核对的职位详情，请查看新标签页。"
    : "未核实搜索结果，请检查关键词、城市和岗位列表。" };
}

function inspectYupaoPage(mode, command, baseline) {
  const { search, detail } = command.rules;
  const visible = el => el.getClientRects().length > 0 && getComputedStyle(el).visibility !== "hidden";
  const find = (root, rule) => [...root.querySelectorAll(rule)].filter(visible);
  const text = el => el?.innerText.trim() || "";
  const stop = message => ({ ok: false, stop: true, message });
  if (location.origin !== "https://www.yupao.com" || /\/web\/login/.test(location.pathname))
    return stop("请在 Chrome 完成鱼泡登录。");
  if (/安全验证|请完成验证|滑动验证|访问异常/.test(document.body.innerText))
    return stop("鱼泡要求人工验证，请在 Chrome 处理。");
  const app = command.rules.application;
  const chatOperation = ["inspect", "fillGreeting", "sendGreeting"].includes(mode);
  const jobPage = location.origin + location.pathname === command.url;
  if (chatOperation && !jobPage && location.pathname !== "/chat/")
    return stop("请先在目标岗位进入对应的鱼泡聊天页。");
  if (chatOperation && (location.pathname === "/chat/" || mode !== "inspect" ||
      find(document, "button, [role='button']").some(el => text(el) === app.chatSend))) {
    const send = find(document, "button, [role='button']").filter(el => text(el) === app.chatSend);
    const unknown = () => ({ ok: false, message: "请打开对应会话，核对公司、岗位和「查看职位」。" });
    if (send.length !== 1 || !command.company || !command.title ||
        !["send_resume", "send_greeting"].includes(command.action)) return unknown();
    const dialog = jobPage && send[0].closest("[role='dialog'], dialog[open]");
    let conversation = dialog || send[0].parentElement;
    while (!dialog && conversation && !find(conversation, app.controls).some(el => text(el) === app.chatJob))
      conversation = conversation.parentElement;
    if (!conversation || conversation === document.body || conversation === document.documentElement) return unknown();
    const lines = text(conversation).split("\n").map(s => s.trim()).filter(Boolean);
    const jobMarkers = lines.filter(s => s === app.chatJob).length;
    if (lines.includes("已投递简历") || lines.includes("仅沟通") ||
        jobMarkers > 1 || (!dialog && jobMarkers !== 1)) return unknown();
    const header = lines.slice(0, jobMarkers ? lines.indexOf(app.chatJob) + 1 : 2);
    const toolbar = lines.indexOf(app.chatResume, header.length);
    const messageEnd = toolbar < 0 && dialog ? lines.lastIndexOf(app.chatSend) : toolbar;
    if (!header.includes(command.company) || messageEnd < header.length) return unknown();
    const jobLinks = find(conversation, "a[href*='/zhaogong/']");
    if (jobLinks.some(link => link.origin + link.pathname !== command.url)) return unknown();
    const messages = lines.slice(header.length, messageEnd);
    if (toolbar < 0) {
      const editors = find(conversation, app.composer);
      if (editors.length !== 1) return unknown();
      const draftText = text(editors[0]);
      if (draftText && messages.at(-1) === draftText) messages.pop();
    }
    // 部分会话只在发起沟通后的职位卡片中显示岗位名。
    const starts = messages.flatMap((s, i) => /^(你向对方|对方向你)发起了沟通$/.test(s) ? [i] : []);
    if (starts.length > 1 || (!header.includes(command.title) &&
        (starts.length !== 1 || !messages.slice(starts[0] + 1, starts[0] + 7).includes(command.title))))
      return unknown();
    const actions = toolbar < 0 ? [app.chatSend] : [app.chatResume, app.chatSend];
    if (mode !== "inspect") {
      const draft = command.greeting;
      if (command.action !== "send_greeting" || typeof draft !== "string" || !draft.trim() ||
          draft.length > 300 || /[\r\n]/.test(draft)) return stop("请使用 300 字以内的单行招呼语。");
      if (messages.includes(draft)) return stop("会话已有相同内容，请核对历史消息。");
      if (command.operation === "autoGreeting" &&
          (messages.some(s => app.messageStates.includes(s)) || messages.some(s => /^您好，还在招人吗/.test(s))))
        return stop("会话已有发出消息或默认招呼语，请先核对，避免重复沟通。");
      const editors = find(conversation, app.composer);
      if (editors.length !== 1 || editors[0].disabled || editors[0].readOnly)
        return stop("未找到唯一可编辑的聊天框，请手动处理。");
      const editor = editors[0];
      const value = () => editor.tagName === "TEXTAREA" ? editor.value : editor.textContent;
      if (mode === "fillGreeting") {
        if (value().trim() && value() !== draft) return stop("聊天框已有其他内容，请先手动处理。");
        if (value() !== draft) {
          if (editor.tagName === "TEXTAREA")
            Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, "value").set.call(editor, draft);
          else editor.textContent = draft;
          editor.dispatchEvent(new InputEvent("input", { bubbles: true, inputType: "insertText", data: draft }));
        }
        if (!editor.isConnected || value() !== draft) return stop("聊天框内容未能核实，请手动处理。");
        const ticket = crypto.randomUUID();
        globalThis.yupaoDraft = { ticket, editor, button: send[0], header: header.join("\n"), draft,
          url: command.url, title: command.title, company: command.company };
        return { ok: true, ticket };
      }
      const prepared = globalThis.yupaoDraft;
      delete globalThis.yupaoDraft;
      if (!prepared || prepared.ticket !== command.ticket || prepared.editor !== editor ||
          prepared.button !== send[0] || prepared.header !== header.join("\n") ||
          prepared.url !== command.url || prepared.title !== command.title || prepared.company !== command.company ||
          prepared.draft !== draft || value() !== draft || send[0].disabled ||
          send[0].getAttribute("aria-disabled") === "true")
        return stop("会话、招呼语或发送按钮已变化，请重新核对。");
      send[0].click();
      return { ok: true, clicked: true };
    }
    let receipt = "";
    if (command.action === "send_resume" && messages.includes(app.attachmentReceipt))
      receipt = app.attachmentReceipt;
    if (command.action === "send_greeting" && command.greeting) {
      const index = messages.indexOf(command.greeting);
      if (index > 0 && index === messages.lastIndexOf(command.greeting) && app.messageStates.includes(messages[index - 1]))
        receipt = messages[index - 1];
    }
    return { ok: true, surface: "chat", actions, receipt };
  }
  if (mode === "detail" || mode === "inspect" || mode === "startChat") {
    if (mode !== "detail" && !jobPage)
      return stop("请切到本次审核的岗位或对应会话。");
    const headings = find(document, detail.title);
    const heading = headings[0];
    const title = text(heading);
    const lines = document.body.innerText.split("\n").map(s => s.trim()).filter(Boolean);
    const start = lines.indexOf(detail.heading);
    const end = lines.indexOf(detail.end, start + 1);
    if (start < 0 || end < 0 || !title) return mode === "inspect" ? stop("无法核实职位详情。") : {};
    const description = lines.slice(start + 1, end).filter(s => !/^(微信扫码分享|举报)$/.test(s)).join("\n");
    const field = label => {
      const line = lines.find(value => value.startsWith(label));
      return line?.slice(label.length).replace(/^[：:\s]+/, "") || "";
    };
    const companies = find(document, detail.company).filter(el => !el.closest("nav,header"))
      .map(text).filter(s => s && !/^(公司|公司简介|公司介绍|查看更多公司)$/.test(s));
    const company = lines.slice(end + 1).find(s => /(?:有限公司|集团|工作室|事务所)$/.test(s)) || companies[0] || "";
    const locationText = field(detail.locationLabel) || field("工作地址") ||
      lines.find(s => /^[\u4e00-\u9fa5]{2,8}[·•](?:[^\s]+区|[^\s]+县)/.test(s)) || "";
    const salary = field(detail.salaryLabel) || lines.slice(0, start).find(s => /\d.*\/(月|天|年|小时)/.test(s)) || "";
    const labels = [...app.resume, ...app.greeting];
    const controls = find(document, app.controls)
      .filter(el => heading.compareDocumentPosition(el) & Node.DOCUMENT_POSITION_FOLLOWING)
      .filter(el => labels.includes(text(el)) && lines.slice(0, start).includes(text(el)));
    const actions = [...new Set(controls.map(text))];
    if (mode === "startChat") {
      if (title !== command.title || company !== command.company || description !== command.description)
        return stop("岗位、公司或 JD 已变化，请重新读取并审核。");
      if (document.visibilityState !== "visible" || find(document, "[role='dialog'], dialog[open]").length)
        return stop("页面存在弹窗或不在前台，请人工核对。");
      // 同一个入口可能由嵌套节点和吸顶栏重复渲染，只接受一个实际可点的目标。
      const entries = controls.filter(el => app.greeting.includes(text(el)) &&
        (!headings[1] || (el.compareDocumentPosition(headings[1]) & Node.DOCUMENT_POSITION_FOLLOWING)));
      if (!entries.length) return {};
      const candidates = entries.filter(el => !entries.some(other => el !== other && el.contains(other)))
        .filter(el => {
          if (el.closest("[disabled], [aria-disabled='true'], [inert]")) return false;
          const rect = el.getBoundingClientRect();
          const hit = document.elementFromPoint(rect.left + rect.width / 2, rect.top + rect.height / 2);
          return hit && el.contains(hit);
        });
      if (candidates.length !== 1)
        return stop("无法定位唯一可用的「免费聊」入口，请人工核对。");
      candidates[0].click();
      return { ok: true, clicked: true };
    }
    if (mode === "inspect") {
      if (title !== command.title || !command.company || company !== command.company || !description)
        return stop("岗位标题、公司或职位详情无法核对，请重新读取 JD。");
      return { ok: true, surface: "detail", actions };
    }
    return description ? { ok: true, title, description, company, location: locationText, salary, actions,
      url: location.origin + location.pathname } : {};
  }
  const inputs = find(document, search.input).filter(el => !el.disabled && !el.readOnly);
  const links = find(document, search.links).filter(a => a.origin === location.origin && /^\/zhaogong\/\d+\/[\w-]+\.html$/.test(a.pathname));
  const fingerprint = links.map(a => a.pathname).join("|");
  if (mode === "start") {
    if (!inputs.length) return stop("当前页面没有可用的职位搜索框。");
    const buttons = find(document, search.button).filter(el => text(el) === "搜索" && !inputs.some(input => el.contains(input)));
    const leaves = buttons.filter(el => !buttons.some(other => other !== el && el.contains(other)));
    const pairs = inputs.flatMap(input => {
      let parent = input.parentElement;
      while (parent && !leaves.some(button => parent.contains(button))) parent = parent.parentElement;
      const choices = leaves.filter(button => parent?.contains(button));
      return choices.length === 1 ? [{ input, button: choices[0] }] : [];
    });
    if (pairs.length !== 1) return stop("请在鱼泡职位搜索页选择唯一的搜索框和按钮。");
    const { input, button } = pairs[0];
    input.focus();
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value").set.call(input, command.keyword);
    input.dispatchEvent(new Event("input", { bubbles: true }));
    setTimeout(() => button.click(), 150);
    return { baseline: fingerprint };
  }
  if (!inputs.some(input => input.value.trim() === command.keyword) || !fingerprint || fingerprint === baseline) return {};
  const jobs = new Map();
  for (const link of links) {
    const url = link.origin + link.pathname;
    const title = text(find(link, search.title)[0]) || text(link).split("\n")[0];
    if (!title || title.length > 100) continue;
    let card = link;
    while (card.parentElement && find(card.parentElement, search.links).length === 1 && text(card.parentElement).length < 800)
      card = card.parentElement;
    const lines = text(card).split("\n").map(s => s.trim()).filter(Boolean);
    const company = text(find(card, search.company)[0]) || lines.find(s => /(?:有限公司|集团|工作室|事务所)$/.test(s)) || "";
    const locationText = text(find(card, search.location)[0]) || lines.find(s => /^[\u4e00-\u9fa5]{2,8}[·•]/.test(s)) || "";
    if (command.city && !locationText.includes(command.city)) continue;
    const salary = text(find(card, search.salary)[0]) || text(link).match(/\d[\d.千万元Kk~～–—-]*\/(?:月|天|小时|年)/)?.[0] || "";
    jobs.set(url, { url, title, company, location: locationText, salary });
    if (jobs.size >= command.limit) break;
  }
  if (!jobs.size) return stop("未找到能核对的岗位，请检查鱼泡当前城市和列表。");
  return { ok: true, jobs: [...jobs.values()] };
}

function inspectBossPage(mode, command, baseline) {
  const { search, detail } = command.rules;
  const app = command.rules.application;
  const origin = "https://www.zhipin.com";
  const visible = el => el.getClientRects().length > 0 && getComputedStyle(el).visibility !== "hidden";
  const find = (root, rule) => rule ? [...root.querySelectorAll(rule)].filter(visible) : [];
  const text = el => el?.innerText.trim() || "";
  const linesOf = root => text(root).split("\n").map(s => s.trim()).filter(Boolean);
  const stop = message => ({ ok: false, stop: true, message });
  const unknown = () => ({ ok: false, message: "请打开对应会话，核对公司、岗位和职位卡片。" });
  if (location.origin !== origin) return stop("请在 Chrome 打开 BOSS 直聘页面。");
  if (/^\/web\/user\//.test(location.pathname) || /\/login/.test(location.pathname))
    return stop("请在 Chrome 完成 BOSS 直聘登录。");
  if (/安全验证|请完成验证|滑动验证|访问异常|账号异常/.test(document.body.innerText))
    return stop("BOSS 直聘要求人工验证，请在 Chrome 处理。");
  const chatPage = location.pathname === "/web/geek/chat" || location.pathname.startsWith("/web/geek/chat/");
  const jobPage = location.origin + location.pathname === command.url;

  // 沟通面板：输入框向上找到同时包含发送按钮和职位卡片的容器。
  const chatSurface = () => {
    const editors = find(document, app.composer).filter(el => !el.disabled && !el.readOnly);
    if (editors.length !== 1) return null;
    const sends = root => find(root, app.controls).filter(el => text(el) === app.chatSend);
    let panel = editors[0].parentElement;
    while (panel && panel !== document.body &&
           !(sends(panel).length && find(panel, "a[href*='job_detail']").length)) panel = panel.parentElement;
    if (!panel || panel === document.body) return null;
    const buttons = sends(panel);
    const leaves = buttons.filter(el => !buttons.some(other => other !== el && el.contains(other)));
    if (leaves.length !== 1) return null;
    return { editor: editors[0], send: leaves[0], panel };
  };

  const chat = surface => {
    const { editor, send, panel } = surface;
    const value = () => editor.tagName === "TEXTAREA" ? editor.value : editor.textContent;
    const stamp = () => linesOf(panel).slice(0, 2).join("|");
    if (!command.company || !command.title) return unknown();
    const jobLinks = find(panel, "a[href*='job_detail']").filter(link =>
      link.origin === origin && /^\/job_detail\/[^/]+\.html$/.test(link.pathname));
    if (!jobLinks.length || jobLinks.some(link => link.origin + link.pathname !== command.url)) return unknown();
    const panelLines = linesOf(panel);
    if (!panelLines.some(line => line.includes(command.company)) ||
        !panelLines.some(line => line.includes(command.title))) return unknown();
    const editorText = value().trim();
    const messages = editorText ? panelLines.filter(line => line !== editorText) : panelLines;
    if (mode !== "inspect") {
      const draft = command.greeting;
      if (command.action !== "send_greeting" || typeof draft !== "string" || !draft.trim() ||
          draft.length > 300 || /[\r\n]/.test(draft)) return stop("请使用 300 字以内的单行招呼语。");
      if (messages.includes(draft)) return stop("会话已有相同内容，请核对历史消息。");
      if (editorText && editorText !== draft) return stop("聊天框已有其他内容，请先手动处理。");
      if (mode === "fillGreeting") {
        if (value() !== draft) {
          editor.focus();
          let inserted = false;
          try { inserted = document.execCommand("insertText", false, draft); } catch { inserted = false; }
          if (!inserted || value() !== draft) {
            if (editor.tagName === "TEXTAREA")
              Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, "value").set.call(editor, draft);
            else editor.textContent = draft;
            editor.dispatchEvent(new InputEvent("input", { bubbles: true, inputType: "insertText", data: draft }));
          }
        }
        if (!editor.isConnected || value() !== draft) return stop("聊天框内容未能核实，请手动处理。");
        const ticket = crypto.randomUUID();
        globalThis.bossDraft = { ticket, editor, button: send, stamp: stamp(), draft,
          url: command.url, title: command.title, company: command.company };
        return { ok: true, ticket };
      }
      const prepared = globalThis.bossDraft;
      delete globalThis.bossDraft;
      // 会话组件可能重渲染输入框，只要原节点仍在文档且内容、按钮和会话都对得上就允许一次点击。
      if (!prepared || prepared.ticket !== command.ticket || !prepared.editor.isConnected ||
          !prepared.button.isConnected || prepared.stamp !== stamp() ||
          prepared.url !== command.url || prepared.title !== command.title || prepared.company !== command.company ||
          prepared.draft !== draft || value() !== draft || send.disabled ||
          send.getAttribute("aria-disabled") === "true")
        return stop("会话、招呼语或发送按钮已变化，请重新核对。");
      send.click();
      return { ok: true, clicked: true };
    }
    let receipt = "";
    if (command.action === "send_greeting" && command.greeting) {
      const current = linesOf(panel).filter(line => line !== value().trim());
      const greetingLines = current.filter(line => line === command.greeting).length;
      if (greetingLines === 1 && !value().trim()) receipt = app.receipt;
    }
    return { ok: true, surface: "chat", actions: [app.chatSend], receipt };
  };

  // 列表页右侧详情面板：找到同时包含目标岗位标题和 JD 的容器。
  const panelRootFor = titleText => {
    if (!titleText) return null;
    for (const node of find(document, detail.description)) {
      let parent = node;
      while (parent && parent !== document.body) {
        if (find(parent, detail.title).map(text).includes(titleText)) return parent;
        parent = parent.parentElement;
      }
    }
    return null;
  };

  const detailCore = kind => {
    // 岗位详情页直接读整页；列表页只读右侧属于目标岗位的面板。
    const inline = !jobPage;
    const root = inline ? panelRootFor(globalThis.bossTarget || "") : document;
    if (!root) return {};
    const titles = find(root, detail.title).map(text).filter(s => s && s.length <= 100);
    const title = titles[0] || "";
    const description = [...new Set(find(root, detail.description).map(text).filter(Boolean))].join("\n").trim();
    const companies = find(root, detail.company).map(text)
      .filter(s => s && !/^(公司|公司简介|公司介绍|查看更多公司)$/.test(s));
    const company = companies[0] || "";
    const bodyLines = linesOf(root === document ? document.body : root);
    const field = label => {
      const line = bodyLines.find(value => value.startsWith(label));
      return line?.slice(label.length).replace(/^[：:\s]+/, "") || "";
    };
    const locationText = text(find(root, detail.location)[0]) || field(detail.locationLabel) ||
      bodyLines.find(line => /^[\u4e00-\u9fa5]{2,8}[·•](?:[^\s]+区|[^\s]+县)$/.test(line)) || "";
    const salary = text(find(root, detail.salary)[0]) || field(detail.salaryLabel) ||
      bodyLines.slice(0, 40).find(line => /^\d+(?:\.\d+)?[-~]\d+(?:\.\d+)?[Kk元]/.test(line)) || "";
    const labels = [...app.resume, ...app.greeting];
    const actions = [...new Set(find(root, app.controls).filter(el => labels.includes(text(el))).map(text))];
    if (kind === "detail")
      return title && description ? { ok: true, title, description, company, location: locationText, salary, actions,
        url: inline ? command.url : location.origin + location.pathname } : {};
    if (!command.title || title !== command.title || !command.company || company !== command.company || !description)
      return stop("岗位、公司或 JD 无法核对，请重新读取并审核。");
    if (command.description && description !== command.description)
      return stop("岗位 JD 已变化，请重新读取并审核。");
    if (kind === "inspect") return { ok: true, surface: "detail", actions };
    if (document.visibilityState !== "visible" || find(document, "[role='dialog'], dialog[open]").length)
      return stop("页面存在弹窗或不在前台，请人工核对。");
    // 同一个入口可能由侧栏和吸顶栏重复渲染，只接受一个实际可点的目标。
    const entries = find(document, app.controls).filter(el => app.greeting.includes(text(el)));
    if (!entries.length) return {};
    const candidates = entries.filter(el => !entries.some(other => other !== el && el.contains(other)))
      .filter(el => {
        if (el.closest("[disabled], [aria-disabled='true'], [inert]")) return false;
        const rect = el.getBoundingClientRect();
        const hit = document.elementFromPoint(rect.left + rect.width / 2, rect.top + rect.height / 2);
        return hit && el.contains(hit);
      });
    if (candidates.length !== 1)
      return stop("无法定位唯一可用的「立即沟通」入口，请人工核对。");
    candidates[0].click();
    return { ok: true, clicked: true };
  };

  if (mode === "selectCard") {
    if (jobPage) return { ok: true };
    const panelTitle = () => find(document, detail.title).map(text).filter(s => s && s.length <= 100)[0] || "";
    const links = find(document, search.links).filter(a => a.origin + a.pathname === command.url);
    if (!links.length) return stop("请在 BOSS 直聘搜索结果页选中目标岗位卡片。");
    const cardTitle = text(find(links[0], search.title)[0]) || text(links[0]).split("\n")[0] || "";
    if (!cardTitle) return stop("未能核对岗位卡片标题。");
    globalThis.bossTarget = cardTitle;
    if (panelTitle() === cardTitle && find(document, detail.description).length) return { ok: true };
    links[0].scrollIntoView({ block: "center" });
    links[0].click();
    // 右侧面板可能异步渲染，交给外层轮询继续核查。
    return { ok: false, selected: true };
  }
  if (mode === "detail") return detailCore("detail");
  if (mode === "startChat") {
    if (!jobPage) return stop("请切到本次审核的岗位。");
    return detailCore("startChat");
  }
  if (["inspect", "fillGreeting", "sendGreeting"].includes(mode)) {
    const surface = chatSurface();
    if (surface) return chat(surface);
    if (mode === "inspect" && jobPage) return detailCore("inspect");
    return stop(chatPage ? "未能核实当前会话对应的岗位，请人工核对。" : "请先在目标岗位进入对应的 BOSS 会话。");
  }

  const inputs = find(document, search.input).filter(el => !el.disabled && !el.readOnly);
  const links = find(document, search.links).filter(a => a.origin === origin && /^\/job_detail\/[^/]+\.html$/.test(a.pathname));
  const fingerprint = links.map(a => a.pathname).join("|");
  if (mode === "start") {
    if (!inputs.length) return stop("当前页面没有可用的职位搜索框。");
    const buttons = find(document, search.button).filter(el => text(el) === "搜索" && !inputs.some(input => el.contains(input)));
    const leaves = buttons.filter(el => !buttons.some(other => other !== el && el.contains(other)));
    const pairs = inputs.flatMap(input => {
      let parent = input.parentElement;
      while (parent && !leaves.some(button => parent.contains(button))) parent = parent.parentElement;
      const choices = leaves.filter(button => parent?.contains(button));
      return choices.length === 1 ? [{ input, button: choices[0] }] : [];
    });
    const pair = pairs.length === 1 ? pairs[0] : inputs.length === 1 ? { input: inputs[0], button: null } : null;
    if (!pair) return stop("请在 BOSS 直聘职位搜索页选择唯一的搜索框和按钮。");
    const { input, button } = pair;
    input.focus();
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value").set.call(input, command.keyword);
    input.dispatchEvent(new Event("input", { bubbles: true }));
    // 部分版本只有搜索图标没有文字按钮，退化为回车触发搜索。
    setTimeout(() => button ? button.click() :
      input.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", code: "Enter", keyCode: 13, which: 13, bubbles: true })), 150);
    return { baseline: fingerprint };
  }
  if (!inputs.some(input => input.value.trim() === command.keyword) || !fingerprint || fingerprint === baseline) return {};
  const jobs = new Map();
  for (const link of links) {
    const url = link.origin + link.pathname;
    const title = text(find(link, search.title)[0]) || text(link).split("\n")[0];
    if (!title || title.length > 100) continue;
    let card = link;
    while (card.parentElement && find(card.parentElement, search.links).length === 1 && text(card.parentElement).length < 800)
      card = card.parentElement;
    const cardLines = linesOf(card);
    const company = text(find(card, search.company)[0]) ||
      cardLines.find(s => /(?:有限公司|集团|工作室|事务所)$/.test(s)) || "";
    const locationText = text(find(card, search.location)[0]) || cardLines.find(s => /^[\u4e00-\u9fa5]{2,8}[·•]/.test(s)) || "";
    if (command.city && !locationText.includes(command.city)) continue;
    const salary = text(find(card, search.salary)[0]) ||
      text(link).match(/\d+(?:\.\d+)?[-~]\d+(?:\.\d+)?[Kk元](?:·\d+薪)?/)?.[0] || "";
    jobs.set(url, { url, title, company, location: locationText, salary });
    if (jobs.size >= command.limit) break;
  }
  if (!jobs.size) return stop("未找到能核对的岗位，请检查 BOSS 直聘当前城市和列表。");
  return { ok: true, jobs: [...jobs.values()] };
}
