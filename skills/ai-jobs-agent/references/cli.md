# Local CLI reference

Call operations through the Skill helper. Each response contains status, data, error and allowedActions. Capabilities from the installed CLI determine which operations are available.

Use `resume-cli.cmd capabilities` for offline discovery. After connecting, use `app.capabilities` to check the connected WPF build. If supported, `health.check` checks the current browser, login, region picker, and grant without changing the page.

For `yupao`, use the [Yupao workflow and test cases](yupao.md) for login, search, review and receipts. The table and submission steps below apply to Zhilian and 51job.

| State | Next action |
| --- | --- |
| CLI_NOT_FOUND | Ask for the CLI path or start WPF. Skip drive-wide search. |
| APP_NOT_RUNNING | Ask the user to start WPF. |
| browserReady=false | Call browser.window.status and auth.status. If the window is open but cannot be controlled, pause rather than opening a second browser. |
| hasSavedSession=true and not authenticated | Call auth.login.start to let WPF verify the saved session. |
| NEEDS_LOGIN or UNKNOWN without a saved session | Call auth.login.start when login is in scope. Wait for the user if WPF asks. |
| AUTHENTICATED | Search jobs. |
| WAITING_CONFIRM | Wait for WPF approval and query application.status. |
| SUBMISSION_UNCERTAIN | Stop further submissions and ask the user to verify the platform record. |
| SUBMITTED_UNRECORDED | The platform confirmed submission. Report the evidence and local recording failure. Never submit this application again. |
| RATE_LIMITED | Wait at least `error.retryAfterSeconds` before another search. If a later request is limited again, increase the wait. |
| DESCRIPTION_REQUIRED | Get a verified nonempty description with `jobs.detail` before deciding to apply on a platform requiring a JD. |

## Search and details

Call jobs.search with sourceId, keyword, mode: summary and maxResults. For Zhilian, location can contain city and district. Let WPF operate the platform picker; check actualLocation. Omit location to use the current area. When fields is present, it controls the returned job summary. Older builds may ignore summary and return full descriptions.

A jobId is stable. A resultRef is only valid on the same live results page until the next search. Resolve only shortlisted resultRef values through jobs.detail and use the returned jobId for applications. A resultRef cannot authorize an application.

For a Zhilian district filter, `jobs.location.set` accepts `{ sourceId: "zhilian", location: { city, district } }` and returns `verified`, `actualLocation` and `regionParameters`. `jobs.search` accepts the same location and recovers once if the picker fails. On a final failure, inspect `error.initialStage` and `error.stage`.

`jobs.detail` returns `jobId`, `title`, `company`, `salary`, `location`, `url`, `description`, `descriptionSource`, `canPrepareApplication` and `page`. A description is `fetched`, `cache`, or `none`. A full search can return a candidate with `resultRef` and a description while its stable link is unresolved. Use that description for screening and resolve the reference before applying.

By default, the calling AI screens the job with the resume information authorized by the user. When the user requests WPF matching, call `jobs.match` with `arguments: { jobId }` after a full search result or `jobs.detail` has saved the job description. This optional request uses the resume profile and model configured in WPF. A successful reply contains `data.status` (`Matched`, `NeedsReview`, or `NotMatched`) and `data.reason`. Missing profile, missing description, and model failures are operation errors. The caller records any later decision through `application.decide`.

## 51job list applications

- Confirm the WPF build advertises `job51` search and application support. Check login with `auth.status` for `job51`. The user can complete login in the WPF browser if required.
- Search one keyword at a time with `sourceId='job51'`, `city='广州'`, and `mode='summary'`. For a 番禺 search, filter the returned `location` locally. Current 51job search accepts a city and does not accept the Zhilian district picker arguments. Screen the available title, company, salary, location and tags. Report that the full JD was not read.
- Apply only to a result with a stable `jobId` and `applied=false`. Use the same live search page through preparation and submission. `externalJobId` identifies the listing on 51job. `candidateUrl` may be unverified and is optional. WPF checks the target and local blacklist and duplicate records during preparation.
- For autonomous submission, the user saves the exact attachment name in WPF settings and enables the shared grant. Check `app.status` for an active grant that includes `job51` in `sourceIds`. Give the current session ID to the helper for both preparation and submission. For manual approval, leave out `useAutonomousGrant`, wait for WPF approval, and let the user complete the attachment and Send step in the browser.
- WPF selects the saved attachment, sends it once under the active grant, and reads the receipt. Check `state=SUBMITTED`, `evidence` and `databaseRecorded` independently. Stop on `SUBMISSION_UNCERTAIN`. If preparation returns `DEFAULT_ATTACHMENT_REQUIRED`, ask the user to save a default attachment in WPF settings. Never retry a submission with an unclear outcome.

