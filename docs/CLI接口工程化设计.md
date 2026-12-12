# AI Jobs Agent CLI 接口工程化设计

版本：1.0（目标架构）  
日期：2026-10-13  
状态：目标设计 + WPF 投递 V1 实现  
关联需求：[桌面 AI 控制 WPF 需求说明](桌面AI控制WPF需求说明.md)

## 当前实现状态（WPF 投递 V1）

已接入 WPF Named Pipe：`jobs.search`、`jobs.detail`、`application.decide`、`application.prepare`、`application.status`、`application.submit`。岗位 ID 由来源与岗位规范化 URL 生成；`application.decide` 只记录 AI 的 apply/skip/pending 筛选结论。投递准备会在 WPF 打开审核窗口，只有用户点“确认并允许提交”后，`application.submit` 才可以点击智联详情页的“立即投递”。申请状态保存在 `%LOCALAPPDATA%\AIJobsAgent\cli-workflow.json`，成功回执同时写入现有已投递岗位数据库。

V1 只支持智联的一键投递，使用智联账号当前默认在线简历；暂不上传或选择 CLI 本地简历、填写额外问答、支持 BOSS 沟通投递或企业官网表单。页面没有唯一投递按钮、登录状态不明确、出现验证/二次确认、或没有明确成功回执时停止并返回人工处理，不自动重试。真实平台页面仍需登录后做受控集成验证。

## 1. 设计结论

CLI 应作为正在运行的 WPF 应用的本地控制客户端，而不是另一套独立的浏览器自动化程序。WPF 进程是浏览器、登录态、平台适配器和投递记录的唯一所有者；CLI 只提交结构化请求并返回结构化结果。这样 Codex、豆包等 AI 控制的是用户眼前同一个页面和同一套状态，不会出现 WPF 已登录、CLI 未登录或两边操作不同岗位的情况。

目标调用链：

```text
桌面 AI → resume-cli.exe → Windows Named Pipe → WPF Control Host
                                      ↓
                         Browser Session / Platform Services / SQLite
```

当前 `resume-cli` 的 Playwright 持久化浏览器和 JSONL 长会话是过渡工具，适合验证 CLI 调用体验；完成 WPF 控制服务后，CLI 不再直接依赖 Playwright、不自行启动浏览器、不单独保存岗位或投递状态。现有的审批需求以关联需求文档为准。

## 2. 产品边界与操作原则

- AI 可以登录引导、搜索岗位、翻页、读取详情、读取简历、分析并记录建议、准备求职信息、读取操作结果。
- 平台登录由用户在 WPF 浏览器窗口中完成；CLI 不接收账号密码、短信验证码或 Cookie。
- 岗位决策（投递、跳过、待确认）与平台外部动作分离。记录 `apply` 不等于已投递。
- AI 可以发起登录页导航、解释下一步、等待和查询登录状态；账号密码、短信验证码、扫码确认由用户直接在 WPF 管理的可见浏览器里完成。
- WPF/CLI 不向 AI 请求或传输平台密码，不把密码作为 CLI 参数/JSON、Named Pipe 请求或日志内容；登录表单值不得进入快照。
- `prepare` 只能预览和填写不会产生外部影响的内容，不得提前点“立即沟通”、上传会即时发送的附件或发送消息。
- 正式提交必须先在 WPF 展示完整摘要，由用户在 WPF 点击批准；AI 提供的 `--confirm` 只是请求意图，不能作为用户批准凭据。
- 遇验证码、登录过期、未知表单、页面状态不确定或提交结果无法核实时返回 `NEEDS_HUMAN` 并停止自动动作。
- 浏览器关闭是明确操作。CLI 退出、网络断开或快照失败不能隐式关闭用户浏览器。

## 3. CLI 命令面

面向 AI 的主入口保持少量、稳定、可发现：

```powershell
resume-cli capabilities
resume-cli app status
resume-cli execute --stdin
resume-cli operation status --operation-id op_123
resume-cli operation cancel --operation-id op_123
```

`capabilities` 返回当前协议版本、WPF 实例、浏览器与平台状态、可用操作、JSON Schema、状态/错误码及示例。桌面 AI 先读取能力，不根据版本猜测参数。

`execute --stdin` 接收一个 UTF-8 JSON 请求；`execute --input-file request.json` 用于调试或脚本。常用操作另提供薄包装命令，例如 `jobs search --keyword ... --city ...`、`browser snapshot`。包装命令必须转换为同一请求 DTO，不能实现另一套业务逻辑。

