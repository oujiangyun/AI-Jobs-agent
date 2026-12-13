using JobsManage.AI;
using JobsManage.Models;
using JobsManage.Platforms;
using JobsManage.Services;
using Microsoft.Extensions.Logging;
using System.Net.Http;

namespace MonkeyJob
{
    /// <summary>
    /// 简单的服务提供者实现
    /// </summary>
    public class SimpleServiceProvider : IServiceProvider
    {
        private readonly HttpClient _httpClient;
        private readonly ILoggerFactory _loggerFactory;
        private readonly CSharpAIService _aiService;
        private readonly AppConfig _appConfig;
        private readonly DataManager? _dataManager;
        private readonly RetryService _retryService;
        private readonly ExceptionHandler _exceptionHandler;
        private readonly Action<string>? _uiLogAction;

        public SimpleServiceProvider(
            HttpClient httpClient,
            ILoggerFactory loggerFactory,
            CSharpAIService aiService,
            AppConfig appConfig,
            DataManager? dataManager,
            Action<string>? uiLogAction = null)
        {
            _httpClient = httpClient;
            _loggerFactory = loggerFactory;
            _aiService = aiService;
            _appConfig = appConfig;
            _dataManager = dataManager;
            _uiLogAction = uiLogAction;

            // 创建异常处理器和重试服务
            _exceptionHandler = new ExceptionHandler(_loggerFactory.CreateLogger<ExceptionHandler>());
            _retryService = new RetryService(_loggerFactory.CreateLogger<RetryService>(), _exceptionHandler);
        }

        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(BossService))
            {
                var logger = _loggerFactory.CreateLogger<BossService>();
                return new BossService(_httpClient, logger, _aiService, _appConfig, _dataManager, _uiLogAction, _retryService);
            }

            if (serviceType == typeof(ZhilianService))
            {
                var logger = _loggerFactory.CreateLogger<ZhilianService>();
                return new ZhilianService(_httpClient, logger, _aiService, _appConfig, _dataManager, _uiLogAction, _retryService);
            }

            if (serviceType == typeof(Job51Service))
            {
                var logger = _loggerFactory.CreateLogger<Job51Service>();
                return new Job51Service(_httpClient, logger, _aiService, _appConfig, _uiLogAction, _dataManager, _retryService);
            }

            if (serviceType == typeof(RetryService))
            {
                return _retryService;
            }

            if (serviceType == typeof(ExceptionHandler))
            {
                return _exceptionHandler;
            }

            return null;
        }
    }
}
