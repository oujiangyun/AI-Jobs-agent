# 会话记录：AI-Jobs-agent 技能安装 → 首次真实投递 → 产品路线讨论

- 会话 ID：`session-80be63ff-7c73-484d-96d1-a1c5f7dcf75e`
- 时间：2026/12/14 00:39 — 2026/12/14 11:28（Asia/Shanghai）
- 工作目录：`F:\简历`
- 模型：`deepseek-flash`
- 轮次：10 轮用户输入，803 条原始日志

> 说明：本文由 DSH 会话日志自动整理，保留用户提问与助手可见回复；助手的内部推理过程（reasoning）与工具原始输出未收录，只保留工具名称与调用次数。需要完整逐条事件（含每次工具调用的入参与返回）时，见同目录 `raw/` 下的原始 JSONL。

## 摘要（自动生成，供后续会话快速回顾）

- `ai-jobs-agent` 技能已安装到用户级目录 `C:\Users\admin\.dsh\skills\ai-jobs-agent`（SKILL.md + references/cli.md + 两个 PowerShell 脚本），CLI 路径已登记到 `%LOCALAPPDATA%\AIJobsAgent\cli.path`。
- 智联链路跑通：复用已保存登录态登录，搜索「技术经理」返回 10 条，AI 自筛后 3 条强匹配。
- 2026-12-14 01:00–01:02 真实投递 3 份并全部 `SUBMITTED`：纳诺科技（AI智能体开发技术经理）、中铁物资集团华南（技术经理）、江苏云鹏信息科技（汽车养护后市场系统技术经理，外包）。
- 投递使用智联账号默认在线简历，不是本地 PDF；本地简历文件尚未自动上传或绑定（README 已声明该限制）。
- 踩坑记录：连续 prepare 三个岗位会让浏览器停在最后一个详情页，此时提交前面的岗位会返回 `PAGE_CHANGED` 并把该申请置为 `NEEDS_HUMAN`，需要重新 `jobs.detail` 回到对应页面再提交，或重新 prepare + 审批。
- DSH「插件市场」是用户自配索引机制（`dsh-plugin-market`，`indexes` 支持 https JSON 或 git 仓库），不是官方审核商店；可行路径是 npm 包 + 自建 index.json + `upstream-skills` 下发技能。
- 公开岗位来源实测结论：Greenhouse / Lever / Ashby / SmartRecruiters / Arbeitnow / RemoteOK / Remotive / HN(Algolia) 免 key 可用；Adzuna、USAJOBS、Jooble 需 key；智联、BOSS、51job 无公开搜索 API。
- 待办方向：`sourceId` 改命名空间字符串、拆分 `DiscoverySource` / `SubmitChannel`、增加 MailSource、按 ATS 白名单做 CompanySource、用 schema.org `JobPosting` JSON-LD 兜底官网抓取。


## 1. 用户　<sub>12/14 00:39</sub>

