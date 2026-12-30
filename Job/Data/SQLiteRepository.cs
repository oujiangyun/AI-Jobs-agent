using JobsManage.Exceptions;
using JobsManage.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace JobsManage.Data;

/// <summary>
/// SQLite 数据仓储，提供数据访问方法
/// </summary>
public class SQLiteRepository : IDisposable
{
    private readonly DatabaseContext _context;
    private readonly ILogger<SQLiteRepository> _logger;
    private bool _disposed;

    /// <summary>
    /// 创建 SQLiteRepository 实例
    /// </summary>
    /// <param name="context">数据库上下文</param>
    /// <param name="logger">日志记录器</param>
    public SQLiteRepository(DatabaseContext context, ILogger<SQLiteRepository> logger)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<string?> GetSettingAsync(string key)
    {
        using var connection = _context.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT SettingValue FROM AppSettings WHERE SettingKey = @key;";
        command.Parameters.AddWithValue("@key", key);
        return await command.ExecuteScalarAsync() as string;
    }

    public async Task SaveSettingAsync(string key, string value, bool overwrite = true)
    {
        using var connection = _context.CreateConnection();
        using var command = connection.CreateCommand();
        // 首次迁移只补缺失记录，避免覆盖另一个窗口已经写入的设置。
        command.CommandText = overwrite
            ? """
                INSERT INTO AppSettings (SettingKey, SettingValue) VALUES (@key, @value)
                ON CONFLICT (SettingKey) DO UPDATE SET SettingValue = excluded.SettingValue;
                """
            : """
                INSERT INTO AppSettings (SettingKey, SettingValue) VALUES (@key, @value)
                ON CONFLICT (SettingKey) DO NOTHING;
                """;
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@value", value);
        await command.ExecuteNonQueryAsync();
    }

    #region 平台管理

    /// <summary>
    /// 获取或创建平台 ID
    /// </summary>
    /// <param name="platformName">平台名称</param>
    /// <returns>平台 ID</returns>
    public async Task<long> GetOrCreatePlatformIdAsync(string platformName)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            // 先尝试获取现有平台
            command.CommandText = "SELECT Id FROM Platforms WHERE Name = @name";
            command.Parameters.AddWithValue("@name", platformName);

            var result = await command.ExecuteScalarAsync();
            if (result != null)
            {
                return Convert.ToInt64(result);
            }

            // 如果不存在，则创建新平台
            command.CommandText = "INSERT INTO Platforms (Name) VALUES (@name); SELECT last_insert_rowid();";
            result = await command.ExecuteScalarAsync();

            var platformId = Convert.ToInt64(result);
            _logger.LogInformation("创建新平台: {PlatformName}, ID: {PlatformId}", platformName, platformId);

