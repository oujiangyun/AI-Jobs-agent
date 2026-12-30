# ai-jobs-agent 技能与 CLI 改进建议

> 基于 2026-12-13 一次真实投递实测（智联招聘，2 单成功提交）整理。
> 每条都标注了现象、根因、建议改法和实测证据，可直接作为 issue 拆解。

---

## 0. 复现环境

| 项 | 值 |
|---|---|
| 操作系统 | Windows 10/11，本地执行 |
| Shell | PowerShell 7 (pwsh)，前台命令 15s 后自动转后台 |
| WPF 进程 | `MonkeyJob.exe`，PID 22296 |
| WPF 路径 | `F:\WorkSpace\Repos\AI-Jobs-agent\MonkeyJob\bin\Debug\net11.0-windows\MonkeyJob.exe` |
| CLI 路径 | `F:\WorkSpace\Repos\AI-Jobs-agent\resume-cli\resume-cli.cmd` |
| 技能安装位置 | `...\.doubao\agent_mode\workspace\.user_skills\ai-jobs-agent\` |
| appVersion | 1.0.0.0 |
| 平台 | 智联（zhilian），账号已保存会话，可自动恢复登录 |
| 实测结果 | 2 单 SUBMITTED（合邦自动化·上位机软件工程师；博瑞迪·资深后端工程师） |

**结论先行**：执行链路（登录恢复 → 审批 → 提交 → 回执）已经可用且稳定；
问题集中在**"发现"（找不到 CLI）**、**"筛选"（找不到分区岗位、数据不可比较）**、**"反馈"（返回体过大、静默失败）**三处。

---

## 1. 技能安装与 CLI 定位

### ISSUE-01 · 初版技能无定位机制 [P0]

**现象**：第一版 `SKILL.md` 只写"在 checkout 里找，或询问路径"。AI 按字面理解做了全盘递归搜索
（`C:\Users\admin`、`D:\`、`E:\` 下递归找 `resume-cli.cmd`），数分钟未结束，被迫终止。

**影响**：首次使用几乎必然失败，且消耗大量磁盘 IO。

**建议**：技能必须自带一个有界定位脚本（已由 `find-jobs-cli.ps1` 解决），并在 SKILL.md
中明确"禁止扫描整盘"，这一句约束非常关键，请保留。

**实测证据**：初版执行 `Get-ChildItem -Recurse -Filter resume-cli.cmd` 超时被杀。

---

### ISSUE-02 · 定位脚本过度依赖"WPF 进程在跑" [P0]

**现象**：`find-jobs-cli.ps1` 的搜索起点是
1) `Get-Process -Name MonkeyJob` 的进程目录；
2) `(Get-Location)`；
3) `$PSScriptRoot`。
然后向上爬 7 层目录。

本次实际命中路径来自第 1 条（运行中的 WPF）。第 2、3 条在技能安装于
`.user_skills` 时完全无效（该目录到 F 盘无可达路径）。

**影响**：**WPF 未启动时，脚本必然抛 `CLI_NOT_FOUND`**，即使 CLI 其实装在本机。

**建议**：补充三级兜底，按优先级串行尝试：

```powershell
# 1) WPF 写入的配置文件（最优）
$appData   = Join-Path $env:APPDATA 'AI-Jobs-agent\cli.path'
# 2) 注册表（安装器写入）
$reg       = 'HKCU:\SOFTWARE\AI-Jobs-agent'  # 值名 CliPath
# 3) 常见安装根目录下的固定深度扫描
$candidates = @(
  "$env:LOCALAPPDATA\Programs\AI-Jobs-agent",
  "$env:ProgramFiles\AI-Jobs-agent",
  "${env:ProgramFiles(x86)}\AI-Jobs-agent"
)
```

同时**放宽硬编码线索**：现在只认进程名 `MonkeyJob` 与文件名 `resume-cli.cmd`，
发布版若改名即失效。建议改为"匹配 `*Jobs*.exe` / `resume-cli*.cmd`"的宽松匹配。

---

### ISSUE-03 · 定位成功后不落盘 [P0]

**现象**：脚本支持读 `$env:AI_JOBS_AGENT_CLI`，但**没有任何代码写入该变量**。
每次会话都要重新定位一遍。

**建议**：定位成功后持久化，后续会话零成本：

```powershell
[Environment]::SetEnvironmentVariable('AI_JOBS_AGENT_CLI', $path, 'User')
```

并在 SKILL.md 中写明"首次定位后写入用户环境变量，下次直接读取"。

---

### ISSUE-04 · 附带文档相对路径断链 [P1]

**现象**：`SKILL.md` 第 10 行引用 `../../AI-CLI-操作指南.md`。
技能安装到 `.user_skills\ai-jobs-agent\` 后，该相对路径指向 skills 根目录，文件不存在。

**建议**：技能目录自带 `references/` 子目录，正文改为技能内路径：

```
ai-jobs-agent/
├─ SKILL.md
├─ references/
│  ├─ AI-CLI-操作指南.md
│  └─ troubleshooting.md
└─ scripts/
```

---

## 2. CLI 接口设计

### ISSUE-05 · city 白名单不透明 [P1]

**现象**：按"广州番禺"搜索返回
`{"code":"UNSUPPORTED_CITY","message":"当前智联搜索支持广州、北京、上海、深圳、武汉、成都和不限"}`。
只能退化为"广州"搜索，再由 AI 在结果里按 `location` 字符串人工筛"番禺/海珠"。

**影响**：用户的高频真实需求（"番禺的""海珠的"）无法一次命中，必须多次搜索 + 后处理。

**建议**：
1. `capabilities` 增加 `supportedCities: [...]` 与 `districtFilter: true|false`；
2. 最好直接支持 `district: "番禺"` 参数（智联页面本身有区域筛选，可复用）。

---

### ISSUE-06 · jobs.search 过重、缺少字段裁剪 [P0]

**现象**：`maxResults: 25` 的一次搜索耗时 1–2 分钟以上（CLI 需逐张卡片点击、读取右侧详情面板）。
且每条结果都携带完整 `description`（数千字中文）。

**影响**：
- 超过 shell 15s 前台预算，必然转后台，交互体验差；
- 输出体积大，模型上下文被大量无用文本占用。

**建议**：增加 `fields` 参数，支持"轻量列表模式"：

```json
{"operation":"jobs.search","arguments":{
  "sourceId":"zhilian","keyword":"AI Agent","city":"广州","maxResults":30,
  "fields":["id","title","company","salary","location","tags","url"]
}}
```

轻量模式只解析列表卡片、不点进详情，预期速度可提升 5–10 倍。
详情仍由 `jobs.detail` 按需获取，符合"先粗筛、后精读"的自然流程。

---

### ISSUE-07 · 卡片点击失败静默跳过 [P1]

**现象**：
```json
"unresolvedJobCount": 9,
"cardFailures": {"click_card:pointer_intercepted": 9}
```

另一轮 `jobCards: []`、`selectedJobDescription: ""` 但 `status: SUCCESS`。

**影响**：AI 无法判断是反爬、页面改版、还是滚动/遮挡问题；用户看到的岗位数莫名偏少。

**建议**：
- 把失败原因码写入 `warnings[]` 并附首张失败卡片的截图路径；
- 支持 `retryFailed: true`，自动重试 1–2 次；
- 若失败率超过阈值（如 30%），返回 `NEEDS_HUMAN` 而不是 `SUCCESS`。

---

### ISSUE-08 · 返回体过大，关键结论被淹没 [P0]

**现象**：`application.submit` 的 `data.page.text` 包含整页 DOM 文本（数万字符），
真正的结论 `state: "SUBMITTED"`、`evidence` 埋在中间；`jobLinks` 又有 20+ 条无关相似岗位。

**建议**：
- 增加 `verbose: false`（默认 false）或 `--quiet`；
- 精简返回只保留：`state`、`evidence`、`jobTitle`、`company`、`url`、`submittedAt`；
- 页面全文改为可选 `includePageText: true`，或写入 `logs/` 并返回路径。

---

### ISSUE-09 · 缺少"我的申请列表" [P1]

**现象**：`application.status` 只能按 `applicationId` 或 `jobId` 单条查询。

**影响**：SKILL.md 要求"避免重复投递已投岗位"，但 AI 没有任何接口能确认"这个岗位我投过没有"。
本次我依靠自己维护的会话上下文才避免了重复。

**建议**：新增 `applications.list`：

```json
{"operation":"applications.list","arguments":{"sourceId":"zhilian","limit":50,
  "since":"2026-12-01"}}
