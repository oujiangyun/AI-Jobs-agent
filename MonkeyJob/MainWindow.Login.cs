using JobsManage.Utils;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Windows;

namespace MonkeyJob
{
    public partial class MainWindow
    {
        // 登录相关方法
        private async void CheckLoginStatusOnStartup()
        {
            try
            {
                var bossCookiePath = "Data/boss_cookie.json";
                var zhilianCookiePath = "Data/zhilian_cookie.json";
                var job51CookiePath = "Data/job51_cookie.json";

                bool hasBossCookie = PlaywrightUtil.IsCookieValid(bossCookiePath);
                bool hasZhilianCookie = PlaywrightUtil.IsCookieValid(zhilianCookiePath);
                bool hasJob51Cookie = PlaywrightUtil.IsCookieValid(job51CookiePath);

                if (hasBossCookie || hasZhilianCookie || hasJob51Cookie)
                {
                    // Cookie 文件存在时允许启动（平台有效性由运行时再验证）。
                    // 同步 IsLoggedIn，避免取消收尾 finally 将按钮重新禁用。
                    UpdateLoginStatus(true, "Cookie待验证");
                    if (hasBossCookie)
                    {
                        AppendLog("检测到Boss直聘未过期Cookie；是否仍可登录需由平台验证");
                    }
                    if (hasZhilianCookie)
                    {
                        AppendLog("检测到智联招聘未过期Cookie；是否仍可登录需由平台验证");
                    }
                    if (hasJob51Cookie)
                    {
                        AppendLog("检测到前程无忧未过期Cookie；是否仍可登录需由平台验证");
                    }
                    _viewModel.IsStartEnabled = true;
                }
                else
                {
                    UpdateLoginStatus(false, "未登录");
                    AppendLog("未检测到有效Cookie，请先登录");
                    _viewModel.IsStartEnabled = false;
                }
            }
            catch (Exception ex)
            {
                AppendLog($"检查登录状态失败: {ex.Message}");
                UpdateLoginStatus(false, "检查失败");
            }
        }

