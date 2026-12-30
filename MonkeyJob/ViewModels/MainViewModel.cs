using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using JobsManage.Models;

namespace MonkeyJob.ViewModels
{
    public class MainViewModel : INotifyPropertyChanged
    {
        private readonly System.Text.StringBuilder _logBuilder = new();

        string _baseUrl = "https://api.deepseek.com/v1";
        string _apiKey = "";
        string _model = "deepseek-chat";
        string _keywords = "";
        string _cities = "广州";
        string _salary = "15-30K";
        string _experience = "3-5年";
        string _filterKeywords = "";
        bool _enableAi = true;
        string _sayHi = "您好，我对贵公司的这个岗位很感兴趣，希望能有机会进一步沟通。";
        string _statusText = "状态：就绪";
        string _loginStatusText = "未登录";
        Brush _loginStatusBrush = new SolidColorBrush(Color.FromRgb(220, 53, 69));
        string _logText = "";
        string _bossStats = "已投递: 0 | 黑名单: 0";
        string _zhilianStats = "已投递: 0 | 黑名单: 0";
        string _job51Stats = "已投递: 0 | 黑名单: 0";
        bool _isLoggedIn;
        bool _isRunning;
        bool _isStartEnabled;
        bool _isStopEnabled;

        public event PropertyChangedEventHandler? PropertyChanged;

        public string BaseUrl
        {
            get => _baseUrl;
            set
            {
                if (_baseUrl == value) return;
                _baseUrl = value;
                OnPropertyChanged();
            }
        }

        public string ApiKey
        {
            get => _apiKey;
            set
            {
                if (_apiKey == value) return;
                _apiKey = value;
                OnPropertyChanged();
            }
        }

        public string Model
        {
            get => _model;
            set
            {
                if (_model == value) return;
                _model = value;
                OnPropertyChanged();
            }
        }

        public string Keywords
        {
            get => _keywords;
            set
            {
                if (_keywords == value) return;
                _keywords = value;
                OnPropertyChanged();
            }
        }

        public string Cities
        {
            get => _cities;
            set
            {
                if (_cities == value) return;
                _cities = value;
                OnPropertyChanged();
            }
        }

        public string Salary
        {
            get => _salary;
            set
            {
                if (_salary == value) return;
                _salary = value;
                OnPropertyChanged();
            }
        }

        public string Experience
        {
            get => _experience;
            set
            {
                if (_experience == value) return;
                _experience = value;
                OnPropertyChanged();
            }
        }

        public string FilterKeywords
        {
            get => _filterKeywords;
            set
            {
                if (_filterKeywords == value) return;
                _filterKeywords = value;
                OnPropertyChanged();
            }
        }

        public bool EnableAi
        {
            get => _enableAi;
            set
            {
                if (_enableAi == value) return;
                _enableAi = value;
                OnPropertyChanged();
            }
        }

        public string SayHi
        {
            get => _sayHi;
            set
            {
                if (_sayHi == value) return;
                _sayHi = value;
                OnPropertyChanged();
            }
        }

        public string StatusText
        {
            get => _statusText;
            set
            {
                if (_statusText == value) return;
                _statusText = value;
                OnPropertyChanged();
            }
        }

        public string LoginStatusText
        {
            get => _loginStatusText;
            set
            {
                if (_loginStatusText == value) return;
                _loginStatusText = value;
                OnPropertyChanged();
            }
        }

        public Brush LoginStatusBrush
        {
            get => _loginStatusBrush;
            set
            {
                if (_loginStatusBrush == value) return;
                _loginStatusBrush = value;
                OnPropertyChanged();
            }
        }

        public string LogText
        {
            get => _logText;
            set
            {
                if (_logText == value) return;
                _logText = value;
                OnPropertyChanged();
            }
        }

        public string BossStats
        {
            get => _bossStats;
            set
            {
                if (_bossStats == value) return;
                _bossStats = value;
                OnPropertyChanged();
            }
        }

        public string ZhilianStats
        {
            get => _zhilianStats;
            set
            {
                if (_zhilianStats == value) return;
                _zhilianStats = value;
                OnPropertyChanged();
            }
        }

        public string Job51Stats
        {
            get => _job51Stats;
            set
            {
                if (_job51Stats == value) return;
                _job51Stats = value;
                OnPropertyChanged();
            }
        }

        public bool IsLoggedIn
        {
            get => _isLoggedIn;
            set
            {
                if (_isLoggedIn == value) return;
                _isLoggedIn = value;
                OnPropertyChanged();
            }
        }

