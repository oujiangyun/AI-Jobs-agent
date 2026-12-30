# 桌面 AI 操作 AI Jobs Agent CLI

本文供 Codex、豆包等能运行本机命令的桌面 AI 使用。目标是让 AI 通过结构化 JSON 控制正在运行的 WPF 应用；WPF 是浏览器和登录会话的所有者。

## 先确认运行模式

当前 CLI 同时保留两种模式，不能混为一谈：

- **WPF 控制模式（优先）**：`app status` 与 `execute` 通过 Windows Named Pipe 调用当前用户运行的 WPF。浏览器、登录态和页面都属于 WPF。
- **独立浏览器旧模式**：`browser login/open/session/snapshot` 及原岗位/投递命令由 CLI 自己启动 Playwright 浏览器；它与 WPF 不是同一个浏览器，也不共享 WPF 登录态。
- **公开 ATS 发现（离线）**：`jobs discover` 直接走 HTTP 拉取 Greenhouse / Lever 的公开岗位板，不需要 WPF、不打开浏览器、不需要登录态；它只产出岗位线索，没有投递能力。

开始前运行：

```powershell
cd F:\WorkSpace\Repos\AI-Jobs-agent\resume-cli
$cli = ".\resume-cli.cmd"
& $cli capabilities
& $cli app status
```

`capabilities` 是本机版本实际支持操作的来源。只有当 `app status` 返回 `SUCCESS` 时，才能继续使用 WPF 控制模式。返回 `APP_NOT_RUNNING` 时，请用户启动包含本地控制服务的新版本 WPF；不要悄悄切到独立浏览器模式，也不要重复打开多个浏览器会话。

## 统一请求方式

首次安装或移动目录后，可在 WPF 关闭时运行 `find-jobs-cli.ps1 -Register -CliPath <resume-cli.cmd 路径>`，登记当前 Windows 用户的 CLI 路径。连接后可调用 `app.capabilities` 核对当前 WPF 支持的操作，用 `health.check` 查看浏览器、登录、地区弹窗和授权状态。

所有 WPF 操作使用 UTF-8 JSON 对象，经 `execute --input-file` 传递。用唯一 `requestId`，协议版本为 `1.0`：

```json
{
  "schemaVersion": "1.0",
  "requestId": "req_20261013_001",
  "operation": "auth.status",
  "arguments": { "sourceId": "zhilian" }
}
```

```powershell
& $cli execute --input-file .\request.json
```

也可以用 `execute --stdin` 并将完整 JSON 写入标准输入。不要把 JSON 拼接到复杂的命令行引号中。只解析标准输出的 JSON；不要依赖自然语言日志或退出码作为业务结果。每次调用都检查 JSON 中的 `status`、`error.code`、`data` 和 `allowedActions`。

## 当前 WPF 支持的操作

| `operation` | `arguments` | 用途 |
|---|---|---|
| `app.status` | `{}` | 查询 WPF/控制服务与会话 ID |
| `browser.status` | `{}` | 查询浏览器是否就绪及当前页 |
| `browser.window.status` | `{}` | 检查当前 WPF 子进程树中的 Chromium 窗口、浏览器进程、Playwright 连接和活跃页面；不启动或关闭浏览器 |
| `browser.snapshot` | `{}` | 获取当前页面安全摘要和字段信息 |
| `browser.open` | `{"sourceId":"zhilian"}`，或 `{"sourceId":"zhilian","url":"https://www.zhaopin.com/"}` | 打开支持平台的页面 |
| `browser.close` | `{"confirmClose":true}` | 明确关闭 WPF 浏览器 |
| `auth.status` | `{"sourceId":"zhilian"}` | 查询登录状态 |
| `auth.login.start` | `{"sourceId":"zhilian"}` | 在 WPF 可见浏览器打开登录页面 |
| `jobs.search` | `{"sourceId":"zhilian","keyword":"AI Agent","city":"广州","maxResults":15}` | 搜索并返回含稳定 `jobId` 的岗位卡片 |
| `jobs.location.set` | `{"sourceId":"zhilian","location":{"city":"广州","district":"番禺"}}` | 设置并核验地区，返回 `verified` 和地区参数。地区弹窗失败时由 WPF 恢复一次 |
| `jobs.detail` | `{"jobId":"zhilian_..."}` 或 `{"resultRef":"result_..."}` | 回源并核对 JD，`descriptionSource` 表示来源。只有取得非空 JD 才可记录投递决定 |
| `jobs.match` | `{"jobId":"zhilian_..."}` | 可选。用户指定使用 WPF 匹配时，用 WPF 已保存的画像判断岗位，返回 `Matched`、`NeedsReview` 或 `NotMatched` 及 `reason` |
| `application.decide` | `{"jobId":"zhilian_...","decision":"apply","reason":"..."}` | 保存 AI 的筛选决定；`apply` 只允许继续准备，不会对外投递 |
| `application.cancel` | `{"applicationId":"app_..."}` | 取消待人工确认的申请，可在取消后重新准备 |
| `application.prepare` | `{"jobId":"zhilian_..."}` | 检查登录、岗位和投递按钮，打开 WPF 人工审核窗口 |
| `application.waitForDecision` | `{"applicationId":"app_...","timeout":60}` | 提醒 WPF 将当前审核窗置前，最多等待 1–120 秒。超时仍待审时返回 `timedOut:true` |
| `application.status` | `{"applicationId":"app_..."}` 或 `{"jobId":"zhilian_..."}` | 查询申请记录、人工审批及提交结果 |
| `application.submit` | `{"applicationId":"app_..."}` | 执行已由 WPF 逐条批准或临时授权的投递动作 |