        private async void btnLogin_Click(object sender, RoutedEventArgs e)
        {
            rbBoss.IsChecked = true;
            try
            {
                AppendLog("正在初始化浏览器...");
                UpdateStatus("状态：初始化浏览器");

                // 初始化Playwright
                await PlaywrightUtil.InitAsync();

                AppendLog("正在打开Boss直聘网站...");
                UpdateStatus("状态：打开网站");

                var bossUrl = "https://www.zhipin.com/";
                var cookiePath = "Data/boss_cookie.json";

                // 打开浏览器等待用户登录
                AppendLog("本次手动登录不加载磁盘中的BOSS Cookie");
                var loginPage = await PlaywrightUtil.OpenBrowserForLogin(bossUrl, cookiePath, diagnosticLog: message =>
                    Dispatcher.Invoke(() => AppendLog(message)), loadSavedCookies: false);

                AppendLog("BOSS直聘首页已打开，请点击页面上的“登录/注册”完成登录");
                AppendLog("登录完成后，系统会自动保存Cookie");
                UpdateStatus("状态：等待登录");

                // 在新的线程中等待用户登录
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var loginConfirmed = await PlaywrightUtil.WaitForLogin(
                            loginPage, cookiePath, "zhipin.com",
                            "a[href*='/web/boss/chat'], a[href*='/web/boss/recommend'], .nav-figure");

                        Dispatcher.Invoke(() =>
                        {
                            UpdateLoginStatus(loginConfirmed, loginConfirmed ? "已登录" : "未确认登录");
                            _viewModel.IsStartEnabled = loginConfirmed;
                            if (loginConfirmed)
                            {
                                AppendLog("确认BOSS已登录，Cookie已保存");
                                UpdateStatus("状态：登录成功");
                            }
                            else
                            {
                                AppendLog("未检测到BOSS登录成功标志，未保存Cookie；请检查浏览器页面");
                                UpdateStatus("状态：未确认登录");
                            }
                        });
                    }
                    catch (Exception ex)
                    {
                        Dispatcher.Invoke(() =>
                        {
                            AppendLog($"等待登录失败: {ex.Message}");
                            UpdateStatus("状态：登录失败");
                        });
                    }
                });

            }
            catch (Exception ex)
            {
                AppendLog($"登录过程出错: {ex.Message}");
                UpdateStatus("状态：出错");
            }
        }

        private async void btnLoginZhilian_Click(object sender, RoutedEventArgs e)
        {
            rbZhilian.IsChecked = true;
            try
            {
                AppendLog("正在初始化浏览器...");
                UpdateStatus("状态：初始化浏览器");

                // 初始化Playwright
                await PlaywrightUtil.InitAsync();

                AppendLog("正在打开智联招聘网站...");
                UpdateStatus("状态：打开网站");

                var loginIndicator = SearchSelectors.LoadLoginIndicator("zhilian");
                var zhilianUrl = "https://passport.zhaopin.com/login";
                var cookiePath = "Data/zhilian_cookie.json";

                // 本地存在未过期 Cookie 时先加载并访问智联首页验证，
                // 验证通过就保留当前会话，不再跳到登录页。
                if (PlaywrightUtil.IsCookieValid(cookiePath))
                {
                    AppendLog("检测到未过期的智联招聘Cookie，正在验证登录状态...");
                    try
                    {
                        var existingPage = PlaywrightUtil.GetPageObject();
                        await PlaywrightUtil.LoadCookies(cookiePath);
                        await existingPage.GotoAsync("https://www.zhaopin.com/", new Microsoft.Playwright.PageGotoOptions
                        {
                            WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded,
                            Timeout = 30000
                        });

                        if (await PlaywrightUtil.CheckLoginStatus(existingPage, "zhaopin.com", loginIndicator))
                        {
                            await PlaywrightUtil.SaveCookies(cookiePath, existingPage, "zhaopin.com");
                            UpdateLoginStatus(true, "已登录");
                            _viewModel.IsStartEnabled = true;
                            AppendLog("智联招聘Cookie验证通过，已保持登录，不打开登录页面");
                            UpdateStatus("状态：登录成功");
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "智联招聘本地Cookie验证失败，将转为手动登录");
                    }

                    AppendLog("本地Cookie未通过智联招聘登录验证，转到登录页面重新登录");
                }

                // 打开浏览器等待用户登录
                var loginPage = await PlaywrightUtil.OpenBrowserForLogin(zhilianUrl, cookiePath, diagnosticLog: message =>
                    Dispatcher.Invoke(() => AppendLog(message)), loadSavedCookies: false);

                AppendLog($"智联登录页面已导航到：{new Uri(PlaywrightUtil.GetPageObject().Url).GetLeftPart(UriPartial.Path)}");

                AppendLog("浏览器已打开，请在浏览器中手动登录智联招聘");
                AppendLog("登录完成后，系统会自动保存Cookie");
                UpdateStatus("状态：等待登录");

                // 在新的线程中等待用户登录
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var loginConfirmed = await PlaywrightUtil.WaitForLogin(
                            loginPage, cookiePath, "zhaopin.com", loginIndicator);

                        Dispatcher.Invoke(() =>
                        {
                            UpdateLoginStatus(loginConfirmed, loginConfirmed ? "已登录" : "未确认登录");
                            _viewModel.IsStartEnabled = loginConfirmed;
                            if (loginConfirmed)
                            {
                                AppendLog("确认智联招聘已登录，平台Cookie已保存");
                                UpdateStatus("状态：登录成功");
                            }
                            else
                            {
                                AppendLog("未检测到智联招聘登录后标志，未保存Cookie；请确认登录页面仍打开");
                                UpdateStatus("状态：未确认登录");
                            }
                        });
                    }
                    catch (Exception ex)
                    {
                        Dispatcher.Invoke(() =>
                        {
                            AppendLog($"等待登录失败: {ex.Message}");
                            UpdateStatus("状态：登录失败");
                        });
                    }
                });

            }
            catch (Exception ex)
            {
                AppendLog($"登录过程出错: {ex.Message}");
                UpdateStatus("状态：出错");
            }
        }

        private async void btnLoginJob51_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                AppendLog("正在初始化浏览器...");
                UpdateStatus("状态：初始化浏览器");

                // 初始化Playwright
                await PlaywrightUtil.InitAsync();

                AppendLog("正在打开前程无忧网站...");
                UpdateStatus("状态：打开网站");

                var job51Url = "https://login.51job.com/login.php?lang=c&url=https%3A%2F%2Fwww.51job.com%2F";
                var cookiePath = "Data/job51_cookie.json";

                // 本地存在未过期 Cookie 时先加载并访问前程无忧工作台验证，
                // 验证成功就保留当前会话，不再跳到登录页。
                if (PlaywrightUtil.IsCookieValid(cookiePath))
                {
                    AppendLog("检测到未过期的前程无忧Cookie，正在验证登录状态...");
                    try
                    {
                        var existingPage = PlaywrightUtil.GetPageObject();
                        await PlaywrightUtil.LoadCookies(cookiePath);
                        await existingPage.GotoAsync("https://we.51job.com/pc/search", new Microsoft.Playwright.PageGotoOptions
                        {
                            WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded,
                            Timeout = 30000
                        });

                        if (await PlaywrightUtil.CheckLoginStatus(existingPage, "51job.com", "a:has-text('在线简历')"))
                        {
                            await PlaywrightUtil.SaveCookies(cookiePath, existingPage, "51job.com");
                            UpdateLoginStatus(true, "已登录");
                            _viewModel.IsStartEnabled = true;
                            AppendLog("前程无忧Cookie验证通过，已保持登录，不打开登录页面");
                            UpdateStatus("状态：登录成功");
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "前程无忧本地Cookie验证失败，将转为手动登录");
                    }

                    AppendLog("本地Cookie未通过前程无忧登录验证，转到登录页面重新登录");
                }

                // 打开浏览器等待用户登录
                var loginPage = await PlaywrightUtil.OpenBrowserForLogin(job51Url, cookiePath, diagnosticLog: message =>
                    Dispatcher.Invoke(() => AppendLog(message)), loadSavedCookies: false);

                AppendLog("浏览器已打开，请在浏览器中手动登录前程无忧");
                AppendLog("登录完成后，系统会自动保存Cookie");
                UpdateStatus("状态：等待登录");

                // 在新的线程中等待用户登录
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var loginConfirmed = await PlaywrightUtil.WaitForLogin(
                            loginPage, cookiePath, "51job.com", "a:has-text('在线简历')");

                        Dispatcher.Invoke(() =>
                        {
                            UpdateLoginStatus(loginConfirmed, loginConfirmed ? "已登录" : "未确认登录");
                            _viewModel.IsStartEnabled = loginConfirmed;
                            if (loginConfirmed)
                            {
                                AppendLog("确认前程无忧已登录，平台Cookie已保存");
                                UpdateStatus("状态：登录成功");
                            }
                            else
                            {
                                AppendLog("未检测到前程无忧登录后标志，未保存Cookie；请确认登录页面仍打开");
                                UpdateStatus("状态：未确认登录");
                            }
                        });
                    }
                    catch (Exception ex)
                    {
                        Dispatcher.Invoke(() =>
                        {
                            AppendLog($"等待登录失败: {ex.Message}");
                            UpdateStatus("状态：登录失败");
                        });
                    }
                });

            }
            catch (Exception ex)
            {
                AppendLog($"登录过程出错: {ex.Message}");
                UpdateStatus("状态：出错");
            }
        }






        private void UpdateLoginStatus(bool isLoggedIn, string statusText)
        {
            Dispatcher.Invoke(() =>
            {
                _viewModel.SetLoginStatus(isLoggedIn, statusText);
            });
        }
    }
}
