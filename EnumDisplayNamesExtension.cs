// EnumDisplayNamesExtension.cs
using System;
using System.Linq;
using System.Windows.Markup;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Extension لعرض الأسماء العربية من Display attribute في Enum في ComboBox
    /// </summary>
    public class EnumDisplayNamesExtension : MarkupExtension
    {
        public required Type EnumType { get; set; }

        public EnumDisplayNamesExtension()
        {
        }

        public EnumDisplayNamesExtension(Type enumType) : this()
        {
            if (enumType == null || !enumType.IsEnum)
                throw new ArgumentException("Type must be an Enum.", nameof(enumType));
            EnumType = enumType;
        }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            if (EnumType == null || !EnumType.IsEnum)
            {
                throw new InvalidOperationException("EnumType property must be set to a valid Enum type.");
            }

            // الحصول على قيم الـ enum مع أسمائها العربية
            var values = Enum.GetValues(EnumType).Cast<object>();

            // إنشاء قائمة من الأسماء العربية
            var displayNames = values.Select(v =>
            {
                var field = EnumType.GetField(v.ToString() ?? string.Empty);
                var displayAttribute = field?.GetCustomAttribute<DisplayAttribute>();
                return displayAttribute?.GetName() ?? v.ToString();
            }).ToList();

            return displayNames;
        }
    }
}
