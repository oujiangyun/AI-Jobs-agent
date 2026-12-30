using System.Text.Json.Serialization;

namespace JobsManage.Models;

public class AppConfig
{
    [JsonPropertyName("Boss")]
    public BossConfig Boss { get; set; } = new();

    [JsonPropertyName("Job51")]
    public Job51Config Job51 { get; set; } = new();

    [JsonPropertyName("lagou")]
    public LagouConfig Lagou { get; set; } = new();

    [JsonPropertyName("liepin")]
    public LiepinConfig Liepin { get; set; } = new();

    [JsonPropertyName("Zhilian")]
    public ZhilianConfig Zhilian { get; set; } = new();

    [JsonPropertyName("AI")]
    public AIConfig AI { get; set; } = new();

    [JsonPropertyName("bot")]
    public BotConfig Bot { get; set; } = new();
    [JsonPropertyName("filterKeywords")]
    public List<string> FilterKeywords { get; set; } = new List<string>();

}

public class Job51Config
{
    // 附件设置由数据库提供，空白时由用户手选。
    [JsonIgnore]
    public string PreferredAttachmentName { get; set; } = "";

    // 旧版 appsettings.json 仍可读取，保存时不再写回附件名称。
    [JsonPropertyName("PreferredAttachmentName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyPreferredAttachmentName
    {
        get => null;
        set => PreferredAttachmentName = value ?? "";
    }

    [JsonPropertyName("JobArea")]
    public string JobArea { get; set; }

    [JsonPropertyName("Keywords")]
    public List<string> Keywords { get; set; } = new List<string> { };

    [JsonPropertyName("Salary")]
    public List<string> Salary { get; set; } = new List<string> { "不限" };
}

public class LagouConfig
{
    [JsonPropertyName("keywords")]
    public List<string> Keywords { get; set; } = new List<string> { "AI工程师", "Java", "Golang", "Python" };

    [JsonPropertyName("cityCode")]
    public string CityCode { get; set; } = "上海";

    [JsonPropertyName("salary")]
    public string Salary { get; set; } = "不限";

    [JsonPropertyName("scale")]
    public List<string> Scale { get; set; } = new List<string> { "不限" };

    [JsonPropertyName("gj")]
    public string Gj { get; set; } = "在校/应届,3年及以下";
}

public class LiepinConfig
{
    [JsonPropertyName("cityCode")]
    public string CityCode { get; set; } = "上海";

    [JsonPropertyName("keywords")]
    public List<string> Keywords { get; set; } = new List<string> { "Java", "Python", "Golang", "大模型" };

    [JsonPropertyName("salary")]
    public string Salary { get; set; } = "15$30";

    [JsonPropertyName("pubTime")]
    public string PubTime { get; set; } = "30";
}

public class ZhilianConfig
{
    [JsonPropertyName("cityCode")]
    public string CityCode { get; set; } = "广州";

    [JsonPropertyName("salary")]
    public string Salary { get; set; } = "10000,35000";

    [JsonPropertyName("keywords")]
    public List<string> Keywords { get; set; } = new List<string>();


    //[JsonPropertyName("experience")]
    //public string Experience { get; set; }="0510";



}

public class AIConfig
{
    [JsonIgnore]
    public string? BaseUrl { get; set; }

    // 兼容读取旧配置，保存时只写入数据库。
    [JsonPropertyName("BaseUrl")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyBaseUrl
    {
        get => null;
        set => BaseUrl = value;
    }

    [JsonIgnore]
    public string? ApiKey { get; set; }

    [JsonIgnore]
    public string? Model { get; set; }

    // 兼容读取旧配置，保存时只写入数据库。
    [JsonPropertyName("Model")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyModel
    {
        get => null;
        set => Model = value;
    }

    [JsonPropertyName("Introduce")]
    public string Introduce { get; set; } = "我熟练使用 C# / Python / Golang 进行全栈开发，当前主攻 AI 应用落地；17 年电商 SaaS 背景，擅长C#、 Python Flask、Golang Gin、.NET8 后端及 React / Vue 前端。数据库层面熟练使用 MySQL、PostgreSQL、Redis，并掌握 C# ORM（EF Core / SqlSugar）Docker 容器化与 Hangfire 定时队列。近期方向：LLM Agent（LangChain + RAG）开发与部署。同时拥有 Telegram Bot以及小程序开发经验，可独立承担远程全栈 AI 产品迭代,但是英语、粤语是我的弱项";

    [JsonPropertyName("Prompt")]
    public string Prompt { get; set; } 
}

public class BotConfig
{
    [JsonPropertyName("isSend")]
    public bool IsSend { get; set; } = true;
}