        public bool IsRunning
        {
            get => _isRunning;
            set
            {
                if (_isRunning == value) return;
                _isRunning = value;
                OnPropertyChanged();
            }
        }

        public bool IsStartEnabled
        {
            get => _isStartEnabled;
            set
            {
                if (_isStartEnabled == value) return;
                _isStartEnabled = value;
                OnPropertyChanged();
            }
        }

        public bool IsStopEnabled
        {
            get => _isStopEnabled;
            set
            {
                if (_isStopEnabled == value) return;
                _isStopEnabled = value;
                OnPropertyChanged();
            }
        }

        private string _job51PreferredAttachmentName = "";

        public string Job51PreferredAttachmentName
        {
            get => _job51PreferredAttachmentName;
            set
            {
                if (_job51PreferredAttachmentName == value) return;
                _job51PreferredAttachmentName = value;
                OnPropertyChanged();
            }
        }

        public void LoadFromConfig(AppConfig config)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));

            config.AI ??= new AIConfig();
            config.Boss ??= new BossConfig();
            config.Zhilian ??= new ZhilianConfig();
            config.Job51 ??= new Job51Config();
            config.FilterKeywords ??= new List<string>();

            BaseUrl = config.AI.BaseUrl ?? "https://api.deepseek.com/v1";
            ApiKey = config.AI.ApiKey ?? "";
            Model = config.AI.Model ?? "deepseek-chat";

            Keywords = string.Join(",", config.Boss.Keywords ?? new List<string>());
            Cities = string.Join(",", config.Boss.CityCode ?? new List<string>());
            Salary = config.Boss.Salary ?? "15-30K";
            Experience = config.Boss.Experience?.FirstOrDefault() ?? "3-5年";
            EnableAi = config.Boss.EnableAI;
            SayHi = config.Boss.SayHi ?? "您好，我对贵公司的这个岗位很感兴趣，希望能有机会进一步沟通。";

            FilterKeywords = string.Join(",", config.FilterKeywords);
            Job51PreferredAttachmentName = config.Job51.PreferredAttachmentName ?? "";
        }

        public void ApplyToConfig(AppConfig config)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));

            config.AI ??= new AIConfig();
            config.Boss ??= new BossConfig();
            config.Zhilian ??= new ZhilianConfig();
            config.Job51 ??= new Job51Config();
            config.FilterKeywords ??= new List<string>();

            config.AI.BaseUrl = BaseUrl?.Trim() ?? "";
            config.AI.ApiKey = ApiKey?.Trim() ?? "";
            config.AI.Model = Model?.Trim() ?? "";

            config.Boss.Keywords = SplitToList(Keywords);
            config.Boss.CityCode = SplitToList(Cities);
            config.Boss.Salary = Salary?.Trim() ?? "";
            config.Boss.Experience = new List<string> { Experience?.Trim() ?? "" };
            config.Boss.EnableAI = EnableAi;
            config.Boss.SayHi = SayHi?.Trim() ?? "";

            config.FilterKeywords = SplitToList(FilterKeywords);

            config.Zhilian.Keywords = SplitToList(Keywords);
            config.Job51.Keywords = SplitToList(Keywords);
        }

        public void AppendLog(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            var timestamp = DateTime.Now.ToString("HH:mm:ss");
            _logBuilder.AppendLine($"{timestamp} - {message}");
            LogText = _logBuilder.ToString();
        }

        public void ClearLog()
        {
            _logBuilder.Clear();
            LogText = string.Empty;
        }

        public void SetStatus(string status)
        {
            StatusText = status;
        }

        public void SetLoginStatus(bool isLoggedIn, string statusText)
        {
            IsLoggedIn = isLoggedIn;
            LoginStatusText = statusText;
            LoginStatusBrush = new SolidColorBrush(isLoggedIn
                ? Color.FromRgb(40, 167, 69)
                : Color.FromRgb(220, 53, 69));
        }

        public void SetPlatformStats(string platformName, int appliedJobs, int blackCompanies)
        {
            var text = $"已投递: {appliedJobs} | 黑名单: {blackCompanies}";
            switch (platformName.ToLower())
            {
                case "boss":
                case "boss直聘":
                    BossStats = text;
                    break;
                case "zhilian":
                case "智联招聘":
                    ZhilianStats = text;
                    break;
                case "job51":
                case "前程无忧":
                    Job51Stats = text;
                    break;
            }
        }

        static List<string> SplitToList(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return new List<string>();
            return value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim())
                .Where(x => x.Length > 0)
                .ToList();
        }

        void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            if (propertyName == null) return;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

