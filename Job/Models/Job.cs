using JobsManage.Utils;
using System.Text.Json.Serialization;

namespace JobsManage.Models;


public class Job
{
    /// <summary>
    /// 岗位链接
    /// </summary>
    public string Href { get; set; } = string.Empty;

    /// <summary>
    /// 岗位名称
    /// </summary>
    public string JobName { get; set; } = string.Empty;

    /// <summary>
    /// 岗位地区
    /// </summary>
    public string JobArea { get; set; } = string.Empty;

    /// <summary>
    /// 岗位信息
    /// </summary>
    public string JobInfo { get; set; } = string.Empty;

    /// <summary>
    /// 岗位薪水
    /// </summary>
    public string Salary { get; set; } = string.Empty;

    /// <summary>
    /// 公司标签
    /// </summary>
    public string CompanyTag { get; set; } = string.Empty;

    /// <summary>
    /// HR名称
    /// </summary>
    public string Recruiter { get; set; } = string.Empty;

    /// <summary>
    /// 公司名字
    /// </summary>
    public string CompanyName { get; set; } = string.Empty;

    /// <summary>
    /// 公司信息
    /// </summary>
    public string CompanyInfo { get; set; } = string.Empty;

    /// <summary>
    /// HR活跃状态
    /// </summary>
    public string RecruiterActive { get; set; } = string.Empty;

    public override string ToString()
    {
        return $"【{CompanyName}, {JobName}, {JobArea}, {Salary}, {CompanyTag}, {Recruiter}】";
    }


}

public enum JobMatchStatus
{
    Matched,
    NotMatched,
    NeedsReview,
    MissingJobDescription,
    MissingResumeProfile,
    ModelUnavailable,
    ModelConfigurationError,
    InvalidModelResponse,
    InternalError
}

public sealed record JobMatchResult(JobMatchStatus Status, string Reason, string Greeting = "", int? ErrorCode = null)
{
    public int? FitLevel { get; init; }
    public bool StopsBatch => Status is JobMatchStatus.MissingResumeProfile
        or JobMatchStatus.ModelUnavailable or JobMatchStatus.ModelConfigurationError
        or JobMatchStatus.InvalidModelResponse or JobMatchStatus.InternalError;
}

public class AIRequest
{
    [JsonPropertyName("model")]
    public string Model { get; set; } = "deepseek-chat";

    [JsonPropertyName("messages")]
    public List<AIMessage> Messages { get; set; } = new();

    [JsonPropertyName("temperature")]
    public double Temperature { get; set; } = 0.7;

    [JsonPropertyName("max_tokens")]
    public int MaxTokens { get; set; } = 1000;

    [JsonPropertyName("stream")]
    public bool Stream { get; set; } = false;
}

public class AIMessage
{
    [JsonPropertyName("role")]
    public string Role { get; set; } = "user";

    [JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;

    public AIMessage() { }

    public AIMessage(string role, string content)
    {
        Role = role;
        Content = content;
    }
}

public class AIResponse
{
    public string Id { get; set; } = string.Empty;
    public string Object { get; set; } = string.Empty;
    public long Created { get; set; }
    public string Model { get; set; } = string.Empty;
    public List<Choice> Choices { get; set; } = new();
    public Usage Usage { get; set; } = new();
}

public class Choice
{
    public int Index { get; set; }
    public AIMessage Message { get; set; } = new();
    public object? Logprobs { get; set; }
    public string FinishReason { get; set; } = string.Empty;
}

public class Usage
{
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int TotalTokens { get; set; }
}
