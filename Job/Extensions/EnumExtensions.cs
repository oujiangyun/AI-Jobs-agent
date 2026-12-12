using System.ComponentModel;

namespace JobsManage.Extensions;

/// <summary>
/// 枚举扩展方法
/// </summary>
public static class EnumExtensions
{
        /// <summary>
        /// 获取枚举的描述信息
        /// </summary>
        public static string GetDescription(this Enum value)
        {
            var field = value.GetType().GetField(value.ToString());
            if (field == null)
                return value.ToString();
                
            var attribute = Attribute.GetCustomAttribute(field, typeof(DescriptionAttribute)) as DescriptionAttribute;
            return attribute?.Description ?? value.ToString();
        }

    /// <summary>
    /// 根据描述获取枚举值
    /// </summary>
    public static T? GetEnumByDescription<T>(string description) where T : struct, Enum
    {
        foreach (T enumValue in Enum.GetValues(typeof(T)))
        {
            if (enumValue.GetDescription() == description)
            {
                return enumValue;
            }
        }
        return null;
    }

    /// <summary>
    /// 根据代码值获取枚举值
    /// </summary>
    public static T? GetEnumByCode<T>(int code) where T : struct, Enum
    {
        foreach (T enumValue in Enum.GetValues(typeof(T)))
        {
            if (Convert.ToInt32(enumValue) == code)
            {
                return enumValue;
            }
        }
        return null;
    }
}
