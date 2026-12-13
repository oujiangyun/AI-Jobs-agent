---
name: ai-jobs-agent
description: Use the AI-Jobs-agent Windows CLI to check WPF or recruitment login, search and screen jobs, and prepare or submit authorized applications. Use when asked to operate the local AI-Jobs-agent app or CLI.
---

# AI Jobs Agent

Requires the user's Windows account, a local WPF instance, and a built `resume-cli.cmd`. First run the bounded discovery script. It checks an explicit path, `AI_JOBS_AGENT_CLI`, the running WPF executable, and nearby checkout folders. Never scan drives or recurse through the user's directories. If it returns `CLI_NOT_FOUND`, ask the user to open WPF or provide the path to `resume-cli.cmd`. Run `capabilities` and `app status` before using platform operations.

Run requests with [invoke-jobs-cli.ps1](scripts/invoke-jobs-cli.ps1). It writes UTF-8 JSON without BOM, including Chinese arguments, and prints the response. For operation schemas, use [the project CLI guide](../../AI-CLI-操作指南.md) when working from the checkout.

```powershell
$cli = & ./scripts/find-jobs-cli.ps1
& $cli capabilities
& ./scripts/invoke-jobs-cli.ps1 -CliPath $cli -Operation app.status
```

- If WPF is unavailable, ask the user to start it. Use `auth.login.start` to let WPF restore its saved session. Pause for manual login only when WPF requests it.
- Use the user's job criteria and resume information already authorized for the task. Verify actual location and job identity from results. An absent preference, including a salary floor, should stay unspecified. Avoid reapplying to jobs already submitted or with unresolved outcomes.
- For a chosen job, record `application.decide` with `decision=apply`, then call `application.prepare`. WPF chooses the page and action. If the user specifically requires an entry point, inspect `surface` before proceeding.
- For per-job approval, wait until WPF reports `APPROVED`. For explicitly requested autonomous submissions, check the active WPF grant and send `useAutonomousGrant=true` on preparation. Pass the current `sessionId` as `-SessionId` on both preparation and submission. CLI requests cannot create or extend a grant.
- Submit each approved application once. Query `application.status` and report success only when the saved state is `SUBMITTED` and evidence is present. For `SUBMISSION_UNCERTAIN`, stop further submissions and ask the user to verify the platform record.
- Keep resume text, credentials, cookies, and browser session files out of chat output and repositories. Never collect login codes or bypass a platform's interactive verification.
