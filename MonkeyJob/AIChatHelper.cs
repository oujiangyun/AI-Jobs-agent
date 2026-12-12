using JobsManage.AI;
using JobsManage.Models;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Extensions.Logging;

namespace MonkeyJob
{
    /// <summary>
    /// 单条聊天消息（用于界面绑定）
    /// </summary>
    public class ChatMessage : INotifyPropertyChanged
    {
        private string _role = "";
        private string _message = "";
        private string _time = "";
        private string _backgroundColor = "#E8F5E8";
        private string _roleColor = "#155724";
        private HorizontalAlignment _alignment = HorizontalAlignment.Left;

        public string Role
        {
            get => _role;
            set { _role = value; OnPropertyChanged(nameof(Role)); }
        }

        public string Message
        {
            get => _message;
            set { _message = value; OnPropertyChanged(nameof(Message)); }
        }

        public string Time
        {
            get => _time;
            set { _time = value; OnPropertyChanged(nameof(Time)); }
        }

        public string BackgroundColor
        {
            get => _backgroundColor;
            set { _backgroundColor = value; OnPropertyChanged(nameof(BackgroundColor)); }
        }

        public string RoleColor
        {
            get => _roleColor;
            set { _roleColor = value; OnPropertyChanged(nameof(RoleColor)); }
        }