浏览器状态查询示例：

```json
{
  "schemaVersion": "1.0",
  "requestId": "req_browser_window_status",
  "operation": "browser.window.status",
  "arguments": {}
}
```

关键字段：`windowOpen` 表示 WPF 子进程树中是否有可见 Chromium 窗口，`playwrightConnected` 表示自动化控制连接是否正常，`pageOpen` / `pageCount` 表示当前运行时可枚举的标签页，`browserReady` 表示 CLI 当前主页面可操作。若窗口开着而 `browserReady=false`，不要重复启动浏览器；页面控制需人工检查或恢复。

登录和浏览器操作支持来源：`zhilian`、`job51`、`yupao`、`boss`。鱼泡和 BOSS 直聘通过 Chrome 扩展搜索、读取 JD 和发起沟通，详见下节。智联搜索支持传入 `location: {"city":"广州","district":"番禺"}`，区县可省略。WPF 负责打开地区弹窗、操作并核验选择，返回 `actualLocation`；无法核验时返回 `LOCATION_NOT_CONFIRMED`，并指出阶段。旧 `city` 参数继续兼容，不能与 `location` 同时传。两者都省略时沿用当前页面地区。每次默认最多返回 15 条（上限 30）。搜索通过智联当前页面表单发起：接受 `/sou/` 搜索路由，或智联在 `/jobs/` 页面内更新且可核验的岗位卡片集合；后一种情况还要求搜索词仍在搜索框中，并逐条核验关键词和岗位城市。只有获得可识别的智联岗位详情链接才会返回和保存岗位 ID。若页面未变化、卡片/城市无法核验或平台要求验证，会返回 `NEEDS_HUMAN`，不会把首页推荐误报为搜索结果。搜索不会投递。投递 V1 使用智联账号当前默认在线简历，不会上传 CLI 本地简历文件。显式 `browser.open.url` 必须是支持平台的 HTTPS 地址。遇到 `UNSUPPORTED_SOURCE`、`UNSUPPORTED_CITY`、`UNSUPPORTED_ACTION` 或参数校验失败时，读取错误并停止，不要尝试未声明的接口。

外部 AI 默认根据用户授权提供的简历信息和 JD 自行判断，再通过 `application.decide` 保存结论和理由。WPF 可以独立使用自己的画像和模型进行匹配。

## 鱼泡 / BOSS 直聘 Chrome 扩展

启动新版 WPF，在普通 Chrome 的 `chrome://extensions/` 开启开发者模式，加载项目下的 `ChromeExtension` 目录。已安装时点击扩展的刷新按钮，确认版本为 0.8.0。打开鱼泡首页（`https://www.yupao.com/`）或 BOSS 直聘（`https://www.zhipin.com/`），点击扩展图标，等待 OK。同一个扩展按当前站点连接本机 WebSocket：鱼泡为 `ws://127.0.0.1:39751/yupao`，BOSS 直聘为 `ws://127.0.0.1:39751/boss`，两条通道互不影响。

