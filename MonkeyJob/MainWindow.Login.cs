using JobsManage.Utils;

namespace MonkeyJob
{
    public partial class MainWindow
    {
        // 登录相关方法
        private void CheckLoginStatusOnStartup()
        {
            try
            {
                var zhilianCookiePath = "Data/zhilian_cookie.json";
                var job51CookiePath = "Data/job51_cookie.json";

                bool hasZhilianCookie = PlaywrightUtil.IsCookieValid(zhilianCookiePath);
                bool hasJob51Cookie = PlaywrightUtil.IsCookieValid(job51CookiePath);

                if (hasZhilianCookie || hasJob51Cookie)
                {
                    // Cookie 文件存在时允许启动（平台有效性由运行时再验证）。
                    // 同步 IsLoggedIn，避免取消收尾 finally 将按钮重新禁用。
                    UpdateLoginStatus(true, "Cookie待验证");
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

        private void UpdateLoginStatus(bool isLoggedIn, string statusText)
        {
            Dispatcher.Invoke(() =>
            {
                _viewModel.SetLoginStatus(isLoggedIn, statusText);
            });
        }
    }
}
