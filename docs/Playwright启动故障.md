# 登录按钮触发 Playwright 驱动退出

2026-10-13 排查记录。

症状：点击 WPF 的登录按钮，`Playwright.CreateAsync()` 抛出 `TargetClosedException: Process exited`，未执行到 `Chromium.LaunchAsync()`。

已确认原因：Windows 用户级 `NODE_OPTIONS=--use-env-proxy` 被 Visual Studio 继承，继而传入 Playwright 的 Node 驱动。当前 Microsoft.Playwright 1.55.0 自带 Node 22.18 不支持此选项，启动报 `--use-env-proxy is not allowed in NODE_OPTIONS` 后退出。

此前独立测试未继承相同选项，因而未复现。缺少 Chromium 是另一个已修复的问题，不是本次 CreateAsync 退出的原因。

修复：`Job/Utils/PlaywrightDriverEnvironment.cs` 只移除当前应用进程 NODE_OPTIONS 中的该选项，保留其他选项，不修改 Windows 用户或机器环境变量。WPF 启动、业务浏览器初始化、浏览器安装与 CLI 入口均使用此兼容处理。

验证：

- 设置相同 NODE_OPTIONS 可复现原始 TargetClosedException。
- WPF Dispatcher 上调用真实 PlaywrightUtil.InitAsync 后成功启动浏览器，打开 about:blank。
- 确认用户级 NODE_OPTIONS 保持不变。
- MonkeyJob.sln 编译通过。

使用修改后的程序：停止 Visual Studio 调试，重新生成 MonkeyJob，然后启动并点击登录按钮。无需重装 Visual Studio，无需删除系统环境变量。