- `auth.status` 传入 `{"sourceId":"yupao"}` 或 `{"sourceId":"boss"}`。`chromeConnected` 表示扩展已连接，登录状态由用户在 Chrome 中确认。两个平台都使用独立于 WPF Chromium 的 Chrome 标签页。
- `jobs.search` 传入 `{"sourceId":"yupao","keyword":"AI","maxResults":5}`，BOSS 直聘把 `sourceId` 换成 `boss`。可选的 `city` 只过滤当前列表，地区由用户在对应网站页面设置。BOSS 直聘搜索结果只接受 `/job_detail/{id}.html` 链接。
- `jobs.detail` 传入搜索返回的 `jobId`，在新标签页核对职位标题和 JD。可继续使用 `jobs.match`。
- 工作台“匹配本页并准备招呼”逐份读取搜索结果的 JD，结合已保存的简历画像、岗位要求和排除条件分析。跳过黑名单、已跳过、已登记招呼语或有未完成申请的岗位。鱼泡 `jobs.match` 的 `fitLevel` 为 3 表示主要任务和关键要求均有直接经历支持，2 表示有部分直接经历，1 表示主要依靠可迁移能力。只有唯一最高级别的 `Matched` 岗位会自动进入招呼语审核。同级时由用户选择岗位。
- CLI 可使用 `application.decide` 准备审核，例如 `{"jobId":"yupao_...","decision":"apply","prepare":true,"action":"send_greeting","greeting":"我有 12 年以上软件产品研发和交付经验，独立开发过多 Agent 小说创作引擎，用 Python 和 FastAPI 串联大纲、章节生成和一致性检查，并加入结果校验与失败重试。这套经验可以用于贵团队的企业智能体工作流开发。"}`。智能体根据已核验的 JD 和用户授权的经历写一段给 HR 的岗位自我介绍。围绕一项核心任务，写清候选人做过的项目、本人贡献和可核实的结果，点明能承担的工作。避免套话、例行提问和虚构经历。示例须按实际经历改写。鱼泡的 application.decide（prepare=true）和 application.prepare 在 action=send_greeting 时均要求 greeting 为非空单行文字，最多 300 字。缺失或格式错误返回 INVALID_GREETING。成功时检查 data.draftReady=true。工作台可手动填写。用户在 WPF 核对、编辑招呼语，亲自点击“确认免费聊并发送给 HR”后，软件打开岗位、复核 JD、点击“免费聊”并在核实会话后填入和发送。该入口可能发出默认消息，发现已有发出消息时暂停。用户也可选择“手动处理：复制招呼语并打开岗位”，在对应会话核对并填入后亲自点击“确认发送给 HR”。
- 发送前核对当前会话、公司、岗位、原标签页和输入框内容。明确的同文送达或已读状态会登记成功。超时或连接中断时，按 `application.status` 查询 `SUBMISSION_UNCERTAIN`，禁止重发。在工作台选中该岗位，点击“核对待确认的招呼语”，核实后登记。简历使用 `send_resume`，仍由用户手动发送并单独登记。
- 审核窗的“核对当前鱼泡页面的入口和回执”只读连接扩展的 Chrome 窗口当前标签。岗位页核对链接、标题、公司和 JD，显示“免费聊”或“发送简历”等入口。会话页先核对公司和职位，检查是否有与草稿完全一致的消息及相邻的“已读”或“送达”。用户须核实该消息属于本次发送。历史附件简历提示仅供参考。核对结果不会触发发送或登记，`application.submit` 对鱼泡返回 `MANUAL_ACTION_REQUIRED`。
- BOSS 直聘（`sourceId=boss`）复用同一套审核链路，差异是：搜索、详情和投递准备都通过 `BrowserSelectors/boss.json` 的规则在 Chrome 中读取，岗位详情只接受 `https://www.zhipin.com/job_detail/{id}.html`；岗位页入口为“立即沟通”，点击后同一标签页进入 `/web/geek/chat` 会话。扩展先核对会话里的职位卡片链接、公司和岗位，再填入招呼语并点击“发送”，只有同文消息出现在会话且输入框已清空时才登记为“已发送”。`application.submit` 同样返回 `MANUAL_ACTION_REQUIRED`。

## 非平台来源：公开 ATS 发现

很多公司不在智联/BOSS 上发布岗位，而是把岗位挂在自有 ATS 上。这部分用离线命令发现，不经过 WPF：

