using System.ComponentModel;
using System.Text.Json.Serialization;
using static JobsManage.Enums.Job51Enums;

namespace JobsManage.Enums
{
    /// <summary>
    /// 智联招聘城市代码枚举
    /// </summary>
    public enum ZhilianCityCode
    {
        [Description("不限")]
        NULL = 0,
        
        [Description("北京")]
        BEIJING = 530,
        
        [Description("上海")]
        SHANGHAI = 538,
        
        [Description("广州")]
        GUANGZHOU = 763,
        
        [Description("深圳")]
        SHENZHEN = 765,
        
        [Description("武汉")]
        WUHAN = 736,
        
        [Description("成都")]
        CHENGDU = 801
    }

    /// <summary>
    /// 智联招聘枚举扩展方法
    /// </summary>
    public static class ZhilianEnumsExtensions
    {
        /// <summary>
        /// 根据城市名称获取枚举值
        /// </summary>
        /// <param name="cityName">城市名称</param>
        /// <returns>对应的枚举值</returns>
        public static string GetCityCodeByName(string cityName)
        {
            foreach (ZhilianCityCode cityCode in System.Enum.GetValues(typeof(ZhilianCityCode)))
            {
                var description = GetDescription(cityCode);
                if (description == cityName)
                {
                    return ((int)cityCode).ToString();
                }
            }
            return "0";
        }

        /// <summary>
        /// 获取枚举的描述信息
        /// </summary>
        /// <param name="value">枚举值</param>
        /// <returns>描述信息</returns>
        public static string GetDescription(this ZhilianCityCode value)
        {
            var field = value.GetType().GetField(value.ToString());
            var attribute = (DescriptionAttribute)System.Attribute.GetCustomAttribute(field, typeof(DescriptionAttribute));
            return attribute?.Description ?? value.ToString();
        }


       


        /// <summary>
        /// 获取枚举的整数值
        /// </summary>
        /// <param name="value">枚举值</param>
        /// <returns>整数值</returns>
        public static int GetCode(this ZhilianCityCode value)
        {
            return (int)value;
        }

        /// <summary>
        /// 根据整数值获取枚举
        /// </summary>
        /// <param name="code">整数值</param>
        /// <returns>对应的枚举值</returns>
        public static ZhilianCityCode GetCityCodeByCode(int code)
        {
            foreach (ZhilianCityCode cityCode in System.Enum.GetValues(typeof(ZhilianCityCode)))
            {
                if ((int)cityCode == code)
                {
                    return cityCode;
                }
            }
            return ZhilianCityCode.NULL;
        }

        /// <summary>
        /// 获取所有城市代码列表
        /// </summary>
        /// <returns>城市代码列表</returns>
        public static List<KeyValuePair<string, int>> GetAllCityCodes()
        {
            var result = new List<KeyValuePair<string, int>>();
            foreach (ZhilianCityCode cityCode in System.Enum.GetValues(typeof(ZhilianCityCode)))
            {
                if (cityCode != ZhilianCityCode.NULL)
                {
                    result.Add(new KeyValuePair<string, int>(GetDescription(cityCode), (int)cityCode));
                }
            }
            return result;
        }

        /// <summary>
        /// 获取城市名称列表
        /// </summary>
        /// <returns>城市名称列表</returns>
        public static List<string> GetAllCityNames()
        {
            var result = new List<string>();
            foreach (ZhilianCityCode cityCode in System.Enum.GetValues(typeof(ZhilianCityCode)))
            {
                if (cityCode != ZhilianCityCode.NULL)
                {
                    result.Add(GetDescription(cityCode));
                }
            }
            return result;
        }
    }
}