```

返回 `[{applicationId, jobId, jobTitle, company, state, submittedAt}]`。

---

### ISSUE-10 · submit 幂等性不可见 [P1]

**现象**：文档规定"每个岗位只提交一次"，但返回体没有 `duplicate` 标记。

**建议**：`application.submit` 返回 `duplicate: false|true`；重复时返回
`ALREADY_SUBMITTED` 而非成功，便于定位误操作。

---

### ISSUE-11 · 每次调用冷启动开销 [P2]

**现象**：每次操作都是独立进程 → 连 Windows 命名管道 → 返回 → 退出。
一次完整投递链路要调 5 次以上（status→auth→search→decide→prepare→status→submit→status）。

**建议**：支持 `execute --batch request1.json request2.json ...`，
或提供常驻模式复用管道连接。

---

## 3. 审批与提交流程

### ISSUE-12 · 时间戳时区不统一 [P2]

**现象**：`prepare` 返回 `"expiresAt":"2026-12-13T03:05:09.4181733+00:00"`（UTC），
本地为 UTC+8 的 11:05，需要人工换算；而同一条返回中 `timestamp` 又是 `+08:00`。

**建议**：统一使用 `+08:00`，或额外提供 `expiresAtLocal` 字段。

---

### ISSUE-13 · 批量投递时人机往返成本高 [P2]

**现象**：每单 `prepare` 都要用户在 WPF 点一次确认（15 分钟有效）。
SKILL.md 提到 `useAutonomousGrant`，但明确"CLI 请求不能创建 grant"，
且 `app.status` 里 `autonomousApply.remaining` 恒为 0。

**建议**：在 WPF 侧提供"本次会话授权 N 单"的开关（建议 N 可配，默认 1），
并让 `app.status` 正确回读 `remaining` 与 `expiresAt`。
这样 AI 可以先向用户确认"N 单"，再一次性跑完，同时保留人工可中断的能力。

---

### ISSUE-14 · SKILL.md 缺少状态决策树 [P1]

**现象**：SKILL.md 只说"先跑 capabilities 和 app status"，但没有说明
`browserReady: false` 之后该走哪一步。实际情况是：

```
app.status → browserReady:false
   ↓ 直接跑 auth.status?
