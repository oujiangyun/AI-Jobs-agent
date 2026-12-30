using JobsManage.AI;
using JobsManage.Models;
using JobsManage.Utils;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace MonkeyJob
{
    public partial class MainWindow
    {
        // 简历导入和画像保存由 WPF 独立处理。
        private CSharpAIService? _resumeProfileAIService;
        private string _resumeProfileSourceName = string.Empty;
        private DateTime? _resumeProfileSavedAt;

        // 存储已上传的文档信息
        private readonly List<UploadedDocument> _uploadedDocuments = new List<UploadedDocument>();

        /// <summary>
        /// 上传文档按钮点击事件
        /// </summary>
        private async void btnUploadDocument_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var openFileDialog = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "选择简历文件",
                    Filter = "Word文档 (*.docx;*.doc)|*.docx;*.doc|PDF文件 (*.pdf)|*.pdf|所有支持的格式 (*.docx;*.doc;*.pdf)|*.docx;*.doc;*.pdf",
                    Multiselect = false
                };

                if (openFileDialog.ShowDialog() == true)
                {
                    await ProcessUploadedFiles(openFileDialog.FileNames);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "文档上传失败");
                MessageBox.Show($"文档上传失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 处理上传的文件
        /// </summary>
        private async Task ProcessUploadedFiles(string[] filePaths)
        {
            ShowUploadStatus("正在处理上传文件...", true);

            try
            {
                foreach (var filePath in filePaths.Take(1))
                {
                    var fileInfo = new FileInfo(filePath);
                    
                    // 验证文件大小（限制为10MB）
                    if (fileInfo.Length > 10 * 1024 * 1024)
                    {
                        AppendLog($"文件 {fileInfo.Name} 超过10MB限制，已跳过");
                        continue;
                    }

                    // 读取文件内容
                    string content = await ExtractDocumentContent(filePath);
                    
                    if (!string.IsNullOrEmpty(content))
                    {
                        // 创建上传文档对象
                        var uploadedDoc = new UploadedDocument
                        {
                            FileName = fileInfo.Name,
                            FilePath = filePath,
                            FileSize = fileInfo.Length,
                            ContentType = GetContentType(fileInfo.Extension),
                            Content = content,
                            UploadTime = DateTime.Now
                        };

                        if (_resumeProfileAIService == null)
                            throw new InvalidOperationException("AI简历画像服务尚未初始化");

                        ShowUploadStatus("AI正在生成岗位匹配画像...", true);
                        var profile = await _resumeProfileAIService.GenerateResumeProfileAsync(content);
                        txtResumeProfile.Text = profile;
                        _resumeProfileSourceName = fileInfo.Name;
                        lblResumeProfileInfo.Text = $"来源：{fileInfo.Name}（{DateTime.Now:yyyy-MM-dd HH:mm}）· 请核对内容后保存";

                        _uploadedDocuments.Clear();
                        _uploadedDocuments.Add(uploadedDoc);
                        AppendLog($"已从 {fileInfo.Name} 提取简历并生成画像，请检查后点击“保存当前画像”。");
                    }
                }

                UpdateUploadedDocumentsList();
                ShowUploadStatus("画像已生成；核对后点击保存，保存前岗位筛选仍使用旧画像。", false);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "处理上传文件时发生错误");
                ShowUploadStatus("上传失败", false);
                MessageBox.Show($"处理文件时发生错误: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void btnSaveResumeProfile_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_resumeProfileAIService == null)
                    throw new InvalidOperationException("AI简历画像服务尚未初始化");
                if (string.IsNullOrWhiteSpace(txtResumeProfile.Text))
                {
                    lblResumeProfileSaveStatus.Text = "画像为空，请先上传简历并生成画像。";
                    return;
                }

                btnSaveResumeProfile.IsEnabled = false;
                lblResumeProfileSaveStatus.Text = "正在保存画像…";
                // 数据库提交完成后再显示成功，提示保留在保存按钮下方。
                await _resumeProfileAIService.SaveCurrentResumeProfileAsync(txtResumeProfile.Text);
                _resumeProfileSavedAt = DateTime.Now;
                var source = string.IsNullOrWhiteSpace(_resumeProfileSourceName) ? "手动编辑" : _resumeProfileSourceName;
                lblResumeProfileInfo.Text = $"当前画像已保存 · 来源：{source} · 更新时间：{_resumeProfileSavedAt:yyyy-MM-dd HH:mm:ss}";
                AppendLog("岗位匹配画像已保存；后续岗位筛选将使用此版本。");
                lblResumeProfileSaveStatus.Text = "保存成功，后续岗位匹配将使用这份画像。";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "保存岗位匹配画像失败");
                lblResumeProfileSaveStatus.Text = $"保存画像失败：{ex.Message}";
            }
            finally
            {
                btnSaveResumeProfile.IsEnabled = true;
            }
        }

        /// <summary>
        /// 从文档中提取文本内容
        /// </summary>
        private async Task<string> ExtractDocumentContent(string filePath)
        {
            try
            {
                // 使用DocumentReader工具类提取文档内容
                return await DocumentReader.ExtractTextAsync(filePath);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "提取文档内容失败: {FilePath}", filePath);
                throw;
            }
        }

        /// <summary>
        /// 获取文件内容类型
        /// </summary>
        private string GetContentType(string extension)
        {
            return extension.ToLowerInvariant() switch
            {
                ".pdf" => "PDF文档",
                ".docx" => "Word文档",
                ".doc" => "Word文档",
                _ => "未知格式"
            };
        }

        /// <summary>
        /// 显示上传状态
        /// </summary>
        private void ShowUploadStatus(string message, bool showProgress)
        {
            var statusBorder = FindName("uploadStatusBorder") as Border;
            var statusText = FindName("lblUploadStatus") as TextBlock;
            var progressBar = FindName("uploadProgress") as ProgressBar;

            if (statusBorder != null && statusText != null)
            {
                statusBorder.Visibility = Visibility.Visible;
                statusText.Text = message;
                
                if (progressBar != null)
                {
                    progressBar.Visibility = showProgress ? Visibility.Visible : Visibility.Collapsed;
                }

                // 如果不显示进度条，3秒后隐藏状态
                if (!showProgress)
                {
                    var timer = new System.Windows.Threading.DispatcherTimer
                    {
                        Interval = TimeSpan.FromSeconds(3)
                    };
                    timer.Tick += (s, e) =>
                    {
                        statusBorder.Visibility = Visibility.Collapsed;
                        timer.Stop();
                    };
                    timer.Start();
                }
            }
        }

        /// <summary>
        /// 更新已上传文档列表显示
        /// </summary>
        private void UpdateUploadedDocumentsList()
        {
            var docsBorder = FindName("uploadedDocsBorder") as Border;
            var docsList = FindName("uploadedDocsList") as ItemsControl;

            if (docsBorder != null && docsList != null)
            {
                if (_uploadedDocuments.Count > 0)
                {
                    docsBorder.Visibility = Visibility.Visible;
                    docsList.ItemsSource = _uploadedDocuments;
                }
                else
                {
                    docsBorder.Visibility = Visibility.Collapsed;
                    docsList.ItemsSource = null;
                }
            }
        }

        /// <summary>
        /// 移除已上传的文档
        /// </summary>
        private void RemoveUploadedDoc_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is Button button && button.Tag is UploadedDocument doc)
                {
                    _uploadedDocuments.Remove(doc);
                    UpdateUploadedDocumentsList();
                    AppendLog($"已移除文档: {doc.FileName}");
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "移除文档失败");
            }
        }
    }
}
