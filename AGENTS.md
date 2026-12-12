# AI 操作说明

需要通过 CLI 操作本项目的招聘浏览器时，先阅读 [`AI-CLI-操作指南.md`](AI-CLI-操作指南.md)。该指南是面向 Codex、豆包及其他桌面 AI 的实际调用手册；接口完整设计见 [`docs/CLI接口工程化设计.md`](docs/CLI接口工程化设计.md)。

遵守指南中的登录、隐私和最终投递确认规则。不要猜测未列入 `capabilities` 的操作；以运行中的 CLI `capabilities` 输出为准。WPF 控制模式中的岗位详情、申请准备和投递工作流以 [AI 操作指南](AI-CLI-操作指南.md) 与当前构建的 `capabilities` 为准。不要将独立 Playwright CLI 浏览器误当成 WPF 当前会话。