auth.status → NEEDS_HUMAN / BROWSER_NOT_READY，但 hasSavedSession:true
   ↓ 此时应该用 auth.login.start（不是 browser.open）
auth.login.start → authState: AUTHENTICATED（一步恢复）
```

**建议**：在 SKILL.md 中加入明确决策表：

| 观测状态 | 首选动作 |
|---|---|
| `browserReady: false` 且 `hasSavedSession: true` | `auth.login.start` |
| `browserReady: false` 且无保存会话 | `browser.open` → 人工登录 |
| `authState: BROWSER_NOT_READY` | 先 `browser.window.status` 再决定 |
| `CLI_NOT_FOUND` | 请用户启动 WPF 或提供路径（禁止扫盘） |
| `SUBMISSION_UNCERTAIN` | 停止后续投递，请用户在平台核对 |

---

## 4. 数据可匹配性（对"选岗质量"影响最大）

### ISSUE-15 · 缺少结构化任职要求 [P1]

**现象**：`3-5年`、`本科`、`精通 Python`、`硕士及以上`、`招2人` 全部散落在中文长文本里。
AI 只能通篇阅读后自行推断，无法做硬性门槛过滤。

本次实例：祈福医院岗位 2-3.5万·13薪，实际要求"计算机或生物信息学**硕士** + 中医药背景"，
只能靠 AI 读完全文才排除。

**建议**：结果中增加结构化字段：

```json
"requirements": {
  "yearsMin": 3, "yearsMax": 5,
  "education": "本科",
  "headcount": 2,
  "skills": ["Python","Django","Flask","MySQL"],
  "skillsMust": ["Python"],
  "skillsNice": ["向量数据库","Fine-tuning","Docker/K8s"]
}
```

---

### ISSUE-16 · 薪资格式不统一 [P1]

**现象**：同一批结果中混用四种写法：
`1-1.5万·13薪`、`8000-12000元·13薪`、`15K~20k`、`7000-12000元`。

**建议**：统一返回数值字段：

```json
"salary": {"min": 10000, "max": 15000, "currency": "CNY",
           "period": "month", "monthsPerYear": 13, "raw": "1-1.5万·13薪"}
