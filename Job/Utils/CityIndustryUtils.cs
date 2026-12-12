using System.IO;
using System.Text.Json;

namespace JobsManage.Utils;

/// <summary>
/// 城市和行业代码工具类
/// </summary>
public static class CityIndustryUtils
{
    private static readonly Lazy<CityIndustryData> _data = new(LoadData);
    private const string DataFilePath = "city-industry-code.json";
    //private static readonly string DataFilePath;





    /// <summary>
    /// 初始化数据（可选调用，数据会在第一次使用时自动加载）
    /// </summary>
    public static void Initialize()
    {
        // 强制初始化数据
        var _ = _data.Value;
    }

    /// <summary>
    /// 根据城市名称获取城市代码
    /// </summary>
    /// <param name="cityName">城市名称</param>
    /// <returns>城市代码，如果未找到返回null</returns>
    public static int? GetCityCode(string cityName)
    {
        if (string.IsNullOrWhiteSpace(cityName))
            return null;

        var city = _data.Value.City?.FirstOrDefault(c =>
            c.Name.Equals(cityName.Trim(), StringComparison.OrdinalIgnoreCase) ||
            c.Name.Contains(cityName.Trim(), StringComparison.OrdinalIgnoreCase));

        return city?.Code;
    }

    /// <summary>
    /// 根据城市代码获取城市名称
    /// </summary>
    /// <param name="cityCode">城市代码</param>
    /// <returns>城市名称，如果未找到返回null</returns>
    public static string? GetCityName(int cityCode)
    {
        var city = _data.Value.City?.FirstOrDefault(c => c.Code == cityCode);
        return city?.Name;
    }

    /// <summary>
    /// 根据行业名称获取行业代码
    /// </summary>
    /// <param name="industryName">行业名称</param>
    /// <returns>行业代码，如果未找到返回null</returns>
    public static int? GetIndustryCode(string industryName)
    {
        if (string.IsNullOrWhiteSpace(industryName))
            return null;

        var industry = _data.Value.Industry?.FirstOrDefault(i =>
            i.Name.Equals(industryName.Trim(), StringComparison.OrdinalIgnoreCase) ||
            i.Name.Contains(industryName.Trim(), StringComparison.OrdinalIgnoreCase));

        return industry?.Code;
    }

    /// <summary>
    /// 根据行业代码获取行业名称
    /// </summary>
    /// <param name="industryCode">行业代码</param>
    /// <returns>行业名称，如果未找到返回null</returns>
    public static string? GetIndustryName(int industryCode)
    {
        var industry = _data.Value.Industry?.FirstOrDefault(i => i.Code == industryCode);
        return industry?.Name;
    }

    /// <summary>
    /// 获取所有城市列表
    /// </summary>
    /// <returns>城市列表</returns>
    public static List<CityIndustryItem>? GetCities()
    {
        return _data.Value.City?.ToList();
    }

    /// <summary>
    /// 获取所有行业列表
    /// </summary>
    /// <returns>行业列表</returns>
    public static List<CityIndustryItem>? GetIndustries()
    {
        return _data.Value.Industry?.ToList();
    }

    /// <summary>
    /// 根据城市名称列表获取城市代码列表
    /// </summary>
    /// <param name="cityNames">城市名称列表</param>
    /// <returns>城市代码列表</returns>
    public static List<int> GetCityCodes(List<string> cityNames)
    {
        var codes = new List<int>();

        foreach (var cityName in cityNames)
        {
            var code = GetCityCode(cityName);
            if (code.HasValue)
            {
                codes.Add(code.Value);
            }
        }

        return codes;
    }

    /// <summary>
    /// 根据行业名称列表获取行业代码列表
    /// </summary>
    /// <param name="industryNames">行业名称列表</param>
    /// <returns>行业代码列表</returns>
    public static List<int> GetIndustryCodes(List<string> industryNames)
    {
        var codes = new List<int>();

        foreach (var industryName in industryNames)
        {
            var code = GetIndustryCode(industryName);
            if (code.HasValue)
            {
                codes.Add(code.Value);
            }
        }

        return codes;
    }

    /// <summary>
    /// 验证城市名称是否有效
    /// </summary>
    /// <param name="cityName">城市名称</param>
    /// <returns>是否有效</returns>
    public static bool IsValidCity(string cityName)
    {
        return GetCityCode(cityName).HasValue;
    }

    /// <summary>
    /// 验证行业名称是否有效
    /// </summary>
    /// <param name="industryName">行业名称</param>
    /// <returns>是否有效</returns>
    public static bool IsValidIndustry(string industryName)
    {
        return GetIndustryCode(industryName).HasValue;
    }

    /// <summary>
    /// 验证城市代码是否有效
    /// </summary>
    /// <param name="cityCode">城市代码</param>
    /// <returns>是否有效</returns>
    public static bool IsValidCityCode(int cityCode)
    {
        return GetCityName(cityCode) != null;
    }

    /// <summary>
    /// 验证行业代码是否有效
    /// </summary>
    /// <param name="industryCode">行业代码</param>
    /// <returns>是否有效</returns>
    public static bool IsValidIndustryCode(int industryCode)
    {
        return GetIndustryName(industryCode) != null;
    }

    private static CityIndustryData LoadData()
    {
        try
        {
            // DataFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "city-industry-code.json");
            string FilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", DataFilePath);
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                var data = JsonSerializer.Deserialize<CityIndustryData>(json, options);
                return data ?? new CityIndustryData();
            }
            else
            {
                // 如果文件不存在，返回空数据
                return new CityIndustryData();
            }
        }
        catch (Exception ex)
        {
            // 如果加载失败，返回空数据并记录错误
            Console.WriteLine($"加载城市行业数据失败: {ex.Message}");
            return new CityIndustryData();
        }
    }
}

/// <summary>
/// 城市行业数据模型
/// </summary>
public class CityIndustryData
{
    public List<CityIndustryItem>? City { get; set; }
    public List<CityIndustryItem>? Industry { get; set; }
}

/// <summary>
/// 城市行业项模型
/// </summary>
public class CityIndustryItem
{
    public string Name { get; set; } = string.Empty;
    public int Code { get; set; }
}