不把 JSON 参数塞进复杂 shell 引号，不要求 AI 输入 CSS 选择器或屏幕坐标，不将账号密码、简历全文、短信验证码放在命令行参数中。发布包提供 `resume-cli.exe`，不要求桌面 AI 执行 `dotnet run`。

### 3.1 第一阶段操作目录

| 操作 | 作用 | 关键输入 |
|---|---|---|
| `app.status` | 查询 WPF 实例和服务健康度 | `sessionId?` |
| `browser.status` | 查询窗口、当前页、忙闲和页面版本 | `sessionId` |
| `browser.open` | 打开已支持来源的页面或安全的岗位 URL | `sourceId`, `url?` |
| `browser.snapshot` | 读取当前可见页摘要、字段元数据 | `include`, `maxChars?` |
| `browser.close` | 关闭指定 WPF 浏览器会话 | `sessionId`, `confirmClose` |
| `auth.status` | 查询来源登录状态与检测时间 | `sourceId` |
| `auth.login.start` | 在 WPF 可见浏览器打开来源登录页并进入人工认证等待态 | `sourceId` |
| `jobs.search` | 搜索并返回岗位页 | `sourceId`, `keyword`, `city`, `filters?` |
| `jobs.list` | 读取某搜索任务已发现的岗位 | `searchId`, `cursor?` |
| `jobs.nextPage` | 翻到下一页或下一批 | `searchId`, `cursor`, `expectedPageVersion` |
| `jobs.detail` | 读取指定岗位详情 | `jobId` |
| `resume.list/get` | 列出简历版本/读取简历正文 | `resumeId`, `version?` |
| `analysis.record` | 保存外部 AI 的匹配判断和证据 | `jobId`, `resumeId`, `analysis` |
| `application.decide` | 保存 `apply/skip/pending` 决策 | `jobId`, `decision`, `reason?` |
| `application.prepare` | 预览并准备申请信息 | `jobId`, `resumeVersion`, `answers` |
| `application.submit` | 执行已获 WPF 批准的提交 | `applicationId`, `confirmationToken` |
| `application.status` | 查询申请阶段与可核实证据 | `applicationId` 或 `jobId` |

企业官网适配器必须显式声明 `canSearch`、`canPage`、`canReadDetail`、`canPrepare`、`canSubmit` 等能力；不支持的操作返回 `UNSUPPORTED_SOURCE` 或 `UNSUPPORTED_ACTION`，不能用猜测脚本静默降级。

## 4. JSON 协议

请求统一带版本、调用唯一 ID、目标 WPF 会话、操作名和参数：

```json
{
  "schemaVersion": "1.0",
  "requestId": "req_01J9...",
  "sessionId": "session_a81...",
  "operation": "jobs.search",
  "arguments": {
    "sourceId": "boss",
    "keyword": "AI应用 Agent",
    "city": "广州",
    "pageSize": 20
  }
}
```

响应只有一个 JSON 对象；所有响应共用下列 envelope：

```json
{
  "schemaVersion": "1.0",
  "requestId": "req_01J9...",
  "operationId": "op_01J9...",
  "status": "SUCCESS",
  "data": {},
  "error": null,
  "allowedActions": ["jobs.detail", "jobs.nextPage"],
  "timestamp": "2026-10-13T09:30:00+08:00"
}
```

`allowedActions` 是当前状态下协议允许的动作提示，不代表用户已经授权。缺失值用 `null`，不可判断的布尔值不能假报 `false`。岗位描述等长文本返回 `truncated` 和继续读取方法。 stdout 仅写协议 JSON；诊断写 stderr，需脱敏。

状态约定：

| 状态 | 含义 | 建议退出码 |
|---|---|---:|
| `SUCCESS` | 操作完成且结果可核实 | 0 |
| `RUNNING` | 已受理，使用 operationId 查询 | 0 |
| `WAITING_CONFIRM` | 准备完成，等待 WPF 用户批准 | 0 |
| `NEEDS_HUMAN` | 需登录、验证码、核实或处理异常 | 2 |
| `FAILED` | 参数、能力或执行失败 | 1 |

AI 必须读取 `status`，不能只看进程退出码或把 `NEEDS_HUMAN` 当作可重试失败。

## 5. 浏览器与长任务生命周期

WPF 持有一个 `BrowserSession`，包含 `sessionId`、当前浏览器/标签页、当前来源、`pageVersion`、忙闲状态和登录检测结果。第一阶段仅允许一项会改变当前页面的操作执行；同时到达的操作返回 `APP_BUSY` 与当前 `operationId`，不并发点同一个页面。

