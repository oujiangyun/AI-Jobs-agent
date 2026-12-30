# AI Jobs Agent CLI

> 给桌面 AI 的调用约定、登录处理、JSON 请求模板和安全规则：[`../AI-CLI-操作指南.md`](../AI-CLI-操作指南.md)。AI 操作前应先阅读该指南，并以 `capabilities` 返回值为准。

CLI 的正式岗位和投递流程使用 `execute`，通过当前用户专属的 Windows Named Pipe 控制已启动 WPF 的共享浏览器会话。旧的独立 Playwright 登录/浏览器命令只供诊断使用；旧独立模式的 `application.*` 投递命令已禁用。标准输出只有 JSON，调用方必须检查 `status`、`error` 和 `allowedActions`。

## 安装启动（PowerShell）

```powershell
cd F:\WorkSpace\Repos\AI-Jobs-agent\resume-cli
dotnet build --nologo
powershell -NoProfile -File .\bin\Debug\net8.0\playwright.ps1 install chromium
.\resume-cli.cmd help
.\resume-cli.cmd capabilities
.\resume-cli.cmd app status
```

WPF 控制端请求示例（UTF-8 文件）：

```json
{
  "schemaVersion": "1.0",
  "requestId": "req_login_001",
  "operation": "auth.login.start",
  "arguments": { "sourceId": "zhilian" }
}
```

```powershell
.\resume-cli.cmd execute --input-file .\request.json
```

`auth.login.start` 只会在 WPF 管理的可见浏览器中打开登录页并返回 `WAITING_USER`/`NEEDS_HUMAN`。用户自行输入账号密码、扫码或完成验证码；AI 之后调用 `auth.status` 查询结果。CLI 不接收账号密码或验证码。WPF 控制端需运行包含本地控制服务的新版 MonkeyJob；旧进程需重启后才会开放 Named Pipe。

独立浏览器 `browser login` 命令打开 Playwright 浏览器供用户手动登录，登录态保存在本机，后续独立模式命令复用。该窗口不是 WPF 浏览器会话。请勿同时运行多个独立浏览器命令。WPF 模式的登录和当前已支持操作以 [AI 操作指南](../AI-CLI-操作指南.md) 为准。

## WPF 岗位与投递流程

`execute` 接收 UTF-8 JSON，操作名和参数以 `capabilities` 与 AI 操作指南为准。`browser.window.status` 是只读接口，会检查当前 WPF 子进程树里的 Chromium 进程/窗口，并分别返回 `windowOpen`、`browserProcessRunning`、`playwrightConnected`、`pageOpen`、`browserReady` 和标签页数量；不会启动或关闭浏览器。若窗口还开着但 `browserReady=false`，说明页面控制对象不可用，AI 应暂停并报告，不要重复打开浏览器。`auth.status` 没有可检查页面时返回 `BROWSER_NOT_READY`，不能把它误认为 `NEEDS_LOGIN`。岗位流程是 `jobs.search` → AI 分析 → `application.decide` → `jobs.detail` → `application.prepare` → 用户在 WPF 确认 → `application.status` → `application.submit` → `application.status`。`decision=apply` 只代表继续准备，不代表用户批准投递。搜索返回稳定 `jobId`。岗位搜索/投递 V1 目前只接智联，并使用智联账号当前默认在线简历；本地简历文件尚未自动上传或绑定到智联在线简历。鱼泡通过 Chrome 扩展搜索和读取 JD，安装方式见 AI 操作指南。

WPF 控制模式会复用 WPF 当前浏览器和登录态。不要将独立 Playwright 浏览器当作 WPF 会话。

需要保持浏览器进程和窗口打开时，运行 `browser session`。该命令通过 stdin/stdout 使用逐行 JSON 协议，直到发送 `{"action":"close"}` 才关闭。示例输入：

```json
{"action":"open","url":"https://passport.zhaopin.com/login"}
{"action":"snapshot"}
{"action":"close"}
```

每条输入各返回一行 JSON。可用动作只有 `open`、`snapshot`、`close`；`open` 仅接受 HTTP/HTTPS。会话运行期间 CLI 的本地锁保持占用，不能并行启动其他 CLI 命令。

智联搜索默认广州，也支持北京、上海、深圳、武汉、成都和不限；城市名可附带“市”，最多返回 30 个岗位。搜索通过智联当前页面表单发起：接受 `/sou/` 结果路由，或页面留在 `/jobs/` 但岗位卡片集合确实变化且关键词仍保留的 SPA 结果。新版 SPA 列表读取 `.job-list-panel .job-card`，详情读取 `.job-description__content`；若卡片没有直接岗位链接，会逐卡选中并从对应详情面板关联链接。SPA 结果还须核验关键词和城市。无法确认时返回 `NEEDS_HUMAN`，不会将首页推荐误当搜索结果。岗位 ID 由平台和规范化岗位链接生成。

分析文件示例（由 GPT 分析，不会伪造自动评分）：

```json
{
  "score": 82,
  "direction": "AI应用/Agent",
  "risks": ["学历条件需确认", "年龄要求未说明"],
  "salaryMatch": true,
  "quality": "值得进一步核实",
  "recommendedResumeId": "agent",
  "reason": "包含 RAG、工具调用与应用交付职责"
}
```

WPF 审核窗口展示公司、岗位、页面摘要和实际平台动作。用户批准后 CLI 才能调用 `application.submit`。只有智联页面给出明确的投递成功回执才标记 `SUBMITTED`；遇到验证码、二次确认、页面变化或结果不确定会返回 `NEEDS_HUMAN`，禁止自动重试。已成功岗位受本地申请记录和现有投递数据库双重防重。

WPF CLI 申请状态保存在 `%LOCALAPPDATA%\AIJobsAgent\cli-workflow.json`；旧独立 CLI 的数据目录为 `%LOCALAPPDATA%\ResumeCli`。请将本机状态文件作为私密数据管理，不要提交 Git。运行异常不打印原始异常，避免敏感信息进入终端。

## 验证范围

构建检查通过；实际岗位搜索与投递需在新版 WPF 启动、智联登录后做真实页面验证。本次没有执行真实投递。