```powershell
& $cli jobs discover --source greenhouse --board gitlab --limit 10
& $cli jobs discover --source lever --board leverdemo --limit 5 --full
& $cli jobs discover --source greenhouse --board gitlab,hashicorp --max-age-days 30 --out .\leads.json
```

| 参数 | 说明 |
|---|---|
| `--source` | `greenhouse` 或 `lever`，当前只支持这两家 |
| `--board` / `--boards` | board 标识，来自 URL：`boards.greenhouse.io/{token}`、`jobs.lever.co/{token}`；可用逗号一次拉多个 |
| `--limit` | 标准输出返回多少条，默认 10，上限 200 |
| `--max-age-days` | 只保留最近 N 天的岗位；没有发布时间的岗位会保留并在 `warnings` 里计数 |
| `--full` | 在标准输出里带上 JD 正文（每条最多 6000 字）。默认只给 `descriptionChars` |
| `--out` | 把全部结果（含完整 JD）写成 JSON 文件，标准输出仍只给摘要 |

返回里几个容易误读的字段：

- `fingerprint`：`公司 + 标题 + 地点` 的稳定指纹，跨轮去重用。`duplicatesCollapsed` 是按它合并掉的条数，`totalFound` 是合并前的原始条数。
- `timestampKind`：`created` 表示 `postedAt` 是真实发布时间；`updated` 表示来源只给了更新时间（Greenhouse 就是这种），此时 `postedAt` 不能当作“新发布”的证据。
- `contentHash`：同一岗位改过 JD 时才会变化，不参与去重。
- `failures`：某一块 board 抓取失败（`BOARD_NOT_FOUND`、`RATE_LIMITED`、`TIMEOUT` 等），其余 board 的结果仍会返回。

使用规则：

1. **发现不等于投递。** 这些岗位没有接入 `application.*` 工作流，AI 不得声称“已投递”，也不得用平台投递接口去套 ATS 岗位。
2. **先核验再推荐。** 对用户而言，`postedAt` 不可靠或缺失、`location` 与用户意向不符、JD 已明显过期的，先说明而不是直接推荐。
3. **控制频率。** 一次一个 board，串行拉取；遇到 `RATE_LIMITED` 按 `retryAfterSeconds` 等待，不要并发轰炸。
4. **合规。** 尊重目标站点 `robots.txt` 与使用条款；聚合类站点（如 RemoteOK）要求带链接回链，转载岗位信息时署名来源。

## 耗时诊断

用 `Measure-Command { & $cli capabilities | Out-Null }` 测量启动基线。它包含启动器、.NET 和命令本身的输出开销。给控制请求加顶层字段 `"measureTiming":true`，用 `execute --input-file request.json --timings` 执行。标准错误输出 `pipeConnectMs`，响应中的 `wpfOperationMs` 包含 WPF 操作、网页等待和结果解析。

本机 5 次启动基线约为 131–181 ms，空闲管道连接约为 2–4 ms。智联网页打开约为 5.73 s，4 次搜索为 0.61–5.22 s，读取当前页面快照约为 181 ms。网页打开和搜索主要耗时在 WPF 端，当前仍使用单次调用。投递逐条读取回执，遇到待核实结果暂停后续投递。

## 登录流程与人工步骤

1. 调用 `browser.window.status`，检查 `windowOpen`、`browserProcessRunning`、`playwrightConnected`、`pageOpen` 和 `browserReady`；此接口只检查当前 WPF 进程树里的浏览器，不会启动或关闭它。
2. 若 `windowOpen=true` 但 `browserReady=false`，说明可见浏览器仍在运行，但当前页面对象不可控；不要另开浏览器或把它误判为未登录，应先暂停并报告状态。
3. 若 `windowOpen=false` 且 `browserReady=false`，才考虑通过 `browser.open` 或经用户同意调用 `auth.login.start` 打开浏览器。
4. 页面可用后调用 `auth.status`。
5. 若 `authState` 为 `NEEDS_LOGIN`、`SESSION_EXPIRED` 或 `UNKNOWN`，调用 `auth.login.start`。无可控页面且 `auth.status` 返回 `hasSavedSession=true` 时，可直接调用 `auth.login.start` 尝试恢复。该操作优先复用当前已登录页面，其次在 WPF 内恢复保存的会话并向网站核验。返回 `SUCCESS/AUTHENTICATED` 时可直接继续；`sessionSource` 为 `active` 或 `restored`。
6. 只有 `auth.login.start` 返回 `NEEDS_HUMAN/WAITING_USER` 时，才请用户在 WPF 打开的浏览器窗口中完成登录或验证。
7. 用户操作期间可重复调用 `browser.window.status` 和 `auth.status`；如需查看页面，只调用 `browser.snapshot`。
8. 只有状态明确为 `AUTHENTICATED` 才继续后续业务；`WAITING_USER`、`CAPTCHA_REQUIRED`、`NEEDS_HUMAN` 均表示暂停自动操作并等待用户。