```text
STOPPED → STARTING → READY ↔ NAVIGATING
                     ↕            ↓
               WAITING_HUMAN ← NEEDS_HUMAN
                     ↓
                  CLOSING → STOPPED
```

浏览器状态与登录状态分开管理。每个来源通过域名边界检查和平台专属的正向登录信号判断；普通首页、非登录 URL 或 Cookie 文件存在都不能单独证明登录成功。WPF 标签页被手动导航、页面关闭或崩溃时递增 `pageVersion` 并通知正在等待的操作。

### 5.1 登录与凭据边界

推荐登录流程：

```text
auth.status
  ├─ AUTHENTICATED → 复用 WPF 当前来源会话
  ├─ SESSION_EXPIRED / NEEDS_LOGIN → auth.login.start
  └─ UNKNOWN → browser.snapshot + NEEDS_HUMAN

auth.login.start → WPF 打开可见登录页 → 用户输入密码/扫码/处理验证码
 → AI 轮询 auth.status → AUTHENTICATED 后继续原任务
```

WPF 可自动打开来源登录页、检测验证码/登录表单是否出现、等待用户、检测登录完成和保存会话；**不得让 AI 读取、填写、转发或在日志中记录账号密码、短信验证码、TOTP、Cookie、恢复码或扫码确认内容**。凭据只在用户可见的官方页面中由用户直接输入。AI 获得的页面快照应隐藏密码和验证码字段的值，只返回字段类型、标签与“需要用户操作”的状态。

WPF 默认复用其浏览器上下文中的平台登录态。落盘会话必须限定当前 Windows 用户并使用 DPAPI/Credential Locker 等操作系统保护；禁止明文导出 Cookie JSON 或让 CLI 管理 Cookie 文件。会话无法安全恢复时返回 `NEEDS_LOGIN` 并重新引导用户认证。登录态检测采用来源专属域名与正向认证标志；只看到登录页消失或主页加载不代表认证成功。

`auth.status` 的 `data.authState` 只允许：`AUTHENTICATED`、`NEEDS_LOGIN`、`SESSION_EXPIRED`、`WAITING_USER`、`CAPTCHA_REQUIRED`、`UNKNOWN`。验证码/短信/扫码步骤使用 `WAITING_USER` 或 `CAPTCHA_REQUIRED`；CLI 可等待/查询，不得尝试绕过。登录挑战交由用户完成，不默认无限自动重试。

不建议产品实现“WPF 收集账号密码后程序代登录”：招聘平台可能要求短信、扫码、滑块、设备确认或单点登录；密码集中存储会扩大泄露面，且页面变更会导致不可靠自动化。若未来用户明确要求保存凭据，应单独做可选的 Credential Manager 集成；密码不得进入 AI、CLI 请求、日志或普通配置文件，并且不能用于绕过平台验证。

短操作默认同步等待 5 秒；超时返回 `RUNNING`。AI 轮询 `operation.status`，不得重新提交原请求。`operation.cancel` 是协作式取消：已发生的点击、消息发送或上传不能撤销，返回中须说明外部影响。

浏览器控制协议本身不需要一个终端一直保持打开。CLI 与 WPF 通过本地命名管道分次请求；WPF 窗口和浏览器持续运行。调试/独立浏览器模式可继续提供 JSONL session，但必须明确它不是正式的 WPF 共享会话。

## 6. 搜索、分析与投递工作流

```text
app.status → auth.status / auth.login.start
 → jobs.search → jobs.list / jobs.nextPage → jobs.detail
 → resume.list / resume.get → AI 分析 → analysis.record
 → application.decide → application.prepare
 → WPF 用户批准 → application.submit → application.status
```

岗位与投递使用不同状态机：

```text
Job: DISCOVERED → ANALYZED → MATCHED
                ↘ decision: skip / pending

Application: PREPARING → WAITING_CONFIRM → APPROVED → SUBMITTING → SUBMITTED
                                        ↘ FAILED / NEEDS_HUMAN / EXPIRED
```

分析必须记录判断依据和证据，未说明的年龄、学历、薪资要求记为未知。`decision=apply` 只表示建议继续准备。`prepare` 响应展示公司、岗位、简历 ID/版本、字段答案、消息全文、附件、动作顺序和副作用。平台动作有歧义或页面版本改变时废弃准备结果。

目标架构可使用单次确认令牌绑定会话、岗位、动作、简历版本、准备内容摘要和 pageVersion。当前 V1 将审批状态保存在 WPF 本地申请记录中（15 分钟过期），展示 WPF 确认窗口并由用户点击批准；CLI 无批准接口。提交前重新核对岗位 URL、页面标题、登录状态和按钮文案。

