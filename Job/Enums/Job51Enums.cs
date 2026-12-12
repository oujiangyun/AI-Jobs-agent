using System.ComponentModel;

namespace JobsManage.Enums;

/// <summary>
/// 前程无忧枚举类
/// </summary>
public static class Job51Enums
{
    /// <summary>
    /// 工作地区枚举
    /// </summary>
    public enum JobArea
    {
        [Description("不限")]
        NULL = 0,

        [Description("北京")]
        BEIJING = 010000,

        [Description("上海")]
        SHANGHAI = 020000,

        [Description("广州")]
        GUANGZHOU = 030200,

        [Description("深圳")]
        SHENZHEN = 040000,

        [Description("武汉")]
        WUHAN = 180200,

        [Description("成都")]
        CHENGDU = 090200
    }

    public static string GetJobAreaCodeString(JobArea area)
    {
        // 枚举值实际为 int，格式化为6位字符串，前面补0
        return ((int)area).ToString("D6");
    }
    /// <summary>
    /// 薪资范围枚举
    /// </summary>
    public enum Salary
    {
        [Description("不限")]
        NULL = 0,

        [Description("2千以下")]
        BELOW_2K = 1,

        [Description("2-3千")]
        FROM_2K_TO_3K = 2,

        [Description("3-4.5千")]
        FROM_3K_TO_4_5K = 3,

        [Description("4.5-6千")]
        FROM_4_5K_TO_6K = 4,

        [Description("6-8千")]
        FROM_6K_TO_8K = 5,

        [Description("0.8-1万")]
        FROM_8K_TO_10K = 6,

        [Description("1-1.5万")]
        FROM_10K_TO_15K = 7,

        [Description("1.5-2万")]
        FROM_15K_TO_20K = 8,

        [Description("2-3万")]
        FROM_20K_TO_30K = 9,

        [Description("3-4万")]
        FROM_30K_TO_40K = 10,

        [Description("4-5万")]
        FROM_40K_TO_50K = 11,

        [Description("5万以上")]
        ABOVE_50K = 12
    }

    /// <summary>
    /// 工作经验枚举
    /// </summary>
    public enum Experience
    {
        [Description("不限")]
        NULL = 0,

        [Description("无经验")]
        NO_EXPERIENCE = 1,

        [Description("1年以下")]
        LESS_THAN_ONE_YEAR = 2,

        [Description("1-3年")]
        ONE_TO_THREE_YEARS = 3,

        [Description("3-5年")]
        THREE_TO_FIVE_YEARS = 4,

        [Description("5-10年")]
        FIVE_TO_TEN_YEARS = 5,

        [Description("10年以上")]
        MORE_THAN_TEN_YEARS = 6
    }

    /// <summary>
    /// 学历要求枚举
    /// </summary>
    public enum Degree
    {
        [Description("不限")]
        NULL = 0,

        [Description("初中及以下")]
        BELOW_JUNIOR_HIGH_SCHOOL = 1,

        [Description("高中")]
        HIGH_SCHOOL = 2,

        [Description("中专/中技")]
        SECONDARY_VOCATIONAL = 3,

        [Description("大专")]
        JUNIOR_COLLEGE = 4,

        [Description("本科")]
        BACHELOR = 5,

        [Description("硕士")]
        MASTER = 6,

        [Description("博士")]
        DOCTOR = 7
    }

    /// <summary>
    /// 工作类型枚举
    /// </summary>
    public enum JobType
    {
        [Description("不限")]
        NULL = 0,

        [Description("全职")]
        FULL_TIME = 1,

        [Description("兼职")]
        PART_TIME = 2,

        [Description("实习")]
        INTERNSHIP = 3
    }

    /// <summary>
    /// 公司规模枚举
    /// </summary>
    public enum Scale
    {
        [Description("不限")]
        NULL = 0,

        [Description("0-20人")]
        ZERO_TO_TWENTY = 1,

        [Description("20-99人")]
        TWENTY_TO_NINETY_NINE = 2,

        [Description("100-499人")]
        ONE_HUNDRED_TO_FOUR_NINETY_NINE = 3,

        [Description("500-999人")]
        FIVE_HUNDRED_TO_NINE_NINETY_NINE = 4,

        [Description("1000-9999人")]
        ONE_THOUSAND_TO_NINE_NINE_NINE_NINE = 5,

        [Description("10000人以上")]
        TEN_THOUSAND_ABOVE = 6
    }

    /// <summary>
    /// 行业枚举
    /// </summary>
    public enum Industry
    {
        [Description("不限")]
        NULL = 0,

        [Description("互联网/电子商务")]
        INTERNET_ECOMMERCE = 1,

        [Description("计算机软件")]
        COMPUTER_SOFTWARE = 2,

        [Description("IT服务/系统集成")]
        IT_SERVICES = 3,

        [Description("通信/电信/网络设备")]
        TELECOMMUNICATIONS = 4,

        [Description("电子技术/半导体/集成电路")]
        ELECTRONICS = 5,

        [Description("金融/投资/证券")]
        FINANCE = 6,

        [Description("保险")]
        INSURANCE = 7,

        [Description("银行")]
        BANKING = 8,

        [Description("房地产/建筑/建材/工程")]
        REAL_ESTATE = 9,

        [Description("贸易/进出口")]
        TRADE = 10
    }


    /// <summary>
    /// 根据城市名称获取枚举值
    /// </summary>
    /// <param name="cityName">城市名称</param>
    /// <returns>对应的枚举值</returns>
    public static string GetCityCodeByName(string cityName)
    {
        foreach (JobArea cityCode in System.Enum.GetValues(typeof(JobArea)))
        {
            var description = GetDescription(cityCode);
            if (description == cityName)
            {

                return GetJobAreaCodeString(cityCode);

                // return cityCode;
            }
        }
        return "";
    }

    /// <summary>
    /// 获取枚举的描述信息
    /// </summary>
    /// <param name="value">枚举值</param>
    /// <returns>描述信息</returns>
    public static string GetDescription(this JobArea value)
    {
        var field = value.GetType().GetField(value.ToString());
        var attribute = (DescriptionAttribute)System.Attribute.GetCustomAttribute(field, typeof(DescriptionAttribute));
        return attribute?.Description ?? value.ToString();
    }

}