Example using the Skill helper. Run the preparation and submission lines only after the user has authorized submission and you have selected a matching result.

```powershell
$invoke = './scripts/invoke-jobs-cli.ps1'
$app = & $invoke -CliPath $cli -Operation app.status | ConvertFrom-Json
$grant = $app.data.autonomousApply
$session = $app.data.sessionId
if ($app.status -ne 'SUCCESS' -or !$grant.active -or
    $grant.sourceIds -notcontains 'job51' -or $grant.remaining -lt 1) {
    throw '51job autonomous application is not authorized in the current WPF session.'
}

$search = & $invoke -CliPath $cli -Operation jobs.search -Arguments @{
    sourceId = 'job51'
    keyword = 'AI 应用'
    city = '广州'
    mode = 'summary'
    maxResults = 30
} | ConvertFrom-Json
if ($search.status -ne 'SUCCESS') { throw $search.error.message }
$shortlist = $search.data.jobs | Where-Object {
    $_.location -match '番禺' -and $_.jobId -and $_.applied -eq $false
}
$shortlist

# Set $chosenJobId and $matchReason after screening $shortlist against the user's criteria.
if (!$chosenJobId -or !$matchReason -or $shortlist.jobId -notcontains $chosenJobId) {
    throw 'Select one matching job from the shortlist first.'
}
$prepared = & $invoke -CliPath $cli -Operation application.decide -SessionId $session -Arguments @{
    jobId = $chosenJobId
    reason = $matchReason
    decision = 'apply'
    prepare = $true
    useAutonomousGrant = $true
} | ConvertFrom-Json
if ($prepared.status -eq 'SUCCESS' -and $prepared.data.applicationId -and
    $prepared.data.state -eq 'APPROVED' -and $prepared.data.approvalMode -eq 'autonomous' -and
    $prepared.data.surface -eq 'job51_search_card') {
    & $invoke -CliPath $cli -Operation application.submit -SessionId $session -Arguments @{
        applicationId = $prepared.data.applicationId
    }
} else {
    $prepared
}
```

## Submit and read the receipt on Zhilian and 51job

Call application.decide, then application.prepare with a verified jobId. Use application.status with applicationId or jobId to check local state. Submit only a WPF-approved application or one covered by the explicit temporary WPF grant. If the submission is already confirmed, ALREADY_SUBMITTED can carry the previous receipt and duplicate: true. Check state and evidence after submission.

To replace a manual review with an active autonomous grant, cancel the pending `WAITING_CONFIRM` application using `application.cancel`, verify `CANCELLED`, and prepare again with the current WPF grant.

```mermaid
stateDiagram-v2
    [*] --> WAITING_CONFIRM: Prepare for review
    [*] --> APPROVED: Prepare with an active grant
    WAITING_CONFIRM --> APPROVED: Approve in WPF
    WAITING_CONFIRM --> CANCELLED: Reject or cancel
    WAITING_CONFIRM --> EXPIRED: Approval deadline passes
    APPROVED --> EXPIRED: Approval or grant expires
    APPROVED --> NEEDS_HUMAN: Target or login cannot be verified
    APPROVED --> SUBMITTING: Submit once
    SUBMITTING --> SUBMITTED: Confirm and save receipt
    SUBMITTING --> SUBMITTED_UNRECORDED: Confirm but local save fails
    SUBMITTING --> SUBMISSION_UNCERTAIN: Receipt cannot be confirmed
```