            return platformId;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取或创建平台 ID 失败: {PlatformName}", platformName);
            throw new DatabaseException($"获取或创建平台 ID 失败: {platformName}", ex);
        }
    }

    #endregion

    #region 简历管理

    /// <summary>
    /// 保存完整简历内容到数据库（用于生成Word文档）
    /// </summary>
    /// <param name="resumeContent">完整的简历内容</param>
    /// <param name="fileName">文件名（可选）</param>
    /// <returns>保存结果</returns>
    public async Task<string> SaveResumeToDatabaseAsync(string resumeContent, string fileName = null)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                INSERT INTO Resumes (FullContent, FileName, CreatedAt) 
                VALUES (@fullContent, @fileName, @createdAt);
                SELECT last_insert_rowid();";

            command.Parameters.AddWithValue("@fullContent", resumeContent);
            command.Parameters.AddWithValue("@fileName", fileName ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("@createdAt", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            var result = await command.ExecuteScalarAsync();
            var resumeId = Convert.ToInt64(result);

            _logger.LogInformation("简历保存成功，ID: {ResumeId}, 文件名: {FileName}", resumeId, fileName);
            return $"简历已成功保存到数据库，ID: {resumeId}";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存简历到数据库失败");
            throw new DatabaseException($"保存简历到数据库失败: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// 保存结构化简历数据到数据库（用于LLM分析和投递）
    /// </summary>
    /// <param name="name">姓名</param>
    /// <param name="email">邮箱</param>
    /// <param name="phone">电话</param>
    /// <param name="education">教育背景</param>
    /// <param name="workExperience">工作经历</param>
    /// <param name="skills">技能</param>
    /// <param name="projects">项目经验</param>
    /// <returns>保存的简历ID和结构化数据</returns>
    public async Task<(long resumeId, ResumeData resumeData)> SaveStructuredResumeToDatabaseAsync(
        string name, string email, string phone, string education,
        string workExperience, string skills, string projects = "")
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            // 构建完整简历内容（保持格式用于Word生成）
            var fullContent = $@"姓名: {name}
邮箱: {email}
电话: {phone}

教育背景:
{education}

工作经历:
{workExperience}

技能专长:
{skills}

{(string.IsNullOrEmpty(projects) ? "" : "项目经验:\n" + projects)}";

            command.CommandText = @"
                INSERT INTO Resumes (Name, Email, Phone, Education, WorkExperience, Skills, Projects, FullContent, CreatedAt) 
                VALUES (@name, @email, @phone, @education, @workExperience, @skills, @projects, @fullContent, @createdAt);
                SELECT last_insert_rowid();";

            command.Parameters.AddWithValue("@name", name);
            command.Parameters.AddWithValue("@email", email ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("@phone", phone ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("@education", education ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("@workExperience", workExperience ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("@skills", skills ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("@projects", projects ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("@fullContent", fullContent);
            command.Parameters.AddWithValue("@createdAt", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            var result = await command.ExecuteScalarAsync();
            var resumeId = Convert.ToInt64(result);

            // 创建结构化简历数据对象
            var resumeData = new ResumeData
            {
                Id = resumeId,
                Name = name,
                Email = email,
                Phone = phone,
                Education = education,
                WorkExperience = workExperience,
                Skills = skills,
                Projects = projects,
                CreatedAt = DateTime.Now
            };

            _logger.LogInformation("结构化简历保存成功，ID: {ResumeId}, 姓名: {Name}", resumeId, name);
            return (resumeId, resumeData);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存结构化简历到数据库失败");
            throw new DatabaseException($"保存结构化简历到数据库失败: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// 获取所有简历列表
    /// </summary>
    /// <returns>简历列表</returns>
    public async Task<List<dynamic>> GetAllResumesAsync()
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT Id, Name, Email, Phone, FileName, CreatedAt 
                FROM Resumes 
                ORDER BY CreatedAt DESC";

            var resumes = new List<dynamic>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                resumes.Add(new
                {
                    Id = reader.GetInt64(0),
                    Name = reader.IsDBNull(1) ? "未命名" : reader.GetString(1),
                    Email = reader.IsDBNull(2) ? "" : reader.GetString(2),
                    Phone = reader.IsDBNull(3) ? "" : reader.GetString(3),
                    FileName = reader.IsDBNull(4) ? "" : reader.GetString(4),
                    CreatedAt = DateTime.Parse(reader.GetString(5))
                });
            }

            return resumes;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取简历列表失败");
            throw new DatabaseException($"获取简历列表失败: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// 根据ID获取完整简历内容（用于生成Word文档）
    /// </summary>
    /// <param name="resumeId">简历ID</param>
    /// <returns>简历内容</returns>
    public async Task<string> GetResumeContentAsync(long resumeId)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = "SELECT FullContent FROM Resumes WHERE Id = @id";
            command.Parameters.AddWithValue("@id", resumeId);

            var result = await command.ExecuteScalarAsync();
            return result?.ToString() ?? "";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取简历内容失败，ID: {ResumeId}", resumeId);
            throw new DatabaseException($"获取简历内容失败: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// 获取结构化简历数据（用于LLM分析）
    /// </summary>
    /// <param name="resumeId">简历ID</param>
    /// <returns>结构化简历数据</returns>
    public async Task<ResumeData?> GetStructuredResumeAsync(long resumeId)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT Id, Name, Email, Phone, Education, WorkExperience, Skills, Projects, CreatedAt 
                FROM Resumes 
                WHERE Id = @id";
            command.Parameters.AddWithValue("@id", resumeId);

            using var reader = await command.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                return new ResumeData
                {
                    Id = reader.GetInt64(0),
                    Name = reader.IsDBNull(1) ? "" : reader.GetString(1),
                    Email = reader.IsDBNull(2) ? "" : reader.GetString(2),
                    Phone = reader.IsDBNull(3) ? "" : reader.GetString(3),
                    Education = reader.IsDBNull(4) ? "" : reader.GetString(4),
                    WorkExperience = reader.IsDBNull(5) ? "" : reader.GetString(5),
                    Skills = reader.IsDBNull(6) ? "" : reader.GetString(6),
                    Projects = reader.IsDBNull(7) ? "" : reader.GetString(7),
                    CreatedAt = DateTime.Parse(reader.GetString(8))
                };
            }

            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取结构化简历数据失败，ID: {ResumeId}", resumeId);
            throw new DatabaseException($"获取结构化简历数据失败: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// 获取LLM友好的简历JSON格式
    /// </summary>
    /// <param name="resumeId">简历ID</param>
    /// <returns>JSON格式的简历数据</returns>
    public async Task<string?> GetResumeJsonAsync(long resumeId)
    {
        var resumeData = await GetStructuredResumeAsync(resumeId);
        return resumeData?.ToJson();
    }

    /// <summary>
    /// 获取LLM友好的简历文本格式
    /// </summary>
    /// <param name="resumeId">简历ID</param>
    /// <returns>格式化的简历文本</returns>
    public async Task<string?> GetResumeLLMTextAsync(long resumeId)
    {
        var resumeData = await GetStructuredResumeAsync(resumeId);
        return resumeData?.ToLLMText();
    }

    /// <summary>
    /// 获取所有简历的LLM友好格式列表
    /// </summary>
    /// <returns>简历数据列表</returns>
    public async Task<List<ResumeData>> GetAllResumeDataAsync()
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT Id, Name, Email, Phone, Education, WorkExperience, Skills, Projects, CreatedAt 
                FROM Resumes 
                ORDER BY CreatedAt DESC";

            var resumes = new List<ResumeData>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                resumes.Add(new ResumeData
                {
                    Id = reader.GetInt64(0),
                    Name = reader.IsDBNull(1) ? "未命名" : reader.GetString(1),
                    Email = reader.IsDBNull(2) ? "" : reader.GetString(2),
                    Phone = reader.IsDBNull(3) ? "" : reader.GetString(3),
                    Education = reader.IsDBNull(4) ? "" : reader.GetString(4),
                    WorkExperience = reader.IsDBNull(5) ? "" : reader.GetString(5),
                    Skills = reader.IsDBNull(6) ? "" : reader.GetString(6),
                    Projects = reader.IsDBNull(7) ? "" : reader.GetString(7),
                    CreatedAt = DateTime.Parse(reader.GetString(8))
                });
            }

            return resumes;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取简历数据列表失败");
            throw new DatabaseException($"获取简历数据列表失败: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// 根据姓名搜索简历（LLM友好格式）
    /// </summary>
    /// <param name="name">姓名关键词</param>
    /// <returns>匹配的简历列表</returns>
    public async Task<List<ResumeData>> SearchResumesByNameAsync(string name)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT Id, Name, Email, Phone, Education, WorkExperience, Skills, Projects, CreatedAt 
                FROM Resumes 
                WHERE Name LIKE @name 
                ORDER BY CreatedAt DESC";
            command.Parameters.AddWithValue("@name", $"%{name}%");

            var resumes = new List<ResumeData>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                resumes.Add(new ResumeData
                {
                    Id = reader.GetInt64(0),
                    Name = reader.IsDBNull(1) ? "未命名" : reader.GetString(1),
                    Email = reader.IsDBNull(2) ? "" : reader.GetString(2),
                    Phone = reader.IsDBNull(3) ? "" : reader.GetString(3),
                    Education = reader.IsDBNull(4) ? "" : reader.GetString(4),
                    WorkExperience = reader.IsDBNull(5) ? "" : reader.GetString(5),
                    Skills = reader.IsDBNull(6) ? "" : reader.GetString(6),
                    Projects = reader.IsDBNull(7) ? "" : reader.GetString(7),
                    CreatedAt = DateTime.Parse(reader.GetString(8))
                });
            }

            return resumes;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "搜索简历失败，姓名关键词: {Name}", name);
            throw new DatabaseException($"搜索简历失败: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// 删除简历
    /// </summary>
    /// <param name="resumeId">简历ID</param>
    /// <returns>删除结果</returns>
    public async Task<string> DeleteResumeAsync(long resumeId)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = "DELETE FROM Resumes WHERE Id = @id";
            command.Parameters.AddWithValue("@id", resumeId);

            var rowsAffected = await command.ExecuteNonQueryAsync();
            if (rowsAffected > 0)
            {
                _logger.LogInformation("简历删除成功，ID: {ResumeId}", resumeId);
                return $"简历删除成功，ID: {resumeId}";
            }
            else
            {
                return $"未找到ID为 {resumeId} 的简历";
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "删除简历失败，ID: {ResumeId}", resumeId);
            throw new DatabaseException($"删除简历失败: {ex.Message}", ex);
        }
    }

    #endregion

    #region 黑名单公司管理

    /// <summary>
    /// 添加黑名单公司
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <param name="companyName">公司名称</param>
    public async Task AddBlacklistCompanyAsync(long platformId, string companyName)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                INSERT OR IGNORE INTO BlacklistCompanies (PlatformId, CompanyName) 
                VALUES (@platformId, @companyName)";
            command.Parameters.AddWithValue("@platformId", platformId);
            command.Parameters.AddWithValue("@companyName", companyName);

            await command.ExecuteNonQueryAsync();
            _logger.LogDebug("添加黑名单公司: {CompanyName}, 平台 ID: {PlatformId}", companyName, platformId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "添加黑名单公司失败: {CompanyName}", companyName);
            throw new DatabaseException($"添加黑名单公司失败: {companyName}", ex);
        }
    }

    /// <summary>
    /// 检查公司是否在黑名单中
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <param name="companyName">公司名称</param>
    /// <returns>是否在黑名单中</returns>
    public async Task<bool> IsCompanyInBlacklistAsync(long platformId, string companyName)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT EXISTS(
                    SELECT 1 FROM BlacklistCompanies 
                    WHERE PlatformId = @platformId AND CompanyName = @companyName
                )";
            command.Parameters.AddWithValue("@platformId", platformId);
            command.Parameters.AddWithValue("@companyName", companyName);

            var result = await command.ExecuteScalarAsync();
            return Convert.ToInt64(result) == 1;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "检查黑名单公司失败: {CompanyName}", companyName);
            throw new DatabaseException($"检查黑名单公司失败: {companyName}", ex);
        }
    }

    /// <summary>
    /// 获取黑名单公司列表
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <returns>公司名称列表</returns>
    public async Task<List<string>> GetBlacklistCompaniesAsync(long platformId)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT CompanyName FROM BlacklistCompanies 
                WHERE PlatformId = @platformId 
                ORDER BY AddedAt DESC";
            command.Parameters.AddWithValue("@platformId", platformId);

            var companies = new List<string>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                companies.Add(reader.GetString(0));
            }

            return companies;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取黑名单公司列表失败, 平台 ID: {PlatformId}", platformId);
            throw new DatabaseException($"获取黑名单公司列表失败, 平台 ID: {platformId}", ex);
        }
    }

    /// <summary>
    /// 批量添加黑名单公司
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <param name="companyNames">公司名称列表</param>
    public async Task AddBlacklistCompaniesBatchAsync(long platformId, IEnumerable<string> companyNames)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var transaction = connection.BeginTransaction();

            try
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = @"
                    INSERT OR IGNORE INTO BlacklistCompanies (PlatformId, CompanyName) 
                    VALUES (@platformId, @companyName)";

                var platformIdParam = command.Parameters.Add("@platformId", Microsoft.Data.Sqlite.SqliteType.Integer);
                var companyNameParam = command.Parameters.Add("@companyName", Microsoft.Data.Sqlite.SqliteType.Text);

                platformIdParam.Value = platformId;

                foreach (var companyName in companyNames)
                {
                    companyNameParam.Value = companyName;
                    await command.ExecuteNonQueryAsync();
                }

                transaction.Commit();
                _logger.LogInformation("批量添加黑名单公司成功, 数量: {Count}", companyNames.Count());
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "批量添加黑名单公司失败");
            throw new DatabaseException("批量添加黑名单公司失败", ex);
        }
    }

    #endregion

    #region 黑名单 HR 管理

    /// <summary>
    /// 添加黑名单 HR
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <param name="recruiterName">HR 名称</param>
    public async Task AddBlacklistRecruiterAsync(long platformId, string recruiterName)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                INSERT OR IGNORE INTO BlacklistRecruiters (PlatformId, RecruiterName) 
                VALUES (@platformId, @recruiterName)";
            command.Parameters.AddWithValue("@platformId", platformId);
            command.Parameters.AddWithValue("@recruiterName", recruiterName);

            await command.ExecuteNonQueryAsync();
            _logger.LogDebug("添加黑名单 HR: {RecruiterName}, 平台 ID: {PlatformId}", recruiterName, platformId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "添加黑名单 HR 失败: {RecruiterName}", recruiterName);
            throw new DatabaseException($"添加黑名单 HR 失败: {recruiterName}", ex);
        }
    }

    /// <summary>
    /// 检查 HR 是否在黑名单中
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <param name="recruiterName">HR 名称</param>
    /// <returns>是否在黑名单中</returns>
    public async Task<bool> IsRecruiterInBlacklistAsync(long platformId, string recruiterName)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT EXISTS(
                    SELECT 1 FROM BlacklistRecruiters 
                    WHERE PlatformId = @platformId AND RecruiterName = @recruiterName
                )";
            command.Parameters.AddWithValue("@platformId", platformId);
            command.Parameters.AddWithValue("@recruiterName", recruiterName);

            var result = await command.ExecuteScalarAsync();
            return Convert.ToInt64(result) == 1;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "检查黑名单 HR 失败: {RecruiterName}", recruiterName);
            throw new DatabaseException($"检查黑名单 HR 失败: {recruiterName}", ex);
        }
    }

    /// <summary>
    /// 获取黑名单 HR 列表
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <returns>HR 名称列表</returns>
    public async Task<List<string>> GetBlacklistRecruitersAsync(long platformId)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT RecruiterName FROM BlacklistRecruiters 
                WHERE PlatformId = @platformId 
                ORDER BY AddedAt DESC";
            command.Parameters.AddWithValue("@platformId", platformId);

            var recruiters = new List<string>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                recruiters.Add(reader.GetString(0));
            }

            return recruiters;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取黑名单 HR 列表失败, 平台 ID: {PlatformId}", platformId);
            throw new DatabaseException($"获取黑名单 HR 列表失败, 平台 ID: {platformId}", ex);
        }
    }

    #endregion

    #region 黑名单职位管理

    /// <summary>
    /// 添加黑名单职位
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <param name="jobUrl">职位 URL</param>
    public async Task AddBlacklistJobAsync(long platformId, string jobUrl)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                INSERT OR IGNORE INTO BlacklistJobs (PlatformId, JobUrl) 
                VALUES (@platformId, @jobUrl)";
            command.Parameters.AddWithValue("@platformId", platformId);
            command.Parameters.AddWithValue("@jobUrl", jobUrl);

            await command.ExecuteNonQueryAsync();
            _logger.LogDebug("添加黑名单职位: {JobUrl}, 平台 ID: {PlatformId}", jobUrl, platformId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "添加黑名单职位失败: {JobUrl}", jobUrl);
            throw new DatabaseException($"添加黑名单职位失败: {jobUrl}", ex);
        }
    }

    /// <summary>
    /// 检查职位是否在黑名单中
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <param name="jobUrl">职位 URL</param>
    /// <returns>是否在黑名单中</returns>
    public async Task<bool> IsJobInBlacklistAsync(long platformId, string jobUrl)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT EXISTS(
                    SELECT 1 FROM BlacklistJobs 
                    WHERE PlatformId = @platformId AND JobUrl = @jobUrl
                )";
            command.Parameters.AddWithValue("@platformId", platformId);
            command.Parameters.AddWithValue("@jobUrl", jobUrl);

            var result = await command.ExecuteScalarAsync();
            return Convert.ToInt64(result) == 1;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "检查黑名单职位失败: {JobUrl}", jobUrl);
            throw new DatabaseException($"检查黑名单职位失败: {jobUrl}", ex);
        }
    }

    /// <summary>
    /// 获取黑名单职位列表
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <returns>职位 URL 列表</returns>
    public async Task<List<string>> GetBlacklistJobsAsync(long platformId)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT JobUrl FROM BlacklistJobs 
                WHERE PlatformId = @platformId 
                ORDER BY AddedAt DESC";
            command.Parameters.AddWithValue("@platformId", platformId);

            var jobs = new List<string>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                jobs.Add(reader.GetString(0));
            }

            return jobs;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取黑名单职位列表失败, 平台 ID: {PlatformId}", platformId);
            throw new DatabaseException($"获取黑名单职位列表失败, 平台 ID: {platformId}", ex);
        }
    }

    #endregion

    #region 已投递职位管理

    /// <summary>
    /// 添加已投递职位
    /// </summary>
    /// <param name="entry">已投递职位记录</param>
    public async Task AddAppliedJobAsync(AppliedJobEntry entry)
    {
        try
        {
            using var connection = _context.CreateConnection();
            await connection.OpenAsync();

            using var command = connection.CreateCommand();

           
            command.CommandText = @"
        INSERT INTO AppliedJobs 
        (PlatformId, CompanyName, JobName, JobUrl, Salary, Location, RecruiterName) 
        VALUES (@platformId, @companyName, @jobName, @jobUrl, @salary, @location, @recruiterName)";

          
            command.Parameters.AddWithValue("@platformId", Convert.ToInt32(entry.PlatformId));

            command.Parameters.AddWithValue("@companyName", entry.CompanyName);
            command.Parameters.AddWithValue("@jobName", entry.JobName);
            command.Parameters.AddWithValue("@jobUrl", entry.JobUrl);
            command.Parameters.AddWithValue("@salary", entry.Salary ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("@location", entry.Location ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("@recruiterName", entry.RecruiterName ?? (object)DBNull.Value);

       
           

            var rowsAffected = await command.ExecuteNonQueryAsync();

            if (rowsAffected > 0)
            {
                _logger.LogInformation("成功添加/更新职位: {JobName} - {CompanyName}",
                    entry.JobName, entry.CompanyName);
            }
        }
   
        catch (Exception ex)
        {
            _logger.LogError(ex, "添加已投递职位失败: {JobUrl}", entry.JobUrl);
            throw new DatabaseException($"添加已投递职位失败: {entry.JobUrl}", ex);
        }
    }

    /// <summary>
    /// 检查职位是否已投递
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <param name="jobUrl">职位 URL</param>
    /// <returns>是否已投递</returns>
    public async Task<bool> IsJobAppliedAsync(long platformId, string jobUrl)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT EXISTS(
                    SELECT 1 FROM AppliedJobs 
                    WHERE PlatformId = @platformId AND JobUrl = @jobUrl
                )";
            command.Parameters.AddWithValue("@platformId", platformId);
            command.Parameters.AddWithValue("@jobUrl", jobUrl);

            var result = await command.ExecuteScalarAsync();
            return Convert.ToInt64(result) == 1;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "检查已投递职位失败: {JobUrl}", jobUrl);
            throw new DatabaseException($"检查已投递职位失败: {jobUrl}", ex);
        }
    }

    /// <summary>
    /// 检查职位是否已投递（通过公司名和职位名）
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <param name="companyName">公司名称</param>
    /// <param name="jobName">职位名称</param>
    /// <returns>是否已投递</returns>
    public async Task<bool> IsJobAppliedByNameAsync(long platformId, string companyName, string jobName)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT EXISTS(
                    SELECT 1 FROM AppliedJobs 
                    WHERE PlatformId = @platformId 
                    AND CompanyName = @companyName 
                    AND JobName = @jobName
                )";
            command.Parameters.AddWithValue("@platformId", platformId);
            command.Parameters.AddWithValue("@companyName", companyName);
            command.Parameters.AddWithValue("@jobName", jobName);

            var result = await command.ExecuteScalarAsync();
            return Convert.ToInt64(result) == 1;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "检查已投递职位失败: {CompanyName} - {JobName}", companyName, jobName);
            throw new DatabaseException($"检查已投递职位失败: {companyName} - {jobName}", ex);
        }
    }

    /// <summary>
    /// 获取已投递职位列表
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <returns>已投递职位列表</returns>
    public async Task<List<AppliedJobEntry>> GetAppliedJobsAsync(long platformId)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT Id, PlatformId, CompanyName, JobName, JobUrl, Salary, Location, RecruiterName, AppliedAt 
                FROM AppliedJobs 
                WHERE PlatformId = @platformId 
                ORDER BY AppliedAt DESC";
            command.Parameters.AddWithValue("@platformId", platformId);

            var jobs = new List<AppliedJobEntry>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                jobs.Add(new AppliedJobEntry
                {
                    Id = reader.GetInt64(0),
                    PlatformId = reader.GetInt64(1),
                    CompanyName = reader.GetString(2),
                    JobName = reader.GetString(3),
                    JobUrl = reader.GetString(4),
                    Salary = reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                    Location = reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
                    RecruiterName = reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                    AppliedAt = DateTime.Parse(reader.GetString(8))
                });
            }

            return jobs;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取已投递职位列表失败, 平台 ID: {PlatformId}", platformId);
            throw new DatabaseException($"获取已投递职位列表失败, 平台 ID: {platformId}", ex);
        }
    }

    /// <summary>
    /// 按时间范围查询已投递职位
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <param name="startDate">开始时间</param>
    /// <param name="endDate">结束时间</param>
    /// <returns>已投递职位列表</returns>
    public async Task<List<AppliedJobEntry>> GetAppliedJobsByDateRangeAsync(long platformId, DateTime startDate, DateTime endDate)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT Id, PlatformId, CompanyName, JobName, JobUrl, Salary, Location, RecruiterName, AppliedAt 
                FROM AppliedJobs 
                WHERE PlatformId = @platformId 
                AND AppliedAt >= @startDate 
                AND AppliedAt <= @endDate 
                ORDER BY AppliedAt DESC";
            
            command.Parameters.AddWithValue("@platformId", platformId);
            command.Parameters.AddWithValue("@startDate", startDate.ToString("yyyy-MM-dd HH:mm:ss"));
            command.Parameters.AddWithValue("@endDate", endDate.ToString("yyyy-MM-dd HH:mm:ss"));

            var jobs = new List<AppliedJobEntry>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                jobs.Add(new AppliedJobEntry
                {
                    Id = reader.GetInt64(0),
                    PlatformId = reader.GetInt64(1),
                    CompanyName = reader.GetString(2),
                    JobName = reader.GetString(3),
                    JobUrl = reader.GetString(4),
                    Salary = reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                    Location = reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
                    RecruiterName = reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                    AppliedAt = DateTime.Parse(reader.GetString(8))
                });
            }

            return jobs;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "按时间范围查询已投递职位失败, 平台 ID: {PlatformId}", platformId);
            throw new DatabaseException($"按时间范围查询已投递职位失败, 平台 ID: {platformId}", ex);
        }
    }

    /// <summary>
    /// 按公司名称查询已投递职位
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <param name="companyName">公司名称</param>
    /// <returns>已投递职位列表</returns>
    public async Task<List<AppliedJobEntry>> GetAppliedJobsByCompanyAsync(long platformId, string companyName)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT Id, PlatformId, CompanyName, JobName, JobUrl, Salary, Location, RecruiterName, AppliedAt 
                FROM AppliedJobs 
                WHERE PlatformId = @platformId 
                AND CompanyName = @companyName 
                ORDER BY AppliedAt DESC";
            
            command.Parameters.AddWithValue("@platformId", platformId);
            command.Parameters.AddWithValue("@companyName", companyName);

            var jobs = new List<AppliedJobEntry>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                jobs.Add(new AppliedJobEntry
                {
                    Id = reader.GetInt64(0),
                    PlatformId = reader.GetInt64(1),
                    CompanyName = reader.GetString(2),
                    JobName = reader.GetString(3),
                    JobUrl = reader.GetString(4),
                    Salary = reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                    Location = reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
                    RecruiterName = reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                    AppliedAt = DateTime.Parse(reader.GetString(8))
                });
            }

            return jobs;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "按公司名称查询已投递职位失败: {CompanyName}", companyName);
            throw new DatabaseException($"按公司名称查询已投递职位失败: {companyName}", ex);
        }
    }

    /// <summary>
    /// 批量添加已投递职位
    /// </summary>
    /// <param name="entries">已投递职位记录列表</param>
    public async Task AddAppliedJobsBatchAsync(IEnumerable<AppliedJobEntry> entries)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var transaction = connection.BeginTransaction();

            try
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = @"
                    INSERT OR IGNORE INTO AppliedJobs 
                    (PlatformId, CompanyName, JobName, JobUrl, Salary, Location, RecruiterName, AppliedAt) 
                    VALUES (@platformId, @companyName, @jobName, @jobUrl, @salary, @location, @recruiterName, @appliedAt)";

                var platformIdParam = command.Parameters.Add("@platformId", Microsoft.Data.Sqlite.SqliteType.Integer);
                var companyNameParam = command.Parameters.Add("@companyName", Microsoft.Data.Sqlite.SqliteType.Text);
                var jobNameParam = command.Parameters.Add("@jobName", Microsoft.Data.Sqlite.SqliteType.Text);
                var jobUrlParam = command.Parameters.Add("@jobUrl", Microsoft.Data.Sqlite.SqliteType.Text);
                var salaryParam = command.Parameters.Add("@salary", Microsoft.Data.Sqlite.SqliteType.Text);
                var locationParam = command.Parameters.Add("@location", Microsoft.Data.Sqlite.SqliteType.Text);
                var recruiterNameParam = command.Parameters.Add("@recruiterName", Microsoft.Data.Sqlite.SqliteType.Text);
                var appliedAtParam = command.Parameters.Add("@appliedAt", Microsoft.Data.Sqlite.SqliteType.Text);

                foreach (var entry in entries)
                {
                    platformIdParam.Value = entry.PlatformId;
                    companyNameParam.Value = entry.CompanyName;
                    jobNameParam.Value = entry.JobName;
                    jobUrlParam.Value = entry.JobUrl;
                    salaryParam.Value = entry.Salary ?? (object)DBNull.Value;
                    locationParam.Value = entry.Location ?? (object)DBNull.Value;
                    recruiterNameParam.Value = entry.RecruiterName ?? (object)DBNull.Value;
                    appliedAtParam.Value = entry.AppliedAt.ToString("yyyy-MM-dd HH:mm:ss");

                    await command.ExecuteNonQueryAsync();
                }

                transaction.Commit();
                _logger.LogInformation("批量添加已投递职位成功, 数量: {Count}", entries.Count());
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "批量添加已投递职位失败");
            throw new DatabaseException("批量添加已投递职位失败", ex);
        }
    }

    #endregion

    #region 已浏览不合适职位管理

    /// <summary>
    /// 添加已浏览不合适职位
    /// </summary>
    /// <param name="entry">已浏览职位记录</param>
    public async Task AddViewedJobAsync(ViewedJobEntry entry)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                INSERT OR IGNORE INTO ViewedJobs 
                (PlatformId, CompanyName, JobName, JobUrl, Reason, ViewedAt) 
                VALUES (@platformId, @companyName, @jobName, @jobUrl, @reason, @viewedAt)";
            
            command.Parameters.AddWithValue("@platformId", entry.PlatformId);
            command.Parameters.AddWithValue("@companyName", entry.CompanyName);
            command.Parameters.AddWithValue("@jobName", entry.JobName);
            command.Parameters.AddWithValue("@jobUrl", entry.JobUrl);
            command.Parameters.AddWithValue("@reason", entry.Reason ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("@viewedAt", entry.ViewedAt.ToString("yyyy-MM-dd HH:mm:ss"));

            await command.ExecuteNonQueryAsync();
            _logger.LogDebug("添加已浏览不合适职位: {JobName} - {CompanyName}", entry.JobName, entry.CompanyName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "添加已浏览不合适职位失败: {JobUrl}", entry.JobUrl);
            throw new DatabaseException($"添加已浏览不合适职位失败: {entry.JobUrl}", ex);
        }
    }

    /// <summary>
    /// 检查职位是否已浏览
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <param name="jobUrl">职位 URL</param>
    /// <returns>是否已浏览</returns>
    public async Task<bool> IsJobViewedAsync(long platformId, string jobUrl)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT EXISTS(
                    SELECT 1 FROM ViewedJobs 
                    WHERE PlatformId = @platformId AND JobUrl = @jobUrl
                )";
            command.Parameters.AddWithValue("@platformId", platformId);
            command.Parameters.AddWithValue("@jobUrl", jobUrl);

            var result = await command.ExecuteScalarAsync();
            return Convert.ToInt64(result) == 1;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "检查已浏览职位失败: {JobUrl}", jobUrl);
            throw new DatabaseException($"检查已浏览职位失败: {jobUrl}", ex);
        }
    }

    /// <summary>
    /// 检查职位是否已浏览不合适（通过公司名和职位名）
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <param name="companyName">公司名称</param>
    /// <param name="jobName">职位名称</param>
    /// <returns>是否已浏览</returns>
    public async Task<bool> IsJobViewedByNameAsync(long platformId, string companyName, string jobName)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT EXISTS(
                    SELECT 1 FROM ViewedJobs 
                    WHERE PlatformId = @platformId 
                    AND CompanyName = @companyName 
                    AND JobName = @jobName
                )";
            command.Parameters.AddWithValue("@platformId", platformId);
            command.Parameters.AddWithValue("@companyName", companyName);
            command.Parameters.AddWithValue("@jobName", jobName);

            var result = await command.ExecuteScalarAsync();
            return Convert.ToInt64(result) == 1;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "检查已浏览职位失败: {CompanyName} - {JobName}", companyName, jobName);
            throw new DatabaseException($"检查已浏览职位失败: {companyName} - {jobName}", ex);
        }
    }

    /// <summary>
    /// 获取已浏览不合适职位列表
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <returns>已浏览职位列表</returns>
    public async Task<List<ViewedJobEntry>> GetViewedJobsAsync(long platformId)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT Id, PlatformId, CompanyName, JobName, JobUrl, Reason, ViewedAt 
                FROM ViewedJobs 
                WHERE PlatformId = @platformId 
                ORDER BY ViewedAt DESC";
            command.Parameters.AddWithValue("@platformId", platformId);

            var jobs = new List<ViewedJobEntry>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                jobs.Add(new ViewedJobEntry
                {
                    Id = reader.GetInt64(0),
                    PlatformId = reader.GetInt64(1),
                    CompanyName = reader.GetString(2),
                    JobName = reader.GetString(3),
                    JobUrl = reader.GetString(4),
                    Reason = reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                    ViewedAt = DateTime.Parse(reader.GetString(6))
                });
            }

            return jobs;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取已浏览职位列表失败, 平台 ID: {PlatformId}", platformId);
            throw new DatabaseException($"获取已浏览职位列表失败, 平台 ID: {platformId}", ex);
        }
    }

    /// <summary>
    /// 删除已浏览不合适职位
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <param name="jobUrl">职位 URL</param>
    public async Task RemoveViewedJobAsync(long platformId, string jobUrl)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                DELETE FROM ViewedJobs 
                WHERE PlatformId = @platformId AND JobUrl = @jobUrl";
            command.Parameters.AddWithValue("@platformId", platformId);
            command.Parameters.AddWithValue("@jobUrl", jobUrl);

            await command.ExecuteNonQueryAsync();
            _logger.LogDebug("删除已浏览职位: {JobUrl}", jobUrl);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "删除已浏览职位失败: {JobUrl}", jobUrl);
            throw new DatabaseException($"删除已浏览职位失败: {jobUrl}", ex);
        }
    }

    #endregion

    #region 统计查询

    /// <summary>
    /// 获取统计信息
    /// </summary>
    /// <param name="platformId">平台 ID</param>
    /// <returns>统计信息字典</returns>
    public async Task<Dictionary<string, int>> GetStatisticsAsync(long platformId)
    {
        try
        {
            using var connection = _context.CreateConnection();
            var statistics = new Dictionary<string, int>();

            // 获取黑名单公司数量
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT COUNT(*) FROM BlacklistCompanies WHERE PlatformId = @platformId";
                command.Parameters.AddWithValue("@platformId", platformId);
                statistics["BlacklistCompanies"] = Convert.ToInt32(await command.ExecuteScalarAsync());
            }

            // 获取黑名单 HR 数量
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT COUNT(*) FROM BlacklistRecruiters WHERE PlatformId = @platformId";
                command.Parameters.AddWithValue("@platformId", platformId);
                statistics["BlacklistRecruiters"] = Convert.ToInt32(await command.ExecuteScalarAsync());
            }

            // 获取黑名单职位数量
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT COUNT(*) FROM BlacklistJobs WHERE PlatformId = @platformId";
                command.Parameters.AddWithValue("@platformId", platformId);
                statistics["BlacklistJobs"] = Convert.ToInt32(await command.ExecuteScalarAsync());
            }

            // 获取已投递职位数量
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT COUNT(*) FROM AppliedJobs WHERE PlatformId = @platformId";
                command.Parameters.AddWithValue("@platformId", platformId);
                statistics["AppliedJobs"] = Convert.ToInt32(await command.ExecuteScalarAsync());
            }

            // 获取已浏览不合适职位数量
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT COUNT(*) FROM ViewedJobs WHERE PlatformId = @platformId";
                command.Parameters.AddWithValue("@platformId", platformId);
                statistics["ViewedJobs"] = Convert.ToInt32(await command.ExecuteScalarAsync());
            }

            _logger.LogDebug("获取统计信息成功, 平台 ID: {PlatformId}", platformId);
            return statistics;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取统计信息失败, 平台 ID: {PlatformId}", platformId);
            throw new DatabaseException($"获取统计信息失败, 平台 ID: {platformId}", ex);
        }
    }

    #endregion





    #region 聊天消息管理

    /// <summary>
    /// 保存聊天消息
    /// </summary>
    /// <param name="json">消息的JSON数据</param>
    /// <returns>保存的消息ID</returns>
    public async Task<long> SaveChatMessageAsync(string json,long id)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
        INSERT OR REPLACE INTO ChatMessage (ID, JSON) 
        VALUES (@ID, @json);
        
        SELECT last_insert_rowid();
    ";

            command.Parameters.AddWithValue("@ID", id);
            command.Parameters.AddWithValue("@json", json);

            var result = await command.ExecuteScalarAsync();

            if (result == null || result == DBNull.Value)
            {
                throw new DatabaseException("保存聊天消息失败：无法获取消息ID");
            }

            var messageId = Convert.ToInt64(result);

            _logger.LogInformation("聊天消息保存成功，ID: {MessageId}", messageId);

            return messageId;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存聊天消息失败");
            throw new DatabaseException("保存聊天消息失败", ex);
        }
    }

    /// <summary>
    /// 根据ID获取聊天消息
    /// </summary>
    /// <param name="id">消息ID</param>
    /// <returns>聊天消息实体</returns>
    public async Task<HistoryChatMessage?> GetChatMessageAsync(long id)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT ID, JSON 
                FROM ChatMessage 
                WHERE ID = @id";

            command.Parameters.AddWithValue("@id", id);

            using var reader = await command.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                return new HistoryChatMessage
                {
                    ID = reader.GetInt64(0),
                    JSON = reader.GetString(1)
                };
            }

            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取聊天消息失败，ID: {MessageId}", id);
            throw new DatabaseException($"获取聊天消息失败: {id}", ex);
        }
    }

    /// <summary>
    /// 获取所有聊天消息
    /// </summary>
    /// <returns>聊天消息列表</returns>
    public async Task<List<HistoryChatMessage>> GetAllChatMessagesAsync()
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT ID, JSON 
                FROM ChatMessage 
                ORDER BY ID ASC";

            var messages = new List<HistoryChatMessage>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                messages.Add(new HistoryChatMessage
                {
                    ID = reader.GetInt64(0),
                    JSON = reader.GetString(1)
                });
            }

            return messages;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取聊天消息列表失败");
            throw new DatabaseException("获取聊天消息列表失败", ex);
        }
    }

    /// <summary>
    /// 删除聊天消息
    /// </summary>
    /// <param name="id">消息ID</param>
    /// <returns>删除结果</returns>
    public async Task<bool> DeleteChatMessageAsync(long id)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                DELETE FROM ChatMessage 
                WHERE ID = @id";

            command.Parameters.AddWithValue("@id", id);

            var rowsAffected = await command.ExecuteNonQueryAsync();
            var success = rowsAffected > 0;

            if (success)
            {
                _logger.LogInformation("聊天消息删除成功，ID: {MessageId}", id);
            }
            else
            {
                _logger.LogWarning("未找到ID为 {MessageId} 的聊天消息", id);
            }

            return success;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "删除聊天消息失败，ID: {MessageId}", id);
            throw new DatabaseException($"删除聊天消息失败: {id}", ex);
        }
    }

    /// <summary>
    /// 清空所有聊天消息
    /// </summary>
    /// <returns>删除的消息数量</returns>
    public async Task<int> ClearAllChatMessagesAsync()
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = "DELETE FROM ChatMessage";

            var rowsAffected = await command.ExecuteNonQueryAsync();

            _logger.LogInformation("清空聊天消息成功，删除数量: {Count}", rowsAffected);

            return rowsAffected;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "清空聊天消息失败");
            throw new DatabaseException("清空聊天消息失败", ex);
        }
    }

    /// <summary>
    /// 获取聊天消息总数
    /// </summary>
    /// <returns>消息总数</returns>
    public async Task<int> GetChatMessageCountAsync()
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var command = connection.CreateCommand();

            command.CommandText = "SELECT COUNT(*) FROM ChatMessage";

            var result = await command.ExecuteScalarAsync();
            return Convert.ToInt32(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取聊天消息总数失败");
            throw new DatabaseException("获取聊天消息总数失败", ex);
        }
    }

    /// <summary>
    /// 批量保存聊天消息
    /// </summary>
    /// <param name="jsonMessages">JSON消息列表</param>
    /// <returns>保存的消息ID列表</returns>
    public async Task<List<long>> SaveChatMessagesBatchAsync(IEnumerable<string> jsonMessages)
    {
        try
        {
            using var connection = _context.CreateConnection();
            using var transaction = connection.BeginTransaction();

            try
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = @"
                    INSERT INTO ChatMessage (JSON) 
                    VALUES (@json);
                    SELECT last_insert_rowid();";

                var jsonParam = command.Parameters.Add("@json", Microsoft.Data.Sqlite.SqliteType.Text);
                var messageIds = new List<long>();

                foreach (var json in jsonMessages)
                {
                    jsonParam.Value = json;
                    var result = await command.ExecuteScalarAsync();
                    messageIds.Add(Convert.ToInt64(result));
                }

                transaction.Commit();
                _logger.LogInformation("批量保存聊天消息成功，数量: {Count}", messageIds.Count);

                return messageIds;
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "批量保存聊天消息失败");
            throw new DatabaseException("批量保存聊天消息失败", ex);
        }
    }

    #endregion

  

    /// <summary>
    /// 释放资源
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;
        _logger.LogDebug("SQLiteRepository 已释放");
    }
}
