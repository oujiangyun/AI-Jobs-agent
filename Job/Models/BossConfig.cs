using System.Text.Json.Serialization;

namespace JobsManage.Models;

public class BossConfig
{
    [JsonPropertyName("debugger")]
    public bool Debugger { get; set; } = false;

    [JsonPropertyName("sayHi")]
    public string SayHi { get; set; } = "您好,我有十多年工作经验,还有AI大模型、C#,Python,Golang的相关经验,希望应聘这个岗位,期待可以与您进一步沟通,谢谢！";

    [JsonPropertyName("keywords")]
    public List<string> Keywords { get; set; } = new List<string>();

    [JsonPropertyName("industry")]
    public List<string> Industry { get; set; } = new List<string>();

    [JsonPropertyName("cityCode")]
    public List<string> CityCode { get; set; } = new List<string>();

    [JsonPropertyName("cities")]
    public List<string> Cities { get; set; } = new List<string>();

    [JsonPropertyName("experience")]
    public List<string> Experience { get; set; } = new List<string>();

    [JsonPropertyName("jobType")]
    public string JobType { get; set; } = "不限";

    [JsonPropertyName("salary")]
    public string Salary { get; set; } = "15-30K";

    [JsonPropertyName("degree")]
    public List<string> Degree { get; set; } = new List<string> { "不限" };

    [JsonPropertyName("scale")]
    public List<string> Scale { get; set; } = new List<string> { "不限" };

    [JsonPropertyName("stage")]
    public List<string> Stage { get; set; } = new List<string> { "不限" };

    [JsonPropertyName("expectedSalary")]
    public List<int> ExpectedSalary { get; set; } = new List<int> { 12, 25 };

    [JsonPropertyName("waitTime")]
    public int WaitTime { get; set; } = 10;

    [JsonPropertyName("filterDeadHR")]
    public bool FilterDeadHR { get; set; } = true;

    [JsonPropertyName("enableAI")]
    public bool EnableAI { get; set; } = true;

    [JsonPropertyName("sendImgResume")]
    public bool SendImgResume { get; set; } = false;

    [JsonPropertyName("deadStatus")]
    public List<string> DeadStatus { get; set; } = new List<string> { "2周内活跃", "本月活跃", "2月内活跃", "半年前活跃" };

    [JsonPropertyName("customCityCode")]
    public Dictionary<string, string>? CustomCityCode { get; set; }
}