CLI 和 AI 不得收集、传入、读取或输出密码、短信验证码、Cookie、认证令牌。不得尝试绕过验证码或平台风控。快照若包含个人信息，只将完成用户当前请求必需的信息用于分析，不写到公开日志或仓库。

## 状态处理规则

- `SUCCESS`：读取并核对 `data` 后继续。
- `RUNNING`：通过对应操作查询进度；不要重复启动同一动作。
- `WAITING_CONFIRM`：WPF 已显示申请审核窗口；明确告知用户核对公司、岗位、智联账号默认在线简历及动作，并等待用户在 WPF 窗口点击“确认并允许提交”或“暂不投递”。逐条审核模式下，AI 不可替用户点击，也不可把 `application.submit` 当作确认。
- `NEEDS_HUMAN`：停止自动操作，说明需要用户检查的页面/验证/异常。
- `FAILED`：根据 `error.code` 与 `recoveryActions` 恢复；仅在明确可重试时重试。
- `SUBMITTED`：只有接口给出明确成功状态和可核实证据时才报告已投递；结果不确定时不得再次提交。

默认采用 WPF 逐条审核。用户也可在 WPF 点击「授权 AI 自主投递」，填写本次最多可发起的次数，为当前本地 CLI 授权 30 分钟内的智联投递。若批准时页面、岗位或按钮与审核时不一致，停止并重新准备。提交结果不确定时返回 `NEEDS_HUMAN/SUBMISSION_UNCERTAIN`，先人工核实，禁止重试。独立 Playwright 模式的旧 `application.*` 命令已禁用；岗位投递只能经 WPF Named Pipe 操作当前浏览器会话。

## 最小示例：检查并启动智联登录

先写 `request.json`：

```json
{
  "schemaVersion": "1.0",
  "requestId": "req_20261013_zhilian_login",
  "operation": "auth.login.start",
  "arguments": { "sourceId": "zhilian" }
}
```

运行并读取响应：

```powershell
& $cli execute --input-file .\request.json
```

响应表示需要人工操作时，告诉用户浏览器已打开，请在其中完成登录；之后使用新的 `requestId` 调用 `auth.status` 查询。不要将响应解释为已经登录成功。

## 示例：搜索广州 AI Agent 岗位

保存为 `request.json` 并运行 `execute --input-file`：

```json
{
  "schemaVersion": "1.0",
  "requestId": "req_20261013_search_agent",
  "operation": "jobs.search",
  "arguments": {
    "sourceId": "zhilian",
    "keyword": "AI Agent",
    "city": "广州",
    "maxResults": 15
  }
}
```

`SUCCESS` 响应的 `data.jobs` 含 `title`、`url`、`text`（岗位卡片摘要）和 `description`（可读取到时）；`unresolvedJobCount` 表示列表卡片中无法关联稳定岗位链接的数量。当前智联新版页面通过 `.job-list-panel .job-card` 提供左侧岗位列表，通过 `.job-description__content` 提供当前选中岗位详情。CLI 会通过页面搜索框发起搜索；若卡片没有直接岗位链接，会逐张选中卡片，从对应详情面板读取岗位链接与描述，再生成稳定 `jobId`。若搜索结果由 SPA 留在 `/jobs/`，CLI 还会核验搜索框关键词、岗位卡片集合及卡片内的关键词和城市信息。无法取得稳定链接或无法核验筛选条件时返回 `NEEDS_HUMAN`，不会保存无效岗位。选中卡片不会提交简历。

### 轻量搜索

为 `jobs.search` 传入 `mode: "summary"`，只读取列表卡片，不点击岗位，也不返回完整 JD。旧调用省略 mode 时沿用完整搜索。可选的 `fields` 字符串数组裁剪显示字段，岗位或列表引用标识会保留。

