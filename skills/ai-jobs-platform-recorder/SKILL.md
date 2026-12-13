---
name: ai-jobs-platform-recorder
description: Use a human-recorded Chrome DevTools Recorder JSON, Playwright Codegen output, or live DOM observations to add or maintain a recruitment platform in AI-Jobs-agent. Extract and verify selectors and operation sequences, update platform JSON, and identify WPF adapter work.
---

# 招聘平台录制与维护

用户示范网页怎么操作。使用这份 Skill 整理平台选择器和操作顺序，供 WPF 浏览器操作层使用。

1. 确认平台、目标操作和项目目录。先查看 `Job/BrowserSelectors/`、`Job/Utils/SearchSelectors.cs` 与对应平台的 WPF 代码，查清哪些配置键已有调用方。
2. 优先使用用户提供的 Chrome Recorder 导出 JSON。尚未录制时，使用当前能复现功能的 Chrome 标签页，在开发者工具的「录制器」中录一条动作链。每段只录一个操作，例如选区、搜索、读取详情或检查回执。登录由用户先完成；录制区间避开密码、验证码、简历和真实投递点击。
3. 对 Recorder JSON 运行 `python scripts/read-recorder.py <recording.json>`，查看步骤与候选定位器。它只读取录制文件，不回放操作。Playwright Codegen 输出也可作为输入，逐条提取定位器，代码只作证据。详细的采集和验证方法见 [录制与落地参考](references/workflow.md)。
4. 把候选定位器按入口、弹窗、选项、已选标志、岗位列表、详情和回执分配到实际用到的操作。使用实时 DOM 或脱敏页面样例核对作用域和唯一性。未看到的控件保持待验证，禁止把录制中的位置索引或按钮消失当作成功证据。
5. 已有操作可更新对应平台 JSON 和版本。新字段或新平台必须检查 WPF 是否有读取和路由支持；必要时说明适配器需要补的动作、状态核验、回执和失败处理。只有用户要求接入平台时才修改运行时代码。
6. 完成前校验 JSON 并验证适配器确实读取了改动。至少验证正常路径及一个关键失败分支，标明使用真实网页还是模拟页面。需要真实投递时，沿用 WPF 的审核或明确授权流程，并以实际平台回执为证据。

报告给用户的结果包括已核验的定位器、变更文件、尚待验证的步骤和验收结果。该 Skill 不会自动发布仓库。
