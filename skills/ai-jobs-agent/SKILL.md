---
name: ai-jobs-agent
description: Use the AI-Jobs-agent Windows CLI to check WPF or recruitment login, search and screen jobs, and prepare or submit authorized applications. Use when asked to operate the local AI-Jobs-agent app or CLI.
---

# AI Jobs Agent

Requires the user's Windows account, a local WPF instance, and a built `resume-cli.cmd`. First run the bounded discovery script. It checks an explicit path, `AI_JOBS_AGENT_CLI`, the path remembered after a successful WPF connection, the running WPF executable, and nearby checkout folders. Never scan drives or recurse through the user's directories. If it returns `CLI_NOT_FOUND`, ask the user to open WPF or provide the path to `resume-cli.cmd`. Run `capabilities` and `app status` before using platform operations.

Run requests with [invoke-jobs-cli.ps1](scripts/invoke-jobs-cli.ps1). It writes UTF-8 JSON without BOM, including Chinese arguments, and prints the response. For operation schemas, use [the bundled CLI reference](references/cli.md).

```powershell
# First setup or after moving the installation. WPF can be closed.
# & ./scripts/find-jobs-cli.ps1 -Register -CliPath 'C:\path\to\resume-cli.cmd'
$cli = & ./scripts/find-jobs-cli.ps1
& $cli capabilities
& ./scripts/invoke-jobs-cli.ps1 -CliPath $cli -Operation app.status
```

- Follow the connection and login decision table in the bundled reference. Use `jobs.search` with `mode: summary` for initial screening. Read a nonempty job description from a full search or `jobs.detail` before recording `decision=apply`. A `resultRef` needs `jobs.detail` before any application operation.
- Use the user's job criteria and resume information already authorized for the task. Verify actual location and job identity from results. An absent preference, including a salary floor, should stay unspecified. Avoid reapplying to jobs already submitted or with unresolved outcomes.
- By default, screen the verified job description yourself using the resume or profile the user has authorized you to use. Give a match, needs-review, or no-match decision with the reason. Call `jobs.match` only when the user asks to use the saved WPF profile and its configured model. Surface a failed match call before making an application decision.
- For a chosen job, record `application.decide` with `decision=apply`, then call `application.prepare`. Supported WPF builds accept `prepare:true` on `application.decide` to combine these steps and return an `applicationId`. WPF chooses the page and action. If the user specifically requires an entry point, inspect `surface` before proceeding.
- For per-job approval, use `application.waitForDecision` when supported, or query `application.status`. Submit only when WPF reports `APPROVED`. For explicitly requested autonomous submissions, check the active WPF grant and send `useAutonomousGrant=true` on preparation. Pass the current `sessionId` as `-SessionId` on both preparation and submission. CLI requests cannot create or extend a grant.
- When reporting an expiry, use `expiresAtLocal` from the invocation script. It is formatted in the WPF host's local time with its UTC offset.
- Submit each approved application once. Query `application.status` and use the platform evidence. Report `SUBMITTED_UNRECORDED` as a confirmed submission with a local recording failure. For `SUBMISSION_UNCERTAIN`, stop further submissions and ask the user to verify the platform record.
- Keep resume text, credentials, cookies, and browser session files out of chat output and repositories. Never collect login codes or bypass a platform's interactive verification.
