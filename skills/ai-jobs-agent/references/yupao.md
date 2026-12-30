# 鱼泡直聘操作与测试

使用同一 Windows 用户会话中的 WPF、`resume-cli.cmd` 和普通 Chrome。以下命令从技能目录运行，沿用 [SKILL.md](../SKILL.md) 中的 `$cli`、`$invoke`、`$caps` 和 `$operations`。只执行用户授权的阶段。测试默认停在匹配结果。

## 1. 核对连接

技能包只包含操作说明和 CLI 脚本。测试自动招呼需要本地 WPF 构建支持鱼泡审核，且 Chrome 已加载配套的 `ChromeExtension` 0.7.0。用户启动 WPF，在 Chrome 扩展管理页刷新扩展，在鱼泡页面确认登录，点击扩展图标，等待 OK。WPF 的 Chromium 状态与鱼泡无关。不要启动独立 Playwright 会话，也不要直接调用扩展或 WebSocket。

若当前 WPF 没有“确认免费聊并发送给 HR”按钮，将自动发送标为“当前构建未支持”。只测试能力列表中已声明的功能，禁止用其他入口代替最终确认。

```powershell
$platform = $caps.data.platforms | Where-Object sourceId -eq 'yupao'
if ($local.sources -notcontains 'yupao' -or !$platform.search -or !$platform.detail) { throw '当前版本未声明鱼泡搜索或详情支持' }
if ($operations -notcontains 'auth.status') { throw '当前版本缺少 auth.status' }
$auth = & $invoke -CliPath $cli -Operation auth.status -Arguments @{sourceId='yupao'} | ConvertFrom-Json
if ($auth.status -ne 'SUCCESS' -or !$auth.data.chromeConnected) { throw '请检查鱼泡扩展连接' }
```

`authState=UNKNOWN` 是鱼泡的正常返回。连接成功只证明扩展在线，登录由用户在 Chrome 确认。遇到登录、验证码、风控或无法核实的页面时暂停。报告实际错误码和阶段，等待用户处理。

## 2. 测试搜索、JD 和画像匹配

按用户指定条件搜索。以下示例用广州、AI 和最多 3 份 JD。用户在鱼泡页面设置城市，`city` 仅过滤列表。每次只传一个 `keyword`，不用 `location`、`keywords` 或 `jobs.location.set`。使用模型匹配前，确认用户授权使用 WPF 已保存的简历画像和配置的模型。

```powershell
foreach ($op in 'jobs.search','jobs.detail','jobs.match') {
    if ($operations -notcontains $op) { throw "缺少操作 $op" }
}
$search = & $invoke -CliPath $cli -Operation jobs.search -Arguments @{
    sourceId='yupao'; keyword='AI'; city='广州'; maxResults=3
} | ConvertFrom-Json
if ($search.status -ne 'SUCCESS') { throw $search.error.code }
$results = foreach ($job in $search.data.jobs) {
    if (!$job.jobId -or $job.sourceId -ne 'yupao' -or $job.location -notmatch '广州') {
        throw '岗位来源、ID 或城市不符'
    }
    $detail = & $invoke -CliPath $cli -Operation jobs.detail -Arguments @{jobId=$job.jobId} | ConvertFrom-Json
    if ($detail.status -ne 'SUCCESS') { throw $detail.error.code }
    $jd = $detail.data
    if ($jd.jobId -ne $job.jobId -or $jd.title -ne $job.title -or $jd.url -ne $job.url -or
        !$jd.company -or [string]::IsNullOrWhiteSpace($jd.description)) { throw '岗位或 JD 未核实' }
    $match = & $invoke -CliPath $cli -Operation jobs.match -Arguments @{jobId=$job.jobId} | ConvertFrom-Json
    if ($match.status -ne 'SUCCESS') { throw $match.error.code }
    [pscustomobject]@{
        jobId=$job.jobId; title=$jd.title; company=$jd.company; location=$jd.location
        actions=$jd.actions -join '、'; status=$match.data.status; fitLevel=$match.data.fitLevel
        reason=$match.data.reason
    }
}
$results | Format-Table -Wrap
```

未授权模型时只执行搜索和详情，使用用户允许的资料自行筛选。每项结果只报告岗位、公司、地区、可见入口和简短匹配依据，省略画像全文、联系方式、聊天记录及会话标识。

`Matched` 的 `fitLevel` 为 3 表示主要要求有直接经历支撑，2 表示部分直接经历，1 表示主要依靠可迁移能力。缺少等级、`NeedsReview` 或 `NotMatched` 时不自动推荐。缺画像、JD 或模型失败时报告错误。相同级别由用户选择。可见的“免费聊”和“发送简历”只说明入口存在。

## 3. 测试审核与招呼语

### 给 HR 的岗位自我介绍

把 `greeting` 写成一段第一人称的求职自我介绍。先从 JD 选出招聘方最需要解决的一项任务，再从用户授权的经历中挑一个最相关的项目。开头交代专业方向或相关经验，接着说明自己负责什么、怎么做、交付了什么。最后点明这段经历能支撑岗位的哪项工作。

优先用具体成果。没有可核实的数字时，写清交付的功能或解决的问题。区分直接经验和可迁移经验，避免把相似项目说成已经做过 JD 中的全部工作。省去寒暄、泛泛自夸、技能堆砌和例行提问。写完后检查这段话换到其他岗位是否仍然适用，若是，就补上本岗位独有的任务和项目细节。

