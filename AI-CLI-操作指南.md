# 桌面 AI 操作 AI Jobs Agent CLI

本文供 Codex、豆包等能运行本机命令的桌面 AI 使用。目标是让 AI 通过结构化 JSON 控制正在运行的 WPF 应用；WPF 是浏览器和登录会话的所有者。

## 先确认运行模式

当前 CLI 同时保留两种模式，不能混为一谈：

- **WPF 控制模式（优先）**：`app status` 与 `execute` 通过 Windows Named Pipe 调用当前用户运行的 WPF。浏览器、登录态和页面都属于 WPF。
- **独立浏览器旧模式**：`browser login/open/session/snapshot` 及原岗位/投递命令由 CLI 自己启动 Playwright 浏览器；它与 WPF 不是同一个浏览器，也不共享 WPF 登录态。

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
| `auth.status` | `{"sourceId":"boss"}` | 查询登录状态 |
| `auth.login.start` | `{"sourceId":"boss"}` | 在 WPF 可见浏览器打开登录页面 |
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

登录和浏览器操作支持来源：`boss`、`zhilian`、`job51`。岗位搜索、详情和申请工作流当前只接入 `zhilian`；智联搜索支持传入 `location: {"city":"广州","district":"番禺"}`，区县可省略。WPF 负责打开地区弹窗、操作并核验选择，返回 `actualLocation`；无法核验时返回 `LOCATION_NOT_CONFIRMED`，并指出阶段。旧 `city` 参数继续兼容，不能与 `location` 同时传。两者都省略时沿用当前页面地区。每次默认最多返回 15 条（上限 30）。搜索通过智联当前页面表单发起：接受 `/sou/` 搜索路由，或智联在 `/jobs/` 页面内更新且可核验的岗位卡片集合；后一种情况还要求搜索词仍在搜索框中，并逐条核验关键词和岗位城市。只有获得可识别的智联岗位详情链接才会返回和保存岗位 ID。若页面未变化、卡片/城市无法核验或平台要求验证，会返回 `NEEDS_HUMAN`，不会把首页推荐误报为搜索结果。搜索不会投递。投递 V1 使用智联账号当前默认在线简历，不会上传 CLI 本地简历文件，也不接 BOSS 的“立即沟通”。显式 `browser.open.url` 必须是支持平台的 HTTPS 地址。遇到 `UNSUPPORTED_SOURCE`、`UNSUPPORTED_CITY`、`UNSUPPORTED_ACTION` 或参数校验失败时，读取错误并停止，不要尝试未声明的接口。

外部 AI 默认根据用户授权提供的简历信息和 JD 自行判断，再通过 `application.decide` 保存结论和理由。WPF 可以独立使用自己的画像和模型进行匹配。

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
