using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace JobsManage.Models
{
    /// <summary>
    /// 聊天消息实体
    /// </summary>
    [Table("ChatMessage")]
    public class HistoryChatMessage
    {
        /// <summary>
        /// 主键ID
        /// </summary>
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long ID { get; set; }

        /// <summary>
        /// 消息的JSON数据
        /// </summary>
        [Required]
        public string JSON { get; set; } = string.Empty;
    }
}