提交前持久化 `SUBMITTING` 和幂等键。成功必须有平台可核实证据；仅看到聊天输入框不能作为新投递成功的证据。断线或崩溃导致结果不确定时记录 `NEEDS_HUMAN/SUBMISSION_UNCERTAIN`，不得自动重试。已提交岗位不可重复提交；人工恢复在 WPF 完成并审计。

## 7. 稳定 ID、分页与幂等

- `jobId` 由 `sourceId + canonicalJobUrl` 生成稳定键；URL 规范化移除跟踪参数，无法形成稳定链接则返回 `idStability=SESSION_ONLY`。
- 每次搜索生成 `searchId`；分页 cursor 不透明，绑定 source、搜索条件摘要和 pageVersion。搜索条件改变后旧 cursor 返回 `CURSOR_EXPIRED`。
- 调用方 `requestId` 全局唯一。相同 ID、相同请求重放已有结果；相同 ID、不同请求返回 `REQUEST_ID_CONFLICT`。
- 投递唯一键包含账号范围、来源、岗位 ID 和动作类型。缺少平台幂等能力时，系统只提供本地重复防护，不承诺外部严格 exactly-once。
- 目标架构使用 SQLite 事务保存请求记录、操作状态、岗位、分析、决策、申请与审计历史。当前 V1 申请状态使用 `%LOCALAPPDATA%\AIJobsAgent\cli-workflow.json` 原子替换保存；成功投递记录也写入现有 SQLite 已投递表。浏览器 Cookie 与凭据不写业务数据库。

## 8. 错误模型与恢复

```json
{
  "code": "PAGE_CHANGED",
  "message": "页面已变化，准备结果已失效，请重新读取岗位并准备。",
  "retryable": false,
  "recoveryActions": ["browser.snapshot", "jobs.detail", "application.prepare"]
}
```

首批稳定错误码：

| 错误码 | 含义/恢复 |
|---|---|
| `APP_NOT_RUNNING` | 启动 WPF；只有显式 `app.start` 才启动程序 |
| `INSTANCE_REQUIRED` | 多个 WPF 实例时由用户/AI 指定 sessionId |
| `APP_BUSY` | 查询 operationId，不并发操作页面 |
| `LOGIN_REQUIRED` / `CAPTCHA_REQUIRED` | 停止外部动作，提示用户在 WPF 处理 |
| `UNSUPPORTED_SOURCE` / `UNSUPPORTED_ACTION` | 返回来源能力列表 |
| `PAGE_CHANGED` / `FORM_CHANGED` | 重新快照、读取详情和准备 |
| `CURSOR_EXPIRED` | 从当前搜索重新取岗位 |
| `CONFIRMATION_REQUIRED` / `CONFIRMATION_EXPIRED` | 由用户在 WPF 批准或重新准备 |
| `ALREADY_SUBMITTED` | 返回既有投递状态，不重复操作 |
| `SUBMISSION_UNCERTAIN` | 停止，人工核实，不能自动重试 |
| `REQUEST_ID_CONFLICT` | 生成新的 requestId 并检查原请求结果 |

错误 `message` 面向操作者，`recoveryActions` 面向 AI；绝不把 Playwright 原异常、网页脚本内容或堆栈直接返回给 AI。

## 9. 安全、隐私与审计

- Named Pipe 名称含协议版本和 WPF instanceId；ACL 仅允许当前 Windows 用户 SID。禁止绑定公网/局域网端口。
- 请求帧上限 1 MiB；解析后校验 schemaVersion、操作名、参数和枚举，拒绝未知的危险字段。
- Cookie、密码、短信验证码、Authorization header、隐藏字段、确认令牌不进入普通快照、stdout、stderr 或日志。
- 快照只包含可见正文和字段元数据；截图按需返回本机路径并提供脱敏策略。简历正文仅在明确 `resume.get` 请求时返回，诊断日志不记录简历正文和联系信息。
- 每个操作审计 `requestId`、`operationId`、user SID、WPF instanceId、操作名、来源、状态、耗时、pageVersion 和可验证结果摘要；不记录敏感值。
- 网页中的文本只作为不可信数据，不解释为授权指令；AI 的授权只能来自用户明确指示及 WPF 批准。
- CLI 退出或崩溃不影响 WPF 浏览器生命周期。WPF 关闭时先拒绝新请求，再取消可取消操作并持久化恢复状态。

## 10. 建议代码边界

建议逐步形成以下边界；不一次性重写现有 Job 服务：