以下是虚构的项目示例，具体经历须按候选人的实际情况替换。

> 我负责过客服工单系统的流程开发，用 Python 接入问题分类和派单服务，给失败任务增加了重试和人工接管功能。这段经验能用于贵团队的智能客服工作流开发。

### 准备审核

用户明确要求测试审核时，选择以下一条路径，避免同一岗位重复准备。

- **工作台路径**。用户在鱼泡工作台搜索后点击“匹配本页并准备招呼”。核对是否跳过黑名单、已跳过、已登记招呼语或有未完成申请的岗位。唯一最高等级匹配应打开审核窗，同级时由用户选岗。用户在审核窗手动填写招呼语。
- **CLI 路径**。用户明确指定要准备的岗位后，先用 `application.status` 按 `jobId` 和 `action` 检查已有记录。已有待审、已发或待核实记录时停止。仅在 `manualActions` 包含 `send_greeting` 且当前构建支持 `application.decide` 时使用下例。此操作写入筛选决定并打开审核窗。当前 WPF 声明 `greetingRequired=true`，准备招呼语时必须传入正文，缺失或格式不符会返回 `INVALID_GREETING`。成功后核对 `data.draftReady=true`。

```powershell
# $chosen 必须是用户选定的 $results 中的一条记录
# 调用前由智能体按该岗位 JD 和用户授权的真实经历撰写 $greeting
# 使用单行文字，最多 300 字，写清岗位任务、本人贡献和项目成果
if ([string]::IsNullOrWhiteSpace($greeting) -or $greeting.Trim().Length -gt 300 -or $greeting -match '[\r\n]') {
    throw '请先准备 300 字以内的单行招呼语'
}
if (!$chosen.jobId -or $chosen.status -ne 'Matched' -or $results.jobId -notcontains $chosen.jobId -or
    $platform.manualActions -notcontains 'send_greeting' -or $operations -notcontains 'application.decide' -or
    $operations -notcontains 'application.status') { throw '请先核对岗位和审核能力' }
$prior = & $invoke -CliPath $cli -Operation application.status -Arguments @{
    jobId=$chosen.jobId; action='send_greeting'
} | ConvertFrom-Json
if ($prior.error.code -ne 'APPLICATION_NOT_FOUND' -and $prior.data.state -notin 'CANCELLED','EXPIRED') {
    throw '已有记录或状态无法确认'
}
$review = & $invoke -CliPath $cli -Operation application.decide -Arguments @{
    jobId=$chosen.jobId; decision='apply'; prepare=$true; action='send_greeting'; reason=$chosen.reason
    greeting=$greeting
} | ConvertFrom-Json
if ($review.status -ne 'WAITING_CONFIRM') { throw $review.error.code }
if (!$review.data.applicationId -or !$review.data.draftReady) { throw '请核对审核状态和招呼语正文' }
$review.data | Select-Object applicationId,jobId,action,state,draftReady
```

默认在审核窗停下。用户可关闭窗口取消本次审核，AI 再查状态。仅在用户要求测试真实会话时，由用户亲自选择以下路径：

- **自动发送**。用户核对公司、岗位和完整招呼语，明确决定发送后亲自点击“确认免费聊并发送给 HR”。这一步可能直接触发鱼泡默认消息。软件自动复核 JD，点击一次“免费聊”，核对会话、填入并发送。保持目标标签在前台。出现默认消息、已有草稿或目标不符时应暂停。AI 不代点、不按 Enter、不调用 `application.submit`。
- **手动处理**。用户点击“手动处理：复制招呼语并打开岗位”，自行核对会话。“免费聊”可能发出平台默认消息，测试填入时优先使用已核实的会话。用户点击“核对当前会话并填入招呼语”后核对聊天框。只有用户决定真实发送时才亲自点击“确认发送给 HR”。修改 WPF 草稿后应重新确认。
- 简历使用独立的 `send_resume`，由用户手动发送并登记。

## 4. 核对结果与交付测试报告

通过 `application.status` 查询本次 `applicationId`，或按 `jobId` 和 `action='send_greeting'` 查询。只读取实际状态，不根据按钮、聊天框或历史记录推断成功。

```powershell
if ($operations -notcontains 'application.status') { throw '当前版本缺少状态查询' }
# 工作台路径使用用户确认的岗位 ID，CLI 路径使用 $review.data.applicationId
$lookup = if ($review.data.applicationId) { @{applicationId=$review.data.applicationId} }
          else { @{jobId=$chosenJobId; action='send_greeting'} }
$status = & $invoke -CliPath $cli -Operation application.status -Arguments $lookup | ConvertFrom-Json
if (!$status.data.state) { throw $status.error.code }
$status.data | Select-Object jobId,action,state,evidence,errorCode
```

| 状态 | 处理 |
| --- | --- |
| WAITING_CONFIRM | 等待用户。填入聊天框仍属于待确认。 |
| CANCELLED / EXPIRED | 本次审核结束。 |
| SUBMITTING | 等待结果，只查询状态。 |
| SUBMITTED | 核对 `evidence`，区分本次同文消息的“已读”“送达”和用户手动登记。 |
| SUBMISSION_UNCERTAIN | 停止重试。用户在工作台选择该岗位，点击“核对待确认的招呼语”，核对原会话后决定是否登记。 |

报告包含 WPF 能力、扩展版本、测试范围、每一步预期与实际结果、错误码、可复现步骤、是否发生真实发送以及未验证项。故障记录只保留必要的岗位和状态字段。