```

---

### ISSUE-17 · 无匹配度输入口 [P2]

**建议**：允许 CLI 接收一份"候选人画像"（语言栈、年限、期望城市、是否接受出差、是否接受外包），
返回 `matchScore: 0-1` 与 `matchReasons: []`。
这样 AI 的推荐可以给出可解释的依据，而不是依赖临场判断。

---

## 5. 健壮性与可观测性

### ISSUE-18 · 长任务无进度输出 [P1]

**现象**：`jobs.search` / `application.prepare` 动辄 1–2 分钟，期间完全静默；
在外层 shell（前台 15s 预算）中必然被转为后台任务。

**建议**：
- 增加 `--progress`，把"已处理 5/25 张卡片"写入 stderr 或日志文件；
- 或提供 `logs/last-run.log`，最后一行写总结状态。

---

### ISSUE-19 · NEEDS_HUMAN 缺少证据附件 [P1]

**现象**：`BROWSER_NOT_READY`、`SUBMISSION_UNCERTAIN` 只返回文字原因。

**建议**：附带 `screenshotPath`、`pageUrl`、`pageTitle`，
让用户与 AI 都能直接看到卡在哪一步。

---

### ISSUE-20 · 建议新增 doctor 自检子命令 [P2]

**建议**：一条命令输出完整环境体检，替代当前需要 4 次调用才能拼出的信息：

```powershell
resume-cli.cmd doctor
# CLI 路径 / WPF 进程与版本 / browserReady / authState(各 source)
# 剩余授权单数 / 支持的 operation 与 city 白名单 / 最近一次错误码
```

---

## 6. 优先级汇总

| 优先级 | Issue | 改进项 | 影响面 |
|---|---|---|---|
| P0 | 02 / 03 | 定位兜底（配置文件 + 注册表 + 宽松匹配）+ 环境变量持久化 | 决定技能能否开箱即用 |
| P0 | 06 | `fields` 精简搜索，跳过详情读取 | 决定单次任务速度与稳定性 |
| P0 | 08 | `verbose:false` / `--quiet`，剔除页面全文 | 决定 AI 能否稳定读出结论 |
| P1 | 04 | `references/` 目录，修复文档断链 | 首次使用体验 |
| P1 | 05 | `district` 过滤 + capabilities 暴露城市白名单 | 直接对应"番禺/海珠"真实需求 |
| P1 | 07 | 失败原因透出 + 重试开关 | 搜索结果的完整性 |
| P1 | 09 / 10 | `applications.list` + submit 幂等标记 | 避免重复投递、支持复盘 |
| P1 | 14 | SKILL.md 状态决策树 | 减少 AI 试错调用 |
| P1 | 15 / 16 | `requirements` / `salary` 结构化 | 决定选岗准确率 |
| P1 | 18 / 19 | 进度输出 + 失败截图 | 可观测性 |
| P2 | 11 / 12 / 13 / 17 / 20 | 批处理、时区、会话级授权、画像匹配、doctor | 长期体验 |

---

## 7. 附：本次实测的完整调用链（可作回归用例）

```
1. find-jobs-cli.ps1                    → CLI_FOUND（依赖运行中的 MonkeyJob 进程）
2. resume-cli.cmd capabilities          → 6 个 operation，sources: boss/zhilian/job51
3. invoke-jobs-cli.ps1 app.status       → browserReady:false, sessionId 已返回
4. invoke-jobs-cli.ps1 auth.status      → NEEDS_HUMAN / BROWSER_NOT_READY, hasSavedSession:true
5. invoke-jobs-cli.ps1 auth.login.start → AUTHENTICATED（一步恢复，验证 ISSUE-14 的决策链）
6. jobs.search(".NET", 广州, 15)         → 12 条，约 90s
7. jobs.search("C#",   广州, 30)         → 20 条，约 100s
8. jobs.search("上位机", 广州, 25)        → 20 条，约 80s
9. application.decide(apply)            → SUCCESS
10. application.prepare                 → WAITING_CONFIRM，WPF 弹窗
11. application.status                  → APPROVED（用户点击后 7s）
12. application.submit + sessionId      → SUBMITTED，evidence 完整
```

**耗时分布（单次任务）**：搜索 3 次约 4.5 分钟，占比最大。
这正是 ISSUE-06（字段裁剪）被列为 P0 的原因。