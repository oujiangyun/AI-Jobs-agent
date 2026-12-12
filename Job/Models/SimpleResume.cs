using System.ComponentModel.DataAnnotations.Schema;

namespace JobsManage.Models
{
    /// <summary>
    /// 简历实体
    /// </summary>
    [Table("SimpleResume")]
    public class SimpleResume
    {
        /// <summary>
        /// 简历内容
        /// </summary>
        public string Content { get; set; } = string.Empty;
    }
}