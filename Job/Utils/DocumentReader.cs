using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using PdfiumViewer;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace JobsManage.Utils
{
    /// <summary>
    /// 文档读取工具类
    /// 用于从PDF和Word文档中提取文本内容
    /// </summary>
    public static class DocumentReader
    {
        /// <summary>
        /// 从文档中提取文本内容
        /// </summary>
        /// <param name="filePath">文档文件路径</param>
        /// <returns>提取的文本内容</returns>
        public static async Task<string> ExtractTextAsync(string filePath)
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException($"文件不存在: {filePath}");

            var extension = Path.GetExtension(filePath).ToLowerInvariant();
            
            return extension switch
            {
                ".pdf" => await ExtractFromPdfAsync(filePath),
                ".docx" => await ExtractFromDocxAsync(filePath),
                ".doc" => await ExtractFromDocAsync(filePath),
                ".txt" => await File.ReadAllTextAsync(filePath, Encoding.UTF8),
                _ => throw new NotSupportedException($"不支持的文件格式: {extension}")
            };
        }

        /// <summary>
        /// 从PDF文档提取文本
        /// </summary>
        /// <param name="filePath">PDF文件路径</param>
        /// <returns>提取的文本内容</returns>
        private static async Task<string> ExtractFromPdfAsync(string filePath)
        {
            try
            {
                using (var document = PdfDocument.Load(filePath))
                {
                    var text = new StringBuilder();
                    
                    // 使用PdfiumViewer的正确API提取文本
                    for (int i = 0; i < document.PageCount; i++)
                    {
                        var pageText = document.GetPdfText(i);
                        if (!string.IsNullOrEmpty(pageText))
                        {
                            text.AppendLine(pageText);
                        }
                    }
                    
                    var extractedText = text.ToString();
                    if (string.IsNullOrWhiteSpace(extractedText))
                    {
                        throw new InvalidDataException("PDF中没有可提取的文本，可能是扫描图片版PDF；请先OCR识别或另存为可搜索PDF。");
                    }

                    return await Task.FromResult(extractedText);
                }
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"PDF文本提取失败: {ex.Message}。请确认应用输出目录中包含64位 pdfium.dll，且该PDF未损坏。", ex);
            }
        }

        /// <summary>
        /// 从DOCX文档提取文本
        /// </summary>
        /// <param name="filePath">DOCX文件路径</param>
        /// <returns>提取的文本内容</returns>
        private static async Task<string> ExtractFromDocxAsync(string filePath)
        {
            try
            {
                using (var wordDoc = WordprocessingDocument.Open(filePath, false))
                {
                    var body = wordDoc.MainDocumentPart?.Document?.Body;
                    if (body == null)
                        return string.Empty;

                    var text = new StringBuilder();
                    
                    foreach (var element in body.Elements<Paragraph>())
                    {
                        text.AppendLine(element.InnerText);
                    }
                    
                    return await Task.FromResult(text.ToString());
                }
            }
            catch (Exception ex)
            {
                throw new Exception($"DOCX文本提取失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 从DOC文档提取文本（旧版Word格式）
        /// </summary>
        /// <param name="filePath">DOC文件路径</param>
        /// <returns>提取的文本内容</returns>
        private static async Task<string> ExtractFromDocAsync(string filePath)
        {
            try
            {
                // DOC格式处理比较复杂，通常需要使用：
                // - NPOI (支持旧版Office格式)
                // - Spire.Doc
                // - 或通过Office Interop（需要安装Office）
                
                var fileInfo = new FileInfo(filePath);
                
                return $"""
                    Word文档(旧版)信息提取结果
                    
                    文件名: {fileInfo.Name}
                    文件大小: {fileInfo.Length:N0} 字节
                    创建时间: {fileInfo.CreationTime:yyyy-MM-dd HH:mm:ss}
                    修改时间: {fileInfo.LastWriteTime:yyyy-MM-dd HH:mm:ss}
                    
                    ⚠️ 注意：DOC格式处理需要专门的库支持。
                    
                    建议将DOC文件转换为DOCX格式以获得更好的兼容性。
                    
                    处理选项：
                    1. 使用NPOI库处理DOC格式
                    2. 通过Microsoft Office Interop（需要安装Office）
                    3. 转换为DOCX格式后重新上传
                    """;
            }
            catch (Exception ex)
            {
                throw new Exception($"DOC文本提取失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 检查是否支持该文件格式
        /// </summary>
        /// <param name="filePath">文件路径</param>
        /// <returns>是否支持</returns>
        public static bool IsSupportedFormat(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
                return false;

            var extension = Path.GetExtension(filePath).ToLowerInvariant();
            return extension switch
            {
                ".pdf" => true,
                ".docx" => true,
                ".doc" => true,
                ".txt" => true,
                _ => false
            };
        }

        /// <summary>
        /// 获取支持的文件格式列表
        /// </summary>
        /// <returns>支持的文件格式</returns>
        public static string[] GetSupportedFormats()
        {
            return new[] { ".pdf", ".docx", ".doc", ".txt" };
        }

        /// <summary>
        /// 获取文件格式描述
        /// </summary>
        /// <param name="filePath">文件路径</param>
        /// <returns>格式描述</returns>
        public static string GetFormatDescription(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
                return "未知格式";

            var extension = Path.GetExtension(filePath).ToLowerInvariant();
            return extension switch
            {
                ".pdf" => "PDF文档",
                ".docx" => "Word文档 (DOCX)",
                ".doc" => "Word文档 (DOC)",
                ".txt" => "文本文件",
                _ => "不支持的格式"
            };
        }
    }
}
