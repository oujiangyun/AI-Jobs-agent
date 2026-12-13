using Microsoft.Extensions.Logging;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MonkeyJob
{
    public partial class MainWindow
    {
        // WPF 内置聊天与角色切换。
        private AIChatHelper? _aiChatHelper;

        // AI聊天相关事件处理方法
        private async void btnSendChat_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var inputBox = FindName("txtChatInput") as System.Windows.Controls.TextBox;
                if (inputBox == null || string.IsNullOrWhiteSpace(inputBox.Text))
                    return;

                var userMessage = inputBox.Text.Trim();
                inputBox.Clear();

                if (_aiChatHelper != null)
                {
                    await _aiChatHelper.SendChatMessageAsync(userMessage);
                }
                else
                {
                    AppendLog("错误：AI聊天助手未初始化");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "发送聊天消息失败");
                AppendLog($"发送聊天消息失败: {ex.Message}");
            }
        }

        private void txtChatInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                e.Handled = true;
                btnSendChat_Click(sender, e);
            }
        }

        /// <summary>
        /// 清空聊天输入框
        /// </summary>
        private void ClearChatInput_Click(object sender, RoutedEventArgs e)
        {
            var txtChatInput = FindName("txtChatInput") as System.Windows.Controls.TextBox;
            if (txtChatInput != null)
            {
                txtChatInput.Clear();
                txtChatInput.Focus();
            }
        }

        /// <summary>
        /// 聊天输入框文本变化时自动调整高度
        /// </summary>
        private void txtChatInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is System.Windows.Controls.TextBox textBox)
            {
                // 计算需要的行数
                var lines = textBox.Text.Split("").Length;
                var desiredHeight = Math.Max(80, Math.Min(200, lines * 24 + 16)); // 每行约24px，加上padding

                // 只有当高度变化时才设置
                if (Math.Abs(textBox.Height - desiredHeight) > 5)
                {
                    textBox.Height = desiredHeight;
                }
            }
        }

        private void btnQuickQuestion_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is System.Windows.Controls.Button button && button.Tag is string question)
                {
                    var inputBox = FindName("txtChatInput") as System.Windows.Controls.TextBox;
                    if (inputBox != null)
                    {
                        inputBox.Text = question;
                        inputBox.Focus();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "处理快捷问题失败");
            }
        }

        private void btnClearChat_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var result = MessageBox.Show("确定要清空所有聊天记录吗？", "确认清空", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result == MessageBoxResult.Yes && _aiChatHelper != null)
                {

                    _aiChatHelper.ClearChat();
                    AppendLog("聊天记录已清空");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "清空聊天记录失败");
                AppendLog($"清空聊天记录失败: {ex.Message}");
            }
        }

        private void btnSaveChat_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var saveFileDialog = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "保存聊天记录",
                    Filter = "文本文件 (*.txt)|*.txt",
                    FileName = $"chat_history_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    // 简单保存聊天记录
                    var sb = new StringBuilder();
                    sb.AppendLine($"聊天记录 - 保存时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                    sb.AppendLine(new string('=', 50));

                    if (_aiChatHelper != null)
                    {
                        foreach (var message in _aiChatHelper.ChatMessages)
                        {
                            sb.AppendLine($"[{message.Time}] {message.Role}:");
                            sb.AppendLine(message.Message);
                            sb.AppendLine();
                        }
                    }

                    File.WriteAllText(saveFileDialog.FileName, sb.ToString());
                    AppendLog($"聊天记录已保存: {Path.GetFileName(saveFileDialog.FileName)}");
                    MessageBox.Show("聊天记录保存成功！", "保存完成", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "保存聊天记录失败");
                AppendLog($"保存聊天记录失败: {ex.Message}");
                MessageBox.Show($"保存聊天记录失败: {ex.Message}", "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }



        private void InitializeChatInterface()
        {
            try
            {
                // 确保AI聊天助手已创建
                if (_aiChatHelper == null)
                {
                    return;
                }

                // 绑定聊天消息到UI控件
                if (FindName("chatMessagesControl") is System.Windows.Controls.ItemsControl chatControl)
                {
                    chatControl.ItemsSource = _aiChatHelper.ChatMessages;
                    chatControl.Items.Refresh();
                }

                // 设置温度滑块事件
                if (FindName("sliderTemperature") is System.Windows.Controls.Slider tempSlider)
                {
                    tempSlider.ValueChanged += (s, e) =>
                    {
                        if (FindName("lblTemperature") is System.Windows.Controls.TextBlock tempLabel)
                        {
                            tempLabel.Text = e.NewValue.ToString("F1");
                        }
                    };
                }

                AppendLog("AI聊天界面初始化完成");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "初始化AI聊天界面失败");
                AppendLog($"初始化AI聊天界面失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 切换AI角色
        /// </summary>
        /// <param name="newRole">新角色名称</param>
        public void SwitchAIRole(string newRole)
        {
            try
            {
                if (_appConfig == null)
                {
                    AppendLog("配置未加载，无法切换角色");
                    return;
                }

                // 重新创建AI聊天助手
                var repository = _dataManager?.GetRepository();
                if (repository == null)
                {
                    throw new InvalidOperationException("无法获取数据库仓储服务");
                }
                _aiChatHelper = new AIChatHelper(this, _appConfig, repository, newRole);

                // 重新初始化界面
                InitializeChatInterface();

                AppendLog($"已切换到{newRole}角色");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "切换AI角色失败");
                AppendLog($"切换AI角色失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 角色选择下拉框变更事件
        /// </summary>
        private void CmbChatRole_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            try
            {
                if (sender is System.Windows.Controls.ComboBox comboBox && comboBox.SelectedItem != null)
                {
                    string selectedRole = "求职助手"; // 默认值
                    if (comboBox.SelectedItem is System.Windows.Controls.ComboBoxItem comboBoxItem)
                    {
                        selectedRole = comboBoxItem.Content?.ToString() ?? "求职助手";
                    }
                    else
                    {
                        selectedRole = comboBox.SelectedItem.ToString() ?? "求职助手";
                    }

                    if (!string.IsNullOrEmpty(selectedRole))
                    {
                        SwitchAIRole(selectedRole);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "角色选择变更失败");
                AppendLog($"角色选择变更失败: {ex.Message}");
            }
        }
    }
}
