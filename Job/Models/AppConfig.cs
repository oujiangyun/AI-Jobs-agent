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
    [JsonPropertyName("BaseUrl")]
    public string? BaseUrl { get; set; }

    [JsonPropertyName("ApiKey")]
    public string? ApiKey { get; set; }

    [JsonPropertyName("Model")]
    public string? Model { get; set; }

    [JsonPropertyName("Introduce")]
    public string Introduce { get; set; } = string.Empty;

    [JsonPropertyName("Prompt")]
    public string Prompt { get; set; } 
}

public class BotConfig
{
    [JsonPropertyName("isSend")]
    public bool IsSend { get; set; } = true;
}