        public HorizontalAlignment Alignment
        {
            get => _alignment;
            set { _alignment = value; OnPropertyChanged(nameof(Alignment)); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    /// <summary>
    /// AI 聊天助手：负责协调 UI 和 C# Agent 服务
    /// </summary>
    public class AIChatHelper
    {
        private readonly ObservableCollection<ChatMessage> _chatMessages = new();
        private readonly MainWindow _mainWindow;
        private readonly JobsManage.Data.SQLiteRepository _repository;
        private readonly ILogger<AIChatHelper> _logger;
        private readonly string _selectedRole;

        private CSharpAIService _service;
        private string _currentSessionId;
        private DateTime _chatStartTime = DateTime.Now;
        private int _messageCount;
        private int _charCount;

        public ObservableCollection<ChatMessage> ChatMessages => _chatMessages;
        public string CurrentSessionId => _currentSessionId;

        public AIChatHelper(MainWindow mainWindow, AppConfig appConfig, JobsManage.Data.SQLiteRepository repository, string selectedRole = "求职助手")
        {
            _mainWindow = mainWindow ?? throw new ArgumentNullException(nameof(mainWindow));
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _selectedRole = string.IsNullOrWhiteSpace(selectedRole) ? "求职助手" : selectedRole;

            var loggerFactory = LoggerFactory.Create(builder => builder.AddConsole());
            _logger = loggerFactory.CreateLogger<AIChatHelper>();

            _service = new CSharpAIService(_selectedRole, appConfig.AI);
            _currentSessionId = Guid.NewGuid().ToString("N");

            InitializeChat(_selectedRole);
        }

        public void StartNewSession()
        {
            _chatMessages.Clear();
            _messageCount = 0;
            _charCount = 0;
            _chatStartTime = DateTime.Now;
            _currentSessionId = Guid.NewGuid().ToString("N");

            InitializeChat();
        }

        private void InitializeChat(string role = "求职助手")
        {
            var welcomeMessage = role switch
            {
                "求职助手" => "您好！我是您的智能求职助手傻狍子，可以帮您：\n• 优化简历\n• 提供面试技巧\n• 分析薪资谈判策略\n• 制定职业规划\n\n请随时向我提问！",
                "职业顾问" => "您好！我是您的职业顾问，专注于：\n• 职业发展规划\n• 行业趋势分析\n• 求职策略制定\n• 职场技能提升\n\n让我帮助您找到最适合的职业道路！",
                "简历优化师" => "您好！我是您的简历优化专家，擅长：\n• 简历内容优化\n• 格式排版调整\n• 关键词优化\n• 个人亮点提炼\n\n让我帮您打造一份完美的简历！",
                "面试教练" => "您好！我是您的面试教练，专注于：\n• 面试技巧培训\n• 常见问题解答\n• 模拟面试练习\n• 自信心态建设\n\n让我们一起攻克面试难关！",
                "通用助手" => "您好！我是您的通用AI助手，可以帮您解答各种问题，提供专业建议和支持。\n\n有什么可以帮助您的吗？",
                _ => "您好！我是您的智能助手，很高兴为您服务！\n\n有什么可以帮助您的吗？"
            };

            AddChatMessage(role, welcomeMessage, "#E3F2FD", "#1565C0", HorizontalAlignment.Left);
        }

        public void AddChatMessage(string role, string message, string backgroundColor, string roleColor, HorizontalAlignment alignment, string? time = null)
        {
            var chatMessage = new ChatMessage
            {
                Role = role,
                Message = message,
                Time = time ?? DateTime.Now.ToString("HH:mm:ss"),
                BackgroundColor = backgroundColor,
                RoleColor = roleColor,
                Alignment = alignment
            };

            _chatMessages.Add(chatMessage);

            if (!message.Contains("我是您的") && !message.Contains("可以帮您："))
            {
                try
                {
                    var json = JsonSerializer.Serialize(new
                    {
                        SessionId = _currentSessionId,
                        Role = role,
                        Message = message,
                        Time = chatMessage.Time
                    });

                    _ = _repository.SaveChatMessageAsync(json, 1);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "保存聊天消息失败");
                }
            }

            if (_mainWindow.FindName("chatScrollViewer") is System.Windows.Controls.ScrollViewer scrollViewer)
            {
                scrollViewer.ScrollToEnd();
            }
        }

        public void UpdateChatStatistics()
        {
            try
            {
                if (_mainWindow.FindName("lblMessageCount") is System.Windows.Controls.TextBlock messageCountLabel)
                    messageCountLabel.Text = _messageCount.ToString();

                if (_mainWindow.FindName("lblCharCount") is System.Windows.Controls.TextBlock charCountLabel)
                    charCountLabel.Text = _charCount.ToString();

                if (_mainWindow.FindName("lblChatDuration") is System.Windows.Controls.TextBlock durationLabel)
                {
                    var duration = DateTime.Now - _chatStartTime;
                    durationLabel.Text = $"{duration.Hours:D2}:{duration.Minutes:D2}:{duration.Seconds:D2}";
                }
            }
            catch
            {
            }
        }

        public void UpdateAIStatus(string status)
        {
            try
            {
                if (_mainWindow.FindName("lblAIStatus") is System.Windows.Controls.TextBlock statusLabel)
                    statusLabel.Text = status;
            }
            catch
            {
            }
        }

        public async Task SendChatMessageAsync(string userMessage)
        {
            if (string.IsNullOrWhiteSpace(userMessage))
                return;

            AddChatMessage("你", userMessage, "#E8F5E8", "#155724", HorizontalAlignment.Right);

            _messageCount += 2;
            _charCount += userMessage.Length;
            UpdateChatStatistics();

            UpdateAIStatus("思考中...");

            var aiMessage = new ChatMessage
            {
                Role = _selectedRole,
                Message = "正在思考中...",
                Time = DateTime.Now.ToString("HH:mm:ss"),
                BackgroundColor = "#E3F2FD",
                RoleColor = "#1565C0",
                Alignment = HorizontalAlignment.Left
            };
            _chatMessages.Add(aiMessage);

            try
            {
                await UseRegularAIServiceAsync(userMessage, aiMessage);

                // 更新字符统计
                _charCount += aiMessage.Message.Length;
                UpdateChatStatistics();

                UpdateAIStatus("就绪");
            }
            catch (Exception ex)
            {
                // 更新错误消息
                _mainWindow.Dispatcher.Invoke(() =>
                {
                    aiMessage.Message = $"抱歉，处理您的请求时出错：{ex.Message}";
                    aiMessage.BackgroundColor = "#FFEBEE";
                    aiMessage.RoleColor = "#C62828";
                });
                UpdateAIStatus("错误");
            }
        }

        private async Task UseRegularAIServiceAsync(string userMessage, ChatMessage aiMessage)
        {
            UpdateAIStatus("回复中...");

            bool hasReceivedResponse = false;
            await _service.SendMessageStreaming(userMessage, (response) =>
            {
                hasReceivedResponse = true;

                _mainWindow.Dispatcher.Invoke(() =>
                {
                    aiMessage.Message = response;

                    if (_mainWindow.FindName("chatScrollViewer") is System.Windows.Controls.ScrollViewer scrollViewer)
                    {
                        scrollViewer.ScrollToEnd();
                    }
                });
            });

            if (!hasReceivedResponse)
            {
                _mainWindow.Dispatcher.Invoke(() =>
                {
                    aiMessage.Message = "未收到AI响应，请检查网络连接和API配置。";
                    aiMessage.BackgroundColor = "#FFF3E0";
                    aiMessage.RoleColor = "#E65100";
                });
            }
        }

        public async Task ClearChat()
        {
            _chatMessages.Clear();
            _messageCount = 0;
            _charCount = 0;
            _chatStartTime = DateTime.Now;
            await _service.ClearChat();
            AddChatMessage("AI助手", "聊天记录已清空，有什么可以帮助您的吗？", "#E3F2FD", "#1565C0", HorizontalAlignment.Left);
            UpdateChatStatistics();
        }
    }
}
