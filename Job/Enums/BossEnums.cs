using System.ComponentModel;
using System.Runtime.Serialization;

namespace JobsManage.Enums;

/// <summary>
/// Boss直聘枚举类
/// </summary>
public static class BossEnums
{
    /// <summary>
    /// 工作经验枚举
    /// </summary>
    public enum Experience
    {
        [Description("不限")]
        NULL = 0,
        
        [Description("在校生")]
        STUDENT = 108,
        
        [Description("应届毕业生")]
        GRADUATE = 102,
        
        [Description("经验不限")]
        UNLIMITED = 101,
        
        [Description("1年以下")]
        LESS_THAN_ONE_YEAR = 103,
        
        [Description("1-3年")]
        ONE_TO_THREE_YEARS = 104,
        
        [Description("3-5年")]
        THREE_TO_FIVE_YEARS = 105,
        
        [Description("5-10年")]
        FIVE_TO_TEN_YEARS = 106,
        
        [Description("10年以上")]
        MORE_THAN_TEN_YEARS = 107
    }

    /// <summary>
    /// 城市代码枚举
    /// </summary>
    public enum CityCode
    {
        [Description("不限")]
        NULL = 0,
        
        [Description("全国")]
        ALL = 100010000
    }

    /// <summary>
    /// 工作类型枚举
    /// </summary>
    public enum JobType
    {
        [Description("不限")]
        NULL = 0,
        
        [Description("全职")]
        FULL_TIME = 1901,
        
        [Description("兼职")]
        PART_TIME = 1903
    }

    /// <summary>
    /// 薪资范围枚举
    /// </summary>
    public enum Salary
    {
        [Description("不限")]
        NULL = 0,
        
        [Description("3K以下")]
        BELOW_3K = 402,
        
        [Description("3-5K")]
        FROM_3K_TO_5K = 403,
        
        [Description("5-10K")]
        FROM_5K_TO_10K = 404,
        
        [Description("10-20K")]
        FROM_10K_TO_20K = 405,
        
        [Description("20-50K")]
        FROM_20K_TO_50K = 406,
        
        [Description("50K以上")]
        ABOVE_50K = 407
    }

    /// <summary>
    /// 学历要求枚举
    /// </summary>
    public enum Degree
    {
        [Description("不限")]
        NULL = 0,
        
        [Description("初中及以下")]
        BELOW_JUNIOR_HIGH_SCHOOL = 209,
        
        [Description("中专/中技")]
        SECONDARY_VOCATIONAL = 208,
        
        [Description("高中")]
        HIGH_SCHOOL = 206,
        
        [Description("大专")]
        JUNIOR_COLLEGE = 202,
        
        [Description("本科")]
        BACHELOR = 203,
        
        [Description("硕士")]
        MASTER = 204,
        
        [Description("博士")]
        DOCTOR = 205
    }

    /// <summary>
    /// 公司规模枚举
    /// </summary>
    public enum Scale
    {
        [Description("不限")]
        NULL = 0,
        
        [Description("0-20人")]
        ZERO_TO_TWENTY = 301,
        
        [Description("20-99人")]
        TWENTY_TO_NINETY_NINE = 302,
        
        [Description("100-499人")]
        ONE_HUNDRED_TO_FOUR_NINETY_NINE = 303,
        
        [Description("500-999人")]
        FIVE_HUNDRED_TO_NINE_NINETY_NINE = 304,
        
        [Description("1000-9999人")]
        ONE_THOUSAND_TO_NINE_NINE_NINE_NINE = 305,
        
        [Description("10000人以上")]
        TEN_THOUSAND_ABOVE = 306
    }

    /// <summary>
    /// 融资阶段枚举
    /// </summary>
    public enum Financing
    {
        [Description("不限")]
        NULL = 0,
        
        [Description("未融资")]
        UNFUNDED = 801,
        
        [Description("天使轮")]
        ANGEL_ROUND = 802,
        
        [Description("A轮")]
        A_ROUND = 803,
        
        [Description("B轮")]
        B_ROUND = 804,
        
        [Description("C轮")]
        C_ROUND = 805,
        
        [Description("D轮及以上")]
        D_AND_ABOVE = 806,
        
        [Description("已上市")]
        LISTED = 807,
        
        [Description("不需要融资")]
        NO_NEED = 808
    }

    /// <summary>
    /// 行业枚举
    /// </summary>
    public enum Industry
    {
        [Description("不限")]
        NULL = 0,
        
        [Description("互联网")]
        INTERNET = 100020,
        
        [Description("计算机软件")]
        COMPUTER_SOFTWARE = 100021,
        
        [Description("云计算")]
        CLOUD_COMPUTING = 100029
    }

}
