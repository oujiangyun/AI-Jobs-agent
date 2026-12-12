using JobsManage.Exceptions;
using JobsManage.Models;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace JobsManage.Data
{
    public class SimpleResumeRepository : IDisposable
    {
        private bool disposedValue;



        private readonly DatabaseContext _context;
        private readonly ILogger<SimpleResumeRepository> _logger;

        public SimpleResumeRepository(DatabaseContext context, ILogger<SimpleResumeRepository> logger)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }



        #region SimpleResume管理

        /// <summary>
        /// 保存简单简历内容
        /// </summary>
        /// <param name="content">简历内容</param>
        /// <returns>保存结果</returns>
        public async Task<string> SaveSimpleResumeAsync(string content)
        {
            try
            {
                using var connection = _context.CreateConnection();
                using var command = connection.CreateCommand();
                using var transaction = connection.BeginTransaction();
                command.Transaction = transaction;

                command.CommandText = @"
                DELETE FROM SimpleResume;
                INSERT INTO SimpleResume (Content) VALUES (@content);";

                command.Parameters.AddWithValue("@content", content ?? (object)DBNull.Value);
                await command.ExecuteNonQueryAsync();
                transaction.Commit();

                _logger.LogInformation("当前岗位匹配画像已更新");
                return "当前岗位匹配画像已更新";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "保存简单简历到数据库失败");
                throw new DatabaseException($"保存简单简历到数据库失败: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 获取简单简历内容
        /// </summary>
        /// <param name="id">简历ID（如果表没有主键，此参数可能无效）</param>
        /// <returns>简历内容</returns>
        public async Task<string?> GetSimpleResumeContentAsync(long? id = null)
        {
            try
            {
                using var connection = _context.CreateConnection();
                using var command = connection.CreateCommand();

                // 如果表没有主键，获取第一条记录
                command.CommandText = id.HasValue
                    ? "SELECT Content FROM SimpleResume WHERE rowid = @id"
                    : "SELECT Content FROM SimpleResume LIMIT 1";

                if (id.HasValue)
                {
                    command.Parameters.AddWithValue("@id", id.Value);
                }

                var result = await command.ExecuteScalarAsync();
                return result?.ToString();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "获取简单简历内容失败");
                throw new DatabaseException($"获取简单简历内容失败: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 获取所有简单简历内容
        /// </summary>
        /// <returns>简历内容列表</returns>
        public async Task<List<SimpleResume>> GetAllSimpleResumesAsync()
        {
            try
            {
                using var connection = _context.CreateConnection();
                using var command = connection.CreateCommand();

                command.CommandText = @"
                SELECT rowid, Content 
                FROM SimpleResume 
                ORDER BY rowid DESC";

                var resumes = new List<SimpleResume>();
                using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    resumes.Add(new SimpleResume
                    {
                        Content = reader.IsDBNull(1) ? string.Empty : reader.GetString(1)
                    });
                }

                return resumes;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "获取简单简历列表失败");
                throw new DatabaseException($"获取简单简历列表失败: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 更新简单简历内容
        /// </summary>
        /// <param name="id">简历ID（rowid）</param>
        /// <param name="content">新的简历内容</param>
        /// <returns>更新结果</returns>
        public async Task<string> UpdateSimpleResumeAsync(long id, string content)
        {
            try
            {
                using var connection = _context.CreateConnection();
                using var command = connection.CreateCommand();

                command.CommandText = @"
                UPDATE SimpleResume 
                SET Content = @content 
                WHERE rowid = @id";

                command.Parameters.AddWithValue("@content", content ?? (object)DBNull.Value);
                command.Parameters.AddWithValue("@id", id);

                var rowsAffected = await command.ExecuteNonQueryAsync();

                if (rowsAffected > 0)
                {
                    _logger.LogInformation("简单简历更新成功，ID: {ResumeId}", id);
                    return $"简单简历更新成功，ID: {id}";
                }
                else
                {
                    return $"未找到ID为 {id} 的简单简历";
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "更新简单简历失败，ID: {ResumeId}", id);
                throw new DatabaseException($"更新简单简历失败: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 删除简单简历
        /// </summary>
        /// <param name="id">简历ID（rowid）</param>
        /// <returns>删除结果</returns>
        public async Task<string> DeleteSimpleResumeAsync(long id)
        {
            try
            {
                using var connection = _context.CreateConnection();
                using var command = connection.CreateCommand();

                command.CommandText = "DELETE FROM SimpleResume WHERE rowid = @id";
                command.Parameters.AddWithValue("@id", id);

                var rowsAffected = await command.ExecuteNonQueryAsync();

                if (rowsAffected > 0)
                {
                    _logger.LogInformation("简单简历删除成功，ID: {ResumeId}", id);
                    return $"简单简历删除成功，ID: {id}";
                }
                else
                {
                    return $"未找到ID为 {id} 的简单简历";
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "删除简单简历失败，ID: {ResumeId}", id);
                throw new DatabaseException($"删除简单简历失败: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 清空所有简单简历
        /// </summary>
        /// <returns>删除的记录数</returns>
        public async Task<int> ClearAllSimpleResumesAsync()
        {
            try
            {
                using var connection = _context.CreateConnection();
                using var command = connection.CreateCommand();

                command.CommandText = "DELETE FROM SimpleResume";

                var rowsAffected = await command.ExecuteNonQueryAsync();
                _logger.LogInformation("清空简单简历成功，删除记录数: {Count}", rowsAffected);

                return rowsAffected;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "清空简单简历失败");
                throw new DatabaseException($"清空简单简历失败: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 获取简单简历数量
        /// </summary>
        /// <returns>简历数量</returns>
        public async Task<int> GetSimpleResumeCountAsync()
        {
            try
            {
                using var connection = _context.CreateConnection();
                using var command = connection.CreateCommand();

                command.CommandText = "SELECT COUNT(*) FROM SimpleResume";

                var result = await command.ExecuteScalarAsync();
                return Convert.ToInt32(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "获取简单简历数量失败");
                throw new DatabaseException($"获取简单简历数量失败: {ex.Message}", ex);
            }
        }

        #endregion




        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    // TODO: 释放托管状态(托管对象)
                }

                // TODO: 释放未托管的资源(未托管的对象)并重写终结器
                // TODO: 将大型字段设置为 null
                disposedValue = true;
            }
        }

        // // TODO: 仅当“Dispose(bool disposing)”拥有用于释放未托管资源的代码时才替代终结器
        // ~SimpleResumeRepository()
        // {
        //     // 不要更改此代码。请将清理代码放入“Dispose(bool disposing)”方法中
        //     Dispose(disposing: false);
        // }

        void IDisposable.Dispose()
        {
            // 不要更改此代码。请将清理代码放入“Dispose(bool disposing)”方法中
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }
    }
}