`company` 和 `location` 分开返回。搜索排除 WPF 中已拉黑的公司和岗位，并返回 `applied`（该岗位已投）与 `companyApplied`（该公司有投递历史）。需要排除整家公司时传 `excludeAppliedCompanies:true`。带明确回执的 CLI 历史可补写到 WPF 投递数据库。

可传 `keywords:["AI Agent","Go"]` 替代单个 `keyword`。多词搜索逐词执行完整搜索，按稳定 `jobId` 合并去重，并按 `maxResults` 限制最终条数。中途出错时返回已完成词和部分结果，供调用方判断是否继续。

有稳定链接的记录直接返回 `jobId`。无链接时返回 `resultRef`，先粗筛，再把入选引用交给 `jobs.detail` 获取正式岗位 ID。列表刷新、离开当前页面或再次搜索后，临时引用可能无法核验，届时应重新搜索。

投递成功回执默认只返回岗位、公司、申请状态、提交时间和平台证据。重复提交已成功的申请返回 `ALREADY_SUBMITTED`、`duplicate: true` 和原回执。需要查看网页时独立调用 `browser.snapshot`。

## 示例：准备并投递一个智联岗位

标准顺序是 **读取 JD → `application.decide` → `application.prepare` → 用户在 WPF 确认 → `application.submit` → 查回执**。可在 `application.decide` 传 `prepare:true` 合并前两项操作，并在成功准备后直接拿到 `applicationId`。`application.waitForDecision` 可代替定时查状态。仍须看到 `APPROVED` 才可提交。

从 `jobs.search` 的 `data.jobs` 取一个 `jobId`，AI 判断值得继续后先调用 `application.decide` 设置 `decision=apply`，再调用 `application.prepare`。WPF 优先定位列表内的岗位并核验右侧面板，必要时在准备阶段打开独立详情页。`decision=skip` 或 `pending` 不可准备投递。`prepare` 返回 `WAITING_CONFIRM` 后，用户需要在 WPF 审核窗口确认。再用新 `requestId` 调用 `application.status`；只有 `data.state` 为 `APPROVED` 才调用 `application.submit`。提交后读取 `application.status`。如果结果为 `NEEDS_HUMAN` 或错误码 `SUBMISSION_UNCERTAIN`，不要重试。

```json
{"schemaVersion":"1.0","requestId":"req_detail_01","operation":"jobs.detail","arguments":{"jobId":"zhilian_岗位哈希"}}
```
```json
{"schemaVersion":"1.0","requestId":"req_decide_01","operation":"application.decide","arguments":{"jobId":"zhilian_岗位哈希","decision":"apply","reason":"岗位方向与经历匹配"}}
```
```json
{"schemaVersion":"1.0","requestId":"req_prepare_01","operation":"application.prepare","arguments":{"jobId":"zhilian_岗位哈希"}}
```
```json
{"schemaVersion":"1.0","requestId":"req_status_01","operation":"application.status","arguments":{"applicationId":"app_申请ID"}}
```
```json
{"schemaVersion":"1.0","requestId":"req_submit_01","operation":"application.submit","arguments":{"applicationId":"app_申请ID"}}
```

V1 的审核摘要会明确说明投递使用智联账号的默认在线简历；本地 Markdown/PDF 简历还没有自动映射到智联简历选择器。详情页未出现唯一、可用的“立即投递”按钮、遇到验证或页面有二次确认时，接口暂停并要求人工处理。

## 自主投递授权

授权仅由 WPF 用户开启和撤销。CLI 先读取 app.status 的 autonomousApply 和 sessionId。授权有效时，向 application.prepare 传 useAutonomousGrant: true，并在请求顶层带上当前 sessionId。准备返回 APPROVED 后，用同一 sessionId 调用 application.submit。该授权只涵盖智联默认在线简历，已打开的逐条审核申请不会被转成自主投递。撤销、过期、次数用尽或重启后，未点击的自主申请无法提交。任何已发起但无法核实结果的自主申请会撤销本次授权。

## 数据保护

本机 CLI 默认数据目录为 `%LOCALAPPDATA%\ResumeCli`，可能含简历和登录态。不得将其复制到聊天、公开日志、Git 或其他用户目录。命令行只传文件路径/岗位 ID等必要参数；敏感内容不要塞进命令行、请求 ID或诊断输出。
