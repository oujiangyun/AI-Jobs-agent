---
name: ai-jobs-agent
description: Use the local AI-Jobs-agent Windows app and CLI for job search, resume matching, application reviews and authorized submissions. 支持测试鱼泡直聘与 BOSS 直聘的 Chrome 扩展连接、JD 匹配、招呼语审核和发送回执，以及智联、51job 的投递流程。
---

# AI Jobs Agent

Requires the user's Windows account, a local WPF instance, and a built `resume-cli.cmd`. First run the bounded discovery script. It checks an explicit path, `AI_JOBS_AGENT_CLI`, the path remembered after a successful WPF connection, the running WPF executable, and nearby checkout folders. Never scan drives or recurse through the user's directories. If it returns `CLI_NOT_FOUND`, ask the user to open WPF or provide the path to `resume-cli.cmd`. Run `capabilities` and `app status` before using platform operations.

Run requests with [invoke-jobs-cli.ps1](scripts/invoke-jobs-cli.ps1). It writes UTF-8 JSON without BOM, including Chinese arguments, and prints the response. For operation schemas, use [the bundled CLI reference](references/cli.md).

```powershell
# Run from the ai-jobs-agent skill folder. First setup or after moving the installation.
# & ./scripts/find-jobs-cli.ps1 -Register -CliPath 'C:\path\to\resume-cli.cmd'
$cli = & ./scripts/find-jobs-cli.ps1
$local = & $cli capabilities | ConvertFrom-Json
if ($local.operations -notcontains 'app.status' -or $local.operations -notcontains 'app.capabilities') {
    throw '当前 CLI 缺少 WPF 状态或能力查询'
}
$invoke = './scripts/invoke-jobs-cli.ps1'
$app = & $invoke -CliPath $cli -Operation app.status | ConvertFrom-Json
if ($app.status -ne 'SUCCESS') { throw $app.error.code }
$caps = & $invoke -CliPath $cli -Operation app.capabilities | ConvertFrom-Json
if ($caps.status -ne 'SUCCESS') { throw $caps.error.code }
$operations = @($caps.data.operations | Where-Object { $local.operations -contains $_ })
```

Use only operations advertised by both the local CLI and the connected WPF build. In a project checkout, read AGENTS.md and AI-CLI-操作指南.md first.

## 鱼泡直聘、BOSS 直聘与测试任务

鱼泡和 BOSS 直聘都使用普通 Chrome 和 WPF。鱼泡先读[鱼泡操作与测试](references/yupao.md)，按其中的流程处理 `sourceId=yupao`。测试默认止于搜索、JD 和匹配。用户明确要求测试审核时，才准备招呼语。用户亲自点击 WPF 的“确认免费聊并发送给 HR”后，软件会自动进入会话、填入并发送。AI 只读状态并说明步骤。鱼泡禁止调用 `application.submit` 或使用自主投递授权。

BOSS 直聘（`sourceId=boss`）复用同一套扩展和审核窗。JD 直接在搜索结果页右侧的详情面板读取，不新开标签页：扩展会先选中列表里对应的岗位卡片，再核对面板中的职位链接、公司和 JD。只有用户确认发送招呼语时才会打开岗位页并点击“立即沟通”，会话中出现同文消息且输入框已清空才登记为“已发送”。页面规则见 `Job/BrowserSelectors/boss.json`，入口文案与回执状态与鱼泡不同，勿套用鱼泡的“免费聊”“已读/送达”。

对任何平台，测试软件本身不授权实际投递、发消息或登记成功。报告已验证步骤、预期与实际差异、阻塞原因和未验证环节。

## Zhilian and 51job

- Follow the connection and login decision table in the bundled reference. Use `jobs.search` with `mode: summary` for initial screening. On Zhilian, read a verified nonempty job description before recording `decision=apply` and resolve any `resultRef` through `jobs.detail`. On 51job, screen the list summary and use its returned `jobId` with the [51job workflow](references/cli.md#51job-list-applications).
- Use the user's job criteria and resume information already authorized for the task. Verify actual location and job identity from results. An absent preference, including a salary floor, should stay unspecified. Avoid reapplying to jobs already submitted or with unresolved outcomes.
- By default, screen the available job information yourself using the resume or profile the user has authorized you to use. Give a match, needs-review, or no-match decision with the reason. Call `jobs.match` only when the user asks to use the saved WPF profile and its configured model. Surface a failed match call before making an application decision.
- For a chosen job, record `application.decide` with `decision=apply`, then call `application.prepare`. Supported WPF builds accept `prepare:true` on `application.decide` to combine these steps and return an `applicationId`. WPF chooses the page and action. If the user specifically requires an entry point, inspect `surface` before proceeding.
- For per-job approval, use `application.waitForDecision` when supported, or query `application.status`. Submit only when WPF reports `APPROVED`. For explicitly requested autonomous submissions, check that the active WPF grant includes the platform in `autonomousApply.sourceIds` or confirms it via `health.check`, then send `useAutonomousGrant=true` on preparation. Pass the current `sessionId` as `-SessionId` on both preparation and submission. CLI requests cannot create or extend a grant.
- When reporting an expiry, use `expiresAtLocal` from the invocation script. It is formatted in the WPF host's local time with its UTC offset.
- Submit each approved application once. Query `application.status` and use the platform evidence. Report `SUBMITTED_UNRECORDED` as a confirmed submission with a local recording failure. Check `databaseRecorded` separately and report a database write failure if it is false. For `SUBMISSION_UNCERTAIN`, stop further submissions and ask the user to verify the platform record.
- Keep resume text, credentials, cookies, and browser session files out of chat output and repositories. Never collect login codes or bypass a platform's interactive verification.
