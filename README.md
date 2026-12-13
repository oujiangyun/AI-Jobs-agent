# AI-Jobs-agent

本地 Windows 求职助手。WPF 管理浏览器和登录会话，可以直接接入兼容 OpenAI Chat Completions 的模型生成简历画像、筛选岗位，也可以让外部 AI 通过本机 CLI 使用同一套浏览器操作。

## 两种使用方式

- **WPF 独立使用**：在界面填写模型端点、模型 ID 和自己的 API Key。上传简历后生成、核对并保存画像，岗位匹配读取已保存的画像。可使用 DeepSeek 等兼容接口，具体模型需支持项目使用的工具调用与 JSON 输出。
- **外部 AI 使用**：将 [AI Jobs Agent Skill](skills/ai-jobs-agent/SKILL.md) 提供给能在本机运行 PowerShell 的 Agent。CLI 通过 Windows Named Pipe 连接 WPF。浏览器和登录操作支持智联、51JOB 和 BOSS，CLI 岗位搜索和投递当前已接入智联。

## 运行

需要 Windows x64 和 .NET 11 SDK。首次构建也会还原独立 CLI 所需的 .NET 8 目标组件，执行 CLI 需要 .NET 8 运行时。

```powershell
dotnet build .\MonkeyJob.sln
Push-Location .\MonkeyJob\bin\Debug\net11.0-windows
powershell -NoProfile -File .\playwright.ps1 install chromium
.\MonkeyJob.exe
Pop-Location
```

首次给豆包或 WorkBuddy 使用时，先启动 WPF，并把完整 Skill 文件夹交给 Agent。Skill 可从运行中的 WPF 定位同一源码目录的 CLI。若采用自定义安装目录，可为当前用户设置 `AI_JOBS_AGENT_CLI`，值为 `resume-cli.cmd` 的完整路径。

另开 PowerShell 检查 CLI 是否连到 WPF。

```powershell
.\resume-cli\resume-cli.cmd capabilities
.\resume-cli\resume-cli.cmd app status
```

默认配置使用 DeepSeek 的 API 地址和 `deepseek-flash` 示例模型。根据账户可用模型填写模型 ID 和 API Key。WPF 运行目录的配置、简历和招聘登录数据应留在本机。

## 工程实现

- 用保存的简历画像匹配岗位，区分匹配、不匹配、待核实和应停止批次的错误。
- 智联与 51JOB 的部分页面选择器由 JSON 管理。智联 CLI 入口优先尝试列表右侧面板，无法核验时可在审核前打开独立详情页。
- 投递支持逐条审核和有时限、次数的自主授权。WPF 读取并保存平台回执，CLI 查询确认结果。回执不明确时禁止自动重试。

可从 [CLI 操作指南](AI-CLI-操作指南.md) 查看协议与状态流转。项目采用仓库中的 [许可证](LICENSE)。
## 作品集说明

项目实现了两个使用入口。WPF 内置模型负责简历画像和匹配，外部 Agent 通过本地 JSON CLI 驱动同一套网页操作。申请从准备、授权、执行到回执都有状态记录。真实智联验证已覆盖保存会话恢复、自主授权提交和回执回传。列表右侧投递入口已做模拟验证，真实页面仍可能回退到独立 JD。

可复用的简历项目描述：构建 Windows 求职 Agent，将简历画像、岗位匹配和浏览器执行分开，通过结构化 CLI 接入桌面 AI，并实现可撤销投递授权、失败状态和平台回执查询。
