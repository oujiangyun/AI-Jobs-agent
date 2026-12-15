# AI-Jobs-agent

**给 Codex、豆包加一个求职技能：帮你找岗位、分析值不值得投，并在授权后把投递回执带回来。**

> 我住番禺，做过 .NET、浏览器自动化和 AI 应用。帮我找通勤合适的岗位，说说我的经验哪里能用上、哪些要求还得问 HR，以及岗位描述里有什么值得留意的地方。先给我一份候选清单。

> **版本说明**：从 GitHub 当前的 `main` 构建时，CLI 搜索和投递以智联为主。下文的 51job 列表投递、Greenhouse / Lever 岗位发现和模型配置入库是本地已开发的功能预览，对应代码尚未发布。

## 为什么要接入 AI？

找工作时，费时间的往往是判断**这份工作值不值得投**。岗位标题看着合适，点进去才发现通勤太远，或者挂着「AI 应用」的名字，主要职责却是售前和驻场。也有些岗位乍看不匹配，只是列了一个你没用过的工具，而你做过类似的项目，能力其实可以迁移。

这个项目把搜索、读取岗位、投递和查询回执做成了 AI 可以调用的工具。Codex 或豆包可以结合你的经历、岗位要求和地点做初筛，解释匹配理由和待核实的地方。你决定投递后，WPF 可以在你的授权范围内执行，并返回平台回执。遇到信息不足的岗位，先列出疑点，供你决定要不要继续了解。

## 为什么开源？

**第一，因为我喜欢做这个。** 我自己在找工作，也喜欢研究怎么让 AI 调用工具、完成真实任务。开源是为了记录我怎么解决自己的问题，也希望有类似需求的人可以用起来，一起把它做得更好。

**第二，因为找工作已经够累了。** 行情不好的时候，HR 的投递箱里堆满了简历，求职者投出去却常常是已读不回。越是这样，越容易花一晚上盲目海投。

我想试试另一种做法：让 AI 先挑出几个值得认真看的岗位，把匹配理由和可能的坑讲清楚。我再花时间了解岗位、准备面试，**把省下来的时间留给学习和做项目**。

## 安装与启动

需要 Windows x64、.NET 11 SDK 和 .NET 8 运行时。.NET 11 用于构建和运行 WPF，.NET 8 运行时用于执行 CLI。

在 PowerShell 中从源码构建：

```powershell
git clone https://github.com/oujiangyun/AI-Jobs-agent.git
cd AI-Jobs-agent
dotnet build .\MonkeyJob.sln
powershell -NoProfile -File .\MonkeyJob\bin\Debug\net11.0-windows\playwright.ps1 install chromium

Push-Location .\MonkeyJob\bin\Debug\net11.0-windows
.\MonkeyJob.exe
Pop-Location
```

浏览器组件首次安装即可，Playwright 依赖升级后可以重新运行安装命令。打开 WPF 工作台后，选择招聘平台，在浏览器中完成登录。

如果你想**直接用 WPF 做 AI 匹配**，在设置里填写兼容 OpenAI Chat Completions 的模型地址、模型 ID 和 API Key，例如使用 DeepSeek，然后保存配置。导入简历、生成并核对画像后，即可用画像辅助匹配。项目使用工具调用和结构化输出，选择模型时请确认这些能力可用。

模型连接设置保存在本机 SQLite 数据库。数据库结构由程序首次启动时创建，运行时数据库不纳入 Git。简历、登录数据和含密钥的本地备份也应留在本机。

## 怎么给 Codex、豆包等 AI 用？

1. 保持 WPF 运行，并在工作台登录想使用的招聘平台。
2. 将整个 [`skills/ai-jobs-agent`](skills/ai-jobs-agent) 目录提供给支持 Skill 且能在**当前 Windows 用户会话**运行本机 PowerShell 的 AI。目录里包含 CLI 定位脚本、调用脚本和协议参考。
3. 让 AI 先检查连接，再给它岗位方向、通勤范围和可参考的简历信息。你可以先要求只搜索和分析，确定候选后再决定是否投递。

另开一个 PowerShell，回到项目根目录，可以先确认 CLI 是否连上 WPF：

```powershell
.\resume-cli\resume-cli.cmd capabilities
.\resume-cli\resume-cli.cmd app status
```

可以这样给 AI 第一条任务：

> 使用 AI Jobs Agent Skill，找广州番禺的 AI 应用开发岗位。结合我的简历列出 3 条值得进一步看的结果，分别说明匹配理由、待核实的要求和通勤信息。先不投递。

外部 AI 可以自行分析岗位。WPF 的模型配置用于 WPF 内置画像和匹配功能。逐条投递可在 WPF 审核，也可以在 WPF 开启限时、限次数的自主投递授权。智联和 51job 共用授权额度。51job 自主投递前，需要在 WPF 保存附件简历的完整名称。

投递后，CLI 可以查看平台回执及数据库写入状态。回执不明确时，流程停止，等待人工核实。

## 平台能力

| 平台 | 搜索与初筛 | 职位详情 | 投递 |
| --- | --- | --- | --- |
| 智联招聘 | 支持城市与区县筛选 | 支持读取 JD | 逐条审核或限时自主授权 |
| 51job | 按城市搜索，从列表结果按区县初筛 | 工作台可用系统浏览器打开可用链接，支持手动粘贴 JD | 已获得可用岗位 ID 的结果支持列表投递 |
| BOSS 直聘 | 提供浏览器和登录入口 | — | — |
| Greenhouse / Lever | CLI 可读取公开 ATS 岗位板，无需启动 WPF | 取决于公开岗位板提供的内容 | — |

51job 的完整 JD 有时需要在普通浏览器完成站点验证。使用列表摘要初筛时，AI 应说明依据，并把只有完整 JD 才能确认的要求列为待核实。

## 技术架构

| 组件 | 技术与职责 |
| --- | --- |
| [WPF 工作台](MonkeyJob) | C#、.NET 11、WPF。管理登录、简历画像、投递审核与授权 |
| [浏览器与业务层](Job) | Microsoft Playwright for .NET 驱动浏览器，平台适配器处理各站的搜索、定位、投递和回执。部分页面定位由 [JSON 选择器](Job/BrowserSelectors) 管理 |
| [模型调用](Job) | Microsoft Agent Framework 与 OpenAI .NET SDK，用于接入兼容模型，生成简历画像和结构化匹配结果 |
| [本机存储](Job/Data) | SQLite 保存设置和投递记录。CLI 申请状态由 WPF 的本地工作流维护 |
| [CLI](resume-cli) 与 [Skill](skills/ai-jobs-agent) | .NET 8 CLI 通过 Windows Named Pipe 调用 WPF。Skill 提供 PowerShell 调用脚本及操作说明 |

想了解请求格式、平台能力检查和申请状态流转，可以读 [CLI 操作指南](AI-CLI-操作指南.md) 和 [Skill 附带的 CLI 参考](skills/ai-jobs-agent/references/cli.md)。

## 参与贡献

欢迎提交 Issue 或 PR。报问题时，带上平台、操作步骤和脱敏后的错误码即可。新增平台可以从浏览器操作接口和平台选择器入手，优先验证目标岗位定位、投递确认及平台回执。

## 许可证

[MIT](LICENSE)