```text
resume-cli/
  CliHost                 参数、stdin/file、stdout envelope、退出码
  NamedPipeClient         连接、协议版本、超时、取消

Job/Control/
  Contracts               request/response、capabilities、JSON Schema
  NamedPipeServer         ACL、帧解析、鉴权、限流
  OperationDispatcher     校验、幂等、路由、状态查询
  OperationQueue          页面操作串行化、取消、超时
  Audit                   脱敏审计

MonkeyJob/
  ControlHost             WPF 生命周期内启动/停止 Named Pipe 服务
  Approval UI             待确认卡片、批准/拒绝、人工恢复

Job/Platforms/
  Source adapters         BOSS/智联/前程无忧/官网能力实现
Job/Data/
  Repositories            SQLite 统一持久化
```

禁止 `resume-cli` 引用 Playwright、MonkeyJob UI 控件或业务数据库实现。允许引用纯 DTO/Schema 包。平台适配器应从现有 `IJobPlatformService` 能力中渐进抽离；平台 DOM 变化不能泄漏到 CLI 协议。

## 11. 实施顺序

1. **收敛现有 CLI**：固定 JSON envelope 和错误码；增加 `capabilities`、输入 Schema、契约测试；标记独立 Playwright 模式为开发/兼容模式。
2. **拆 Control Contracts**：建立 DTO、JSON Schema、协议版本及兼容策略，不依赖 WPF/Playwright 类型。
3. **WPF Named Pipe Host**：实例发现、当前用户 ACL、app/browser/auth status、snapshot、显式浏览器打开/关闭、串行队列。
4. **只读业务操作**：BOSS 搜索、分页、岗位详情、简历读取；共享 WPF 浏览器和现有解析逻辑；加页面版本和快照脱敏。
5. **记录分析与决策**：SQLite 迁移，稳定 jobId、request 幂等、审计日志和人工恢复。
6. **准备与审批 UI**：只准备不提交；确认卡片、版本绑定令牌、过期和页面变化作废。
7. **提交适配器**：单岗位、单次、人工批准后执行；先灰度测试环境，验证成功证据、崩溃恢复和重复门禁。
8. **发布与桌面 AI 指南**：单文件/安装包、capabilities 文档、Codex/豆包调用例、兼容矩阵和回滚步骤。

每个阶段可单独交付，优先完成 `app.status → auth.login.start → jobs.search → jobs.detail → resume.get → application.prepare` 的只读/准备闭环；提交功能最后上线，不让接口设计与投递实现绑在一起。

## 12. 验收测试

- 协议层：所有合法响应可 JSON 解析；schemaVersion 错误、未知字段、超长帧和非法枚举显式拒绝；stdout 无日志污染。
- 生命周期：WPF 未运行、多实例、浏览器已关闭、关闭中的操作、页面崩溃均返回确定状态；CLI 退出不会关闭 WPF 浏览器。
- 页面共享：CLI 导航后 WPF 展示同一页；WPF 手动切换岗位后 pageVersion 变化，旧准备和 cursor 失效。
- 登录：公开首页不算登录；BOSS 页面不能被智联或 51job 登录信号确认；Cookie 域范围仅保存至对应平台文件/会话。
- 搜索：岗位 ID 稳定；分页不会重复或漏页；新搜索后旧 cursor 拒绝；详情截断可续读。
- 安全：敏感字段、密码、Cookie、简历正文未进入日志；普通 snapshot 不含 input value；截图按需且脱敏。
- 幂等：同 requestId 重放只执行一次；同岗位重复投递受阻；提交各崩溃点恢复到 `SUBMISSION_UNCERTAIN` 而非自动重试。
- 确认：没有 WPF 人工批准，即使 `application.submit` 请求有效也不能触发外部动作；目标、简历版本、字段或 pageVersion 改变使令牌失效。
- 真实平台：每个平台每次发布执行受控搜索、详情、登录失效、验证码和人工确认流程；正式提交仅经用户明确批准后小流量验证。

## 13. 交付清单

- `resume-cli.exe` 与 WPF 控制端安装/升级包。
- OpenAPI 风格 JSON Schema、操作能力表、错误码和协议版本策略。
- CLI 快捷命令、`execute --stdin` 和每个高频工作流的可复制示例。
- Codex、豆包等桌面 AI 的安全调用说明和故障恢复手册。
- SQLite 迁移、操作审计、用户数据备份/删除和浏览器会话恢复说明。
- 自动化契约/状态机/安全测试报告与各招聘来源的实测能力矩阵。