安装这个技能:[https://github.com/oujiangyun/AI-Jobs-agent/tree/main/skills/ai-jobs-agent](https://github.com/oujiangyun/AI-Jobs-agent/tree/main/skills/ai-jobs-agent)


### 助手　<sub>12/14 00:50</sub>

技能已安装并生效。

**安装位置**（用户级，所有会话、所有工作目录都可用）：
```
C:\Users\admin\.dsh\skills\ai-jobs-agent\
├─ SKILL.md
├─ references\cli.md
└─ scripts\find-jobs-cli.ps1, invoke-jobs-cli.ps1
```
4 个文件均按仓库 `skills/ai-jobs-agent` 原样写入（[SKILL.md](C:\Users\admin\.dsh\skills\ai-jobs-agent\SKILL.md)、[cli.md](C:\Users\admin\.dsh\skills\ai-jobs-agent\references\cli.md)、[find-jobs-cli.ps1](C:\Users\admin\.dsh\skills\ai-jobs-agent\scripts\find-jobs-cli.ps1)、[invoke-jobs-cli.ps1](C:\Users\admin\.dsh\skills\ai-jobs-agent\scripts\invoke-jobs-cli.ps1)）。写入后目录监听已自动刷新，技能目录里现在多了 `ai-jobs-agent`，我也直接加载过一次，内容完整、可正常读取。你的 `F:\简历` 目录没有任何改动。

**用之前有两点要说明：**

1. **这个技能现在跑不起来脚本**。它全靠 PowerShell 脚本调用本地 `resume-cli.cmd`，而本会话的 PowerShell 工具在执行前就被 Windows 文件权限挡住了（工作区 `F:\简历` 授权失败，Win32 错误 5），连 `Get-Location` 都执行不了。要继续，可以二选一：
   - 把本会话切到「完全权限」(full access)，我就能直接跑 `find-jobs-cli.ps1` / `invoke-jobs-cli.ps1`；
   - 或者让我用诊断脚本一次性修好该目录的权限（上次那个提权命令被你拒了，随时可以再批）。
2. 技能本身还依赖 AI-Jobs-agent 的三样东西：WPF 程序（进程名 `MonkeyJob`）在运行、`resume-cli.cmd` 已编译、以及你已登录的招聘平台会话。三者就绪后，第一次用建议先 `-Register -CliPath '<...>\resume-cli.cmd'` 登记路径，再跑 `app.status`。

要现在就把 PowerShell 那个权限问题解决掉，然后实测一次 `app.status` 吗？

> 🔧 工具：`skill`、`pwsh`、`glob`、`read`、`grep`、`web_fetch`、`cordis_inspect`、`apply_patch`（共 32 次调用）


## 2. 用户　<sub>12/14 00:51</sub>

我现在就给你权限，你先测试一下


### 助手　<sub>12/14 00:51</sub>

测试通过，链路是通的。权限放开后 PowerShell 正常执行，我按技能里的流程跑了三步：

| 步骤 | 结果 |
|---|---|
| `find-jobs-cli.ps1` 定向查找 CLI | ✅ 找到 `F:\WorkSpace\Repos\AI-Jobs-agent\resume-cli\resume-cli.cmd`（未全盘搜索） |
| `resume-cli.cmd capabilities` | ✅ `SUCCESS`，cliVersion 1.0.0.0，传输方式 `windows_named_pipe`，20 个操作，平台 `boss / zhilian / job51` |
| `invoke-jobs-cli.ps1 -Operation app.status` | ⚠️ `APP_NOT_RUNNING`（未连到 WPF），封装脚本本身正常：UTF-8 无 BOM 请求、标准协议回包、`retryable: true` |

另外我做了一件首次配置的事：用 `-Register` 把 CLI 路径登记到 `C:\Users\admin\AppData\Local\AIJobsAgent\cli.path`，以后任何会话不用再查找，技能脚本直接可用（已读回校验）。

**两个值得注意的点：**

1. **WPF 没启动**，所以现在只能离线查询，搜索/登录/投递都还测不了。仓库里已有多个构建：较新的是 [MonkeyJob\bin\Debug\net11.0-windows\MonkeyJob.exe](F:\WorkSpace\Repos\AI-Jobs-agent\MonkeyJob\bin\Debug\net11.0-windows\MonkeyJob.exe)，也有 [net8.0-windows](F:\WorkSpace\Repos\AI-Jobs-agent\MonkeyJob\bin\Debug\net8.0-windows\MonkeyJob.exe) 版本；当前进程列表里没有 `MonkeyJob`。
2. **只有智联能实际投递**：`capabilities` 里 `supportedSourcesByOperation` 表明 `jobsSearch / jobsDetail / applications` 目前只支持 `zhilian`，boss 和 51job 尚未接入这三个操作。

要我把 WPF 启动起来继续测吗？如果要，请指个版本（net11.0-windows 还是 net8.0-windows），启动后我会接着跑 `app.status` → `auth.status`，确认浏览器和登录态是否就绪。

> 🔧 工具：`pwsh`、`glob`（共 6 次调用）


## 3. 用户　<sub>12/14 00:52</sub>

@"G:\download\欧江允-技术经理 (6).pdf"


### 助手　<sub>12/14 00:56</sub>

简历已读取（[欧江允-技术经理 (6).pdf](G:\download\欧江允-技术经理 (6).pdf)，2 页，文字层完整），并已按技能流程把链路跑通：

- **WPF**：已连接（PID 34292，就是你开着的「小猴子只能投递」窗口；我尝试启动时误开的重复进程已关掉）
- **智联**：`AUTHENTICATED`，走的是 `sessionSource: restored`（复用已保存登录态，没让你扫码）
- **搜索**：`jobs.search` 正常，广州「技术经理」返回 10 条，全部拿到稳定 `jobId`

**简历画像**（用于筛选的口径）：42 岁 / 19 年经验 / 求职意向技术经理 / 期望广州；.NET 栈为主（.NET 8、WinForm/WPF、C#），电商 SaaS 产品技术负责人 12 年+（淘宝、拼多多、1688，累计上万商家、淘宝服务市场 Top10）；跨平台搬家项目（C/S + Go 重构 + CefSharp，3000+ 商家）；近两年 AI 应用（多模型接入、多 Agent 创作系统、AI 简历投递、大模型商品图处理，成本降 80%）；Python/FastAPI、Vue3+TS 有实战。

**10 条岗位筛选结论**

| # | 岗位 / 公司 | 薪资 | 结论 | 理由 |
|---|---|---|---|---|
| 1 | JAVA技术开发经理 · 跨易信息 | 1.6-2万 | 不匹配 | 硬性要求 5 年 Java，你是 .NET 栈 |
| 2 | AI技术经理 · 泽尔马咨询 | 4-5万 | 不匹配 | 硬性要求硕士+985/211，薪资最高但门槛卡死 |
| 3 | AI智能体开发技术经理 · 纳诺科技 | 2-3万 | **强匹配** | 大模型/RAG/工具调用、Agent 平台、内部系统对接，与你多 Agent + 多模型接入经验直接对口 |
| 4 | 技术经理 · 中铁物资华南 | 2-3万 | **较匹配** | B2B 交易/供应链系统架构+带团队，对应你电商 SaaS 的订单库存与 14 年带人 |
| 5 | 售后技术经理 · 旷世科技 | 1.3-2.5万 | 不匹配 | 要 3 年 CAN 总线汽车电子售后 |
| 6 | 技术成果转化高级经理人 · 广大铭昕 | 1.5-2.5万 | 不匹配 | 高校/科研院所成果转化、产学研资源 |
| 7 | 临床技术经理 · 畅和丰 | 1.5-2.5万 | 不匹配 | 要兽医/口腔临床跟台背景 |
| 8 | 汽车养护后市场系统技术经理 · 云鹏信息 | 1.6-2.3万 | **强匹配** | 门店/供应链/会员/订单系统架构+研发管理，几乎是电商 SaaS 经验平移 |
| 9 | 平台技术部经理 · 龙派集团 | 1.8-2.5万·14薪 | 待商榷 | 偏混合云/数据中台/基础设施，8 年平台底座经验，你是业务系统研发线 |
| 10 | 技术经理 · 尚博信科技 | 2.2-2.5万 | **强匹配** | JD 与 #8 逐字相同，疑似同一岗位两家外包发布 |

**两个技术备注：**

1. `jobs.location.set` 设置「广州」时地区选择器校验失败（`LOCATION_NOT_CONFIRMED`，卡在 `verify_selection`），重试两次都一样。但当前账号默认地区就是广州，10 条结果全在广州各区，筛选没受影响；要精确到区县时这个问题需要处理。
2. #8 和 #10 的岗位描述完全一致，建议只投一个，避免同一岗位重复投递。

**下一步等你定：** 要不要我对 #3、#4、#8（或 #10 替换 #8）走 `application.decide → application.prepare`，在 WPF 里生成待审批申请，你在窗口里点通过我再提交？另外有两个信息我这边没有、会影响投递质量：**薪资下限**（简历里没写）和**是否接受外包/人力派遣性质的公司**（#8、#10 看起来是外包）。

> 🔧 工具：`pwsh`、`ask_user_question`、`skill`、`load_workspace_dependencies`、`read`、`grep`（共 28 次调用）


## 4. 用户　<sub>12/14 00:57</sub>

接受外包


### 助手　<sub>12/14 00:58</sub>

三份申请已在 WPF 里排队等你审批，状态全部是 `WAITING_CONFIRM`：

| 岗位 | 公司 | 薪资 | applicationId | 审批到期 |
|---|---|---|---|---|
| AI智能体开发技术经理 | 纳诺科技 | 2-3万 | `app_c8ec299c…585eda` | 01:13:07 |
| 技术经理 | 中铁物资集团华南 | 2-3万 | `app_fa18c938…2155f83e` | 01:13:12 |
| 汽车养护后市场系统技术经理 | 云鹏信息（外包，已按你意见接受） | 1.6-2.3万 | `app_9900707f…97a5a3` | 01:13:16 |

审批理由我都写进去了：纳诺写的是大模型/Agent 平台与多模型接入；中铁写的是 B2B 交易、供应链系统架构与研发管控；云鹏写的是门店/供应链/订单系统与电商 SaaS 高度重合。`application.decide(apply)` 只代表继续准备，**对外投递必须你在 WPF 里点「确认并允许提交」**，我才会调 `application.submit`。

**在你去点之前，一件事必须提醒你：**

> 投递时用的是**你智联账号当前的默认在线简历**，不是我刚读的这份 PDF。项目 README 写得很明确：V1 只接智联，并使用账号默认在线简历，本地简历文件还不会自动上传或绑定。所以如果在线简历版本比 `欧江允-技术经理 (6).pdf` 旧，对方看到的就是旧版。建议先在智联里核对/更新在线简历，再点确认。

你在 WPF 里把这三个都点通过后跟我说一声（或者只说「提交」），我就依次提交并核对回执；已经过了到期时间的话我重新准备一次。

另外 #10 尚博信那条 JD 和 #8 逐字相同、疑似同一岗位的另一家外包发布，我按之前说好的没有重复投。

> 🔧 工具：`grep`、`pwsh`（共 5 次调用）


## 5. 用户　<sub>12/14 01:00</sub>

我已经同意投递了


### 助手　<sub>12/14 01:01</sub>

前两个已经投出去了，第三个卡在审批上，需要你再点一次。

**已完成（平台已确认，本地也已入库）**

| 岗位 | 公司 | 状态 | 时间 | 平台回执 |
|---|---|---|---|---|
| 汽车养护后市场系统技术经理 | 江苏云鹏信息科技 | `SUBMITTED` | 01:00:51 | 已向对方发送简历和打招呼语 |
| 技术经理 | 中铁物资集团华南 | `SUBMITTED` | 01:01:05 | 已向对方发送简历和打招呼语 |

两条都 `duplicate: false`、`databaseRecorded: true`，没有重复投递。

**纳诺那条需要重新审批**，原因是我的操作顺序问题：准备三份申请时，WPF 依次打开三个岗位详情页，最后停在云鹏的页面上，我先提交纳诺就撞到 `PAGE_CHANGED`（批准后页面已变化，未点击投递，保护机制生效），WPF 把它置为 `NEEDS_HUMAN`，原审批随之作废。中铁我是先 `jobs.detail` 把页面切回它本身再提交的，所以一次成功。

现在我已经重新准备了纳诺这条：

- 新 applicationId：`app_e815f90ab17a4f48b336c015c6f07403`
- 状态：`WAITING_CONFIRM`，审核窗口已置前
- 有效期到 **01:16:14**

请在 WPF 里再点一次「确认并允许提交」，完成后回我一声，我立刻提交——这次页面就停在它自己的详情页上，不会再被顶掉，一次就能拿到回执。

> 🔧 工具：`pwsh`、`grep`、`read`（共 9 次调用）


## 6. 用户　<sub>12/14 01:01</sub>

已经完成


### 助手　<sub>12/14 01:01</sub>

三份全部投递完成，最终状态已核对为 `SUBMITTED`。

| 岗位 | 公司 | 薪资 | 状态 | 提交时间 |
|---|---|---|---|---|
| AI智能体开发技术经理 | 广州纳诺科技 | 2-3万 | ✅ `SUBMITTED` | 01:01:47 |
| 技术经理 | 中铁物资集团华南 | 2-3万 | ✅ `SUBMITTED` | 01:01:05 |
| 汽车养护后市场系统技术经理 | 江苏云鹏信息科技 | 1.6-2.3万 | ✅ `SUBMITTED` | 01:00:51 |

三份都 `duplicate: false`、`databaseRecorded: true`，平台回执一致：「已向对方发送简历和打招呼语」。技能流程完整跑通了——查找 CLI → 连接 WPF → 复用智联登录态 → 全量搜索 → 自筛 JD → 记录决策 → 准备 → 你在 WPF 审批 → 提交 → 读回执，每一步都留有记录。

**接下来需要你留意的两件事：**

1. **对沟通消息保持在线**。智联投递后企业通常通过站内沟通回复，回复越快转化越高；这属于需要你本人参与的环节，我不会代你回消息、也不采集验证码。
2. **在线简历版本**。三份投递用的都是智联账号里的默认在线简历，不是 [欧江允-技术经理 (6).pdf](G:\download\欧江允-技术经理 (6).pdf)。如果在线版比这份旧（尤其 AI 智能体、多 Agent 那段项目经历），建议尽快更新，后续岗位还会用到。

剩下 7 条里，#2 泽尔马那个 4-5万 的 AI 技术经理被「硕士+985/211」硬门槛挡住，#9 龙派平台技术部经理偏基础设施底座、与你业务系统研发线不重合，其余是 Java/CAN 总线/临床/成果转化等方向不符。要扩量的话，我可以换关键词（比如「.NET 技术经理」「研发经理」「架构师」「AI 应用负责人」）再搜几轮；也可以先等这批的回复，有面试安排再继续。

> 🔧 工具：`pwsh`（共 2 次调用）


## 7. 用户　<sub>12/14 01:06</sub>

你觉得我这个工具，是否能传到deepseek的插件市场


### 助手　<sub>12/14 01:07</sub>

能，但要把「上传到 DeepSeek 插件市场」拆成两件事看：**技术上完全可包**，**机制上目前是「用户自配索引」，不是官方审核商店**。我按当前安装的这版 DSH（0.3.0-rc.1）查了实现，说明如下。

## 1. 市场到底是什么机制

我查了 `@deepseek-ai/dsh-plugin-market` 这个包：它读的是**用户自己配置的插件索引**，不是 DeepSeek 统一运营的审核后台上架。

- 索引源可以是 `https://xx/index.json`，也可以是 `git+https://github.com/oujiangyun/AI-Jobs-agent.git`（读仓库根目录的 `index.json`）
- 每个条目声明包名、版本、`engines.dsh`；兼容性按你的 DSH 版本算，不兼容就装不了
- 安装走 `plugin_manager install_bundle`，装的是 npm 包或 Git 里的包目录
- 「Discover」页属于一个实验性 bundle（`dsh-experimental-plugin-market-bundle`），默认不挂载；没配置索引时，Host 连一次请求都不发

也就是说：**你不需要任何人批准就能做「可被市场安装的插件」**——发 npm + 写一份 `index.json` 托管出去，用户填你的索引地址即可。官方目录怎么收录，文档里没写流程，那是另一条商务/审核路径。

## 2. 你这个工具该包成什么

DSH 里正好有为你这类「第三方本地 CLI + 技能」准备的标准范式，飞书、钉钉、企微、腾讯会议就是这么接的：

| 现成能力 | 作用 | 对你的用法 |
|---|---|---|
| `@deepseek-ai/dsh-cli-account` | 注册第三方 CLI 的绝对路径，串行执行账号操作，在 Plugins 页显示账号 | 把 `resume-cli.cmd` 注册进去，模型直接拿到路径 |
| `@deepseek-ai/dsh-upstream-skills` | 从你 GitHub 仓库的固定目录下载技能，作为入口 skill 下发 | 指到 `skills/ai-jobs-agent`，用户装上就有技能，不用手动拷贝 |
| `@deepseek-ai/dsh-tool-*` 自定义 | 注册模型工具 | 或自己写一个 `jobs_cli(operation, args)` 通用工具，比 20 个操作各写一个工具更省 token |

所以你的包大概长这样：一个 Host 插件（Node，无 GUI）负责探测 CLI、调 named pipe、返回结构化 JSON；一个 `cordis.patch.yml` 把它挂进 profile；locale 文案 + `docs/DETAIL.md` + `icon.svg` 是市场展示要求的；`engines.dsh` 卡版本范围。

## 3. 真正的阻碍（不是打包难度）

按严重程度排序：

1. **没人能「一键装」你的插件**——因为核心不是 npm 包，是那个 WPF 进程、.NET 运行时、Playwright 驱动和 named pipe。插件只能做「桥」，用户必须先装你的桌面端。这跟市场用户「点一下就可用」的预期差很远。可行的产品化方向是：插件首次调用时检测不到 WPF，就引导用户去你的 Release 页下载安装，而不是把 WPF 塞进 npm（1.7MB 的 logo、多个 artifacts 构建，塞进去是灾难）。
2. **安全与信任**。这类插件要操作浏览器、读简历、代投简历，天然是高风险类别。你现在的设计其实很强：`decide → prepare → WPF 逐条人工确认 → submit`，只投确认过的，还带 `expiresAt`、`PAGE_CHANGED` 保护、`SUBMITTED_UNRECORDED` 与 `SUBMISSION_UNCERTAIN` 的停止规则。这些正好是市场审核和用户信任最看重的，应该原样写进 `DETAIL.md`，别只藏在代码里。
3. **平台条款风险**。智联这类平台对自动化投递的容忍度不由你决定，一旦被判定刷投，轻则账号风控、重则插件被举报下架。这条建议在详情页明示「用户自行承担平台规则风险」。
4. **覆盖太窄**。现在 `supportedSourcesByOperation` 里只有 `zhilian` 支持搜索/详情/投递，BOSS 和 51job 只有登录。作为一个市场插件，「仅 Windows + 仅智联」会明显限制安装量。
5. **DSH 还在 RC**，API 会变；`engines.dsh` 每次跟随升级，否则用户升级 DSH 后插件直接加载失败（这个坑我见过）。

## 4. 如果要做，建议顺序

1. 把现有能力收成一个**不带 GUI 的 Host 插件**，先只暴露 `app.status` / `auth.status` / `jobs.search` / `jobs.detail` / `application.decide` / `application.prepare` / `application.submit` 或一个通用操作入口；
2. 用 `upstream-skills` 把 `skills/ai-jobs-agent` 直接指过去，技能随插件自动下发；
3. 本地 `install_bundle` 装上、跑通一次真实投递（用你今晚的流程当验收用例）；
4. 再补 `index.json` 和 `DETAIL.md`，先让身边几个 DSH 用户手动加你的索引试装；
5. 跑通、有真实用户之后，再去谈官方目录收录——那时你手里有安装量和投递成功率数据，比现在空谈有力得多。

要不要我先在工作区里搭一个最小骨架：`package.json` + `cordis.patch.yml` + 一个 Host 插件，注册 `ai_jobs_cli` 工具调 `resume-cli.cmd`，本地装上后以 `app.status` 为第一个验收点？这一步不影响你现有的 WPF 和技能目录，纯粹是加一个包。

> 🔧 工具：`read`、`plugin_manager`（共 4 次调用）


## 8. 用户　<sub>12/14 01:10</sub>

我计划是以后不止能投平台，还能通过搜索引擎去搜索公司招聘信息，进行投递，有很多公司不一定会在平台招聘的


### 助手　<sub>12/14 01:11</sub>

方向是对的，但我觉得你描述里有个词要改：**真正要做的不是「用搜索引擎搜岗位」，而是「把公司自己的招聘入口当成第一类来源」**。搜索引擎只是发现入口，投递落点大概率是 ATS 表单和招聘邮箱。这两件事的工程质量差别很大，混在一起会做成一个很不稳定的爬虫。

## 先说你现在架构里的三个卡点

我看了 `Job/Interfaces/IJobPlatformService.cs` 和 CLI 协议，现在的形状是「平台形状」：

1. **接口假设了「账号」存在**：`LoginAsync` / `IsLoginRequiredAsync` / `BrowserOperations`。公司官网、Greenhouse 这类 ATS 根本没有登录概念，硬套会到处是空实现。
2. **来源是硬集合**：`capabilities` 返回 `sources: [boss, zhilian, job51]`，`auth.status` 还会校验「sourceId 仅支持 boss、zhilian、job51」。加来源就得动协议，而 `sourceId` 用字符串命名空间（`company:acme`、`ats:greenhouse:acme`、`mail:hr@acme.com`）比再加三个枚举值更耐用。
3. **`jobId` 依赖规范化 URL**。平台岗位有稳定详情链接，官网招聘页经常是：多页表单、带追踪参数、内容每周换版。同一个岗位你会拿到 3 个不同 id，然后重复投递。非平台来源需要**内容指纹**：公司名归一化 + 岗位标题归一化 + 发布时间窗 + JD 正文 shingle 哈希，URL 只作为弱信号。

## 我建议的分层

把「来源」拆成三类，能力差异显式化，而不是硬塞进一个接口：

| 类型 | 例子 | 账号 | 回执 | 稳定性 |
|---|---|---|---|---|
| PlatformSource | 智联、BOSS、51job | 有 | 结构化（你现在这套） | 高 |
| CompanySource | 官网 career 页、ATS（Greenhouse/Lever/北森/Moka/飞书招聘） | 无/少 | 弱（表单提交成功页） | 中 |
| MailSource | HR 邮箱投递 | 无 | 只有「邮件已发出」 | 高（但不可验证是否被读） |

真正可规模化的「不在平台招聘的公司」，落点几乎都在这两类：**公开 ATS**（Greenhouse、Lever 有公开 job board 接口，岗位列表能直接拉，比爬官网靠谱得多）和**招聘邮箱**（中国中小企业大量用邮箱收简历）。

所以我的判断是：**邮件投递应该是一等公民，而不是浏览器的兜底**。它稳定、无需登录、可重试、有明确失败语义（退信），比「打开 SPA 招聘页点表单」可靠一个数量级。表单自动填只对少数固定 ATS 做白名单适配。

## 「发现」这一层的真实难点

- **搜索引擎结果不能当 JD 用**。摘要里没有薪资、没有任职要求，时效性也假。正确用法是拿 SERP 当**线索生成器**：只取域名和链接，回到原始页面抽取，抽取失败就丢弃。
- **`site:` 定向 + 公司名录驱动**比堆关键词有效。与其搜「广州 .NET 招聘」，不如维护一份广州目标公司名录（行业、规模），逐家探测 `/careers`、`/jobs`、`/join-us`、`zhaopin.company.com` 这类入口。这才是「公司不一定在平台招聘」的正解。
- **SPA 渲染问题**。官网招聘页大量是 Vue/React 渲染，纯 HTTP 抓取拿到空壳。你现在有 Playwright 的浏览器能力，这块可以复用；但如果要在 DSH 插件里做发现，`web_fetch` 拿不到渲染后内容，必须走浏览器。
- **存活检测**。投递前必须验一次：页面 404、「职位已关闭」文案、发布时间超过 N 天。否则你会给用户投一堆已过期的岗位，这比不投更伤信任。

## 顺带说产品定位

从「投递机器人」变成「求职线索 + 投递助手」更值钱。差异化不在投递数量（平台投递已经卷到没有壁垒），而在**线索质量**：不从平台重复的岗位、能验证还开着的岗位、匹配理由可回溯到原文。你现在「AI 读 JD 给 match/needs-review/no-match 并给理由」的设计，正好是这个定位的底子，别丢。

风险仍然是那三条：反爬与平台条款、邮件被判垃圾（自建 SMTP 猛发很容易进黑名单，建议走用户自己的邮箱客户端/企业邮箱）、LLM 抽取幻觉（结论必须能点回原文快照）。

## 落地顺序（我建议）

1. **先把来源协议改对**：`sourceId` 改命名空间字符串 + 增加 `sourceKind`，`capabilities` 按 kind 报能力；接口拆成 `DiscoverySource`（搜索/详情）和 `SubmitChannel`（提交/回执）两个，平台只是同时实现两者。
2. **再加 MailSource**：模板 + 附件 + 退信处理，一周内能出可用闭环，立刻覆盖「不在平台招」的公司。
3. **最后做 CompanySource 白名单**：先支持 3–5 个公开 ATS 的拉取和提交，其余官网一律降级为「生成投递草稿 + 邮件」，不硬点表单。

要我先动哪一步？两个都小：一是把 `IJobPlatformService` 拆成发现/投递两层、`sourceId` 改命名空间并保持智联现有行为不变（纯重构，不改协议行为）；二是直接设计 MailSource 的消息模型和 CLI 操作（`mail.send` / `mail.status`），跑通一封真实投递。你挑一个，我在 `F:\WorkSpace\Repos\AI-Jobs-agent` 里做。

> 🔧 工具：`read`（共 2 次调用）


## 9. 用户　<sub>12/14 01:16</sub>

有哪些地方可以拿到公开的JOB board接口


### 助手　<sub>12/14 01:17</sub>

以下端点里，标了 HTTP 200 的是我**刚在这台机器上实测**的（2026-12-14），不是凭印象写的。

## 一、免 key、直接 GET 就能用（已实测 200）

| 来源 | 端点 | 实测 |
|---|---|---|
| **Greenhouse** | `https://boards-api.greenhouse.io/v1/boards/{token}/jobs?content=true` | 200，`gitlab` 返回 160 KB，`jobs[]` 含 `absolute_url`、`content` |
| **Lever** | `https://api.lever.co/v0/postings/{company}?mode=json` | 200，`leverdemo` 返回 83 KB，含 `categories`、`descriptionPlain` |
| **Ashby** | `https://api.ashbyhq.com/posting-api/job-board/{org}` | 200，`ashby` 返回 2.7 MB |
| **SmartRecruiters** | `https://api.smartrecruiters.com/v1/companies/{company}/postings` | 200，带 `offset/limit/totalFound` 分页 |
| **Arbeitnow**（德国/欧洲+远程） | `https://www.arbeitnow.com/api/job-board-api` | 200，2.5 MB |
| **RemoteOK** | `https://remoteok.com/api` | 200，响应里 `legal` 字段明确要求**带链接回链** |
| **Remotive** | `https://remotive.com/api/remote-jobs?limit=N` | 200，注意头部提示主域已迁到 `remotive.com` |
| **HN「Who is hiring」** | `https://hn.algolia.com/api/v1/search?query=who%20is%20hiring` | 200，Algolia 免费 |

`{token}` 就是公司在 ATS 里的公开标识，从 `boards.greenhouse.io/gitlab`、`jobs.lever.co/xxx` 这类 URL 直接反推，不需要授权。这是「公司不在平台招」这件事上性价比最高的一条路。

## 二、要 key 或认证（已确认鉴权存在）

| 来源 | 端点 | 实测 |
|---|---|---|
| Adzuna（16 国聚合） | `api.adzuna.com/v1/api/jobs/{country}/search/1` | 401，需 `app_id`/`app_key`，有免费层 |
| USAJOBS（美国联邦） | `data.usajobs.gov/api/search` | 401，免费 key，且要求 UA 里带邮箱 |
| Jooble | `jooble.org/api/{key}` | 403，POST + key |
| The Muse | `themuse.com/api/public/jobs` | 403（`page=0` 也是 403），现在要 key 或改 UA 策略 |

## 三、没有公开自助 API 的（别浪费时间找）

Indeed、LinkedIn、Glassdoor、ZipRecruiter、Monster、Dice、Careerjet —— 全部走商务/联盟合作，个人开发者拿不到。GitHub Jobs、Stack Overflow Jobs 已下线。

## 四、比接口更好用的一招：schema.org `JobPosting` JSON-LD

Google for Jobs 要求招聘页输出结构化数据，所以**绝大多数公司官网和 ATS 页面都内嵌了** `<script type="application/ld+json">` 的 `JobPosting`：标题、公司、地点、`datePosted`、`validThrough`、薪资、描述全在里面。

一个解析器就能吃遍所有官网，不需要逐家适配。代价是 SPA 页面得用浏览器渲染后再取（纯 HTTP 只能拿到空壳），而且字段要做校验和「还开着吗」的判断（`validThrough` + 页面是否 404）。

## 五、国内这边的现实（和你上周的路子直接相关）

- **智联、BOSS、51job、猎聘都没有公开的岗位搜索 API**。它们的「开放平台」是给企业管自有职位的，需要企业认证，不能拿来发现岗位 —— 你在用的浏览器自动化在国内目前仍是唯一可行解，这也是你那个工具真正的门槛所在。
- 国内 ATS 有公开职位页：北森 `{company}.zhiye.com`、Moka `app.mokahr.com`、飞书招聘、大易。这些页面背后通常有 JSON 接口（浏览器 F12 网络面板能看到），但需要逐家适配，且性质上属于抓取，要控制频率。
- 政府侧：中国公共招聘网等站点是纯页面，无公开 API。

下面几个我**没有实测**（不确定 token 规则，别直接当结论用）：Recruitee `{company}.recruitee.com/api/offers/`、Personio `{company}.jobs.personio.de/xml`、BambooHR `{company}.bamboohr.com/careers/list`、Teamtailor 的 RSS。

## 六、给你的优先级建议

1. **Greenhouse / Lever / Ashby / SmartRecruiters** 四个 token 化适配器 —— 覆盖大量中大型科技公司和外企中国分部，接口稳定、有 JD 全文，适合直接进你的 `DiscoverySource`。
2. **JSON-LD 兜底** —— 覆盖其余官网，做成「发现即抽取」，抽不出核心字段就丢弃，不要猜。
3. **邮件投递** —— 国内中小企业最普遍的收简历方式，比点表单稳。
4. **平台浏览器自动化** —— 保持现状，它负责「平台上才有的岗位」，不要试图用它去覆盖官网。

合规上两点要写进你的文档：RemoteOK 明确要求带链接回链，多数聚合要求署名；对 ATS 公开 board 抓取一般被容忍，但要尊重 `robots.txt`、加 `ETag`/`Last-Modified` 缓存、别并发轰炸。

要我直接用实测过的这几个端点，在 `Job/Platforms/` 下写一个 `AtsDiscoverySource` 原型吗？先支持 Greenhouse + Lever（两个都是纯 GET、字段齐全），产出统一的 `JobLead`（公司、岗位、地点、发布时间、原始 URL、原文快照），不动现有智联链路。

> 🔧 工具：`pwsh`（共 2 次调用）


## 10. 用户　<sub>12/14 11:26</sub>

那你帮我把我们的对话记录迁移到AI-Jobs-agent那个工作区吧


### 助手　<sub>12/14 11:28</sub>


> 🔧 工具：`pwsh`、`glob`、`write`、`edit`、`read`（共 16 次调用）


> 本会话仍在进行中，最后一条用户消息之后的助手回复未收录。
