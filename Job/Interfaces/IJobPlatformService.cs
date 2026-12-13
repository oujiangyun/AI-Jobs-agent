using JobsManage.Models;

namespace JobsManage.Interfaces;

/// <summary>
/// 统一的招聘平台服务接口
/// </summary>
public interface IJobPlatformService
{
    /// <summary>
    /// 平台名称
    /// </summary>
    string PlatformName { get; }

    /// <summary>当前平台接入的宿主浏览器能力。</summary>
    IJobPlatformBrowserOperations BrowserOperations { get; }

    /// <summary>
    /// 运行自动化任务
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>任务执行结果</returns>
    Task<JobSearchResult> RunAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 登录平台
    /// </summary>
    /// <returns>登录是否成功</returns>
    Task<bool> LoginAsync();

    /// <summary>
    /// 检查是否需要登录
    /// </summary>
    /// <returns>是否需要登录</returns>
    Task<bool> IsLoginRequiredAsync();

  

    /// <summary>
    /// 投递简历
    /// </summary>
    /// <param name="job">职位信息</param>
    /// <param name="message">打招呼语</param>
    /// <returns>投递结果</returns>
   // Task<ApplyResult> ApplyJobAsync(Job job, string message);

    /// <summary>
    /// 停止运行
    /// </summary>
    void Stop();
}
