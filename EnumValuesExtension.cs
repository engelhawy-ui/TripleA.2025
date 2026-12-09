// EnumValuesExtension.cs
using System;
using System.Linq;
using System.Windows.Markup;
using System.Collections.Generic; // لـ List
using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace SimpleAccountingAppNew
{
    public class EnumValuesExtension : MarkupExtension
    {
        // خاصية عامة مطلوبة لتحديد نوع الـ Enum الذي سيتم استخدامه
        public required Type EnumType { get; set; }

        // مُنشئ بدون بارامترات (مطلوب لبعض استخدامات XAML)
        public EnumValuesExtension()
        {
            // EnumType سيتم تعيينه لاحقًا عبر خاصية XAML أو يجب أن يكون مطلوبًا
        }

        // مُنشئ يستقبل نوع الـ Enum مباشرة (للاستخدام في الكود أو XAML إذا تم تحديده)
        public EnumValuesExtension(Type enumType) : this() // استدعاء المُنشئ الافتراضي
        {
            if (enumType == null || !enumType.IsEnum)
                throw new ArgumentException("Type must be an Enum.", nameof(enumType));
            EnumType = enumType; // تعيين القيمة للخاصية العامة
        }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            // التحقق من أن EnumType قد تم تعيينه وهو نوع Enum صالح
            if (EnumType == null || !EnumType.IsEnum)
            {
                throw new InvalidOperationException("EnumType property must be set to a valid Enum type.");
            }

            // الحصول على قيم الـ enum
            var values = Enum.GetValues(EnumType).Cast<object>();

            // إنشاء قائمة من الأزواج (القيمة، الاسم العربي)
            var displayValues = values.Select(v => new
            {
                Value = v,
                // الحصول على الاسم من Display attribute أو الاسم الافتراضي
                DisplayName = EnumType.GetField(v.ToString() ?? string.Empty)
                    ?.GetCustomAttribute<DisplayAttribute>()
                    ?.GetName() ?? v.ToString()
            }).ToList();

            // إرجاع القيم فقط (للعرض في ComboBox)
            return displayValues.Select(dv => dv.Value).ToList();
        }
    }
}
