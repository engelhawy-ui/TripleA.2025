using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.Parties
{
    /// <summary>
    /// تطبيع معرّفات الطرف والتحقق من صيغتها (هاتف/رقم قومي/رقم ضريبي)
    /// حتى تُقارن القيم بصيغة واحدة مهما اختلفت كتابتها: مسافات وشرطات،
    /// كود دولة ‎+20‎، أو أرقام عربية مشرقية (٠١٢٣). منطق نقي BCL فقط.
    /// </summary>
    public static class PartyIdentifiers
    {
        /// <summary>تحويل الأرقام العربية المشرقية والمشرقية الممتدة إلى لاتينية.</summary>
        public static string ToLatinDigits(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;
            var builder = new StringBuilder(value.Length);
            foreach (var ch in value)
            {
                if (ch >= '٠' && ch <= '٩')
                    builder.Append((char)('0' + (ch - '٠')));
                else if (ch >= '۰' && ch <= '۹')
                    builder.Append((char)('0' + (ch - '۰')));
                else
                    builder.Append(ch);
            }
            return builder.ToString();
        }

        /// <summary>الأرقام اللاتينية فقط من أي نص؛ فارغ إن لا أرقام.</summary>
        public static string DigitsOnly(string? value)
        {
            var latin = ToLatinDigits(value);
            var builder = new StringBuilder(latin.Length);
            foreach (var ch in latin)
            {
                if (ch >= '0' && ch <= '9')
                    builder.Append(ch);
            }
            return builder.ToString();
        }

        /// <summary>
        /// تطبيع هاتف مصري إلى الصيغة المحلية (يبدأ بصفر): يقبل ‎+20‎
        /// و‎0020‎ وكود الدولة دون صفر ومسافات وشرطات وأقواسًا.
        /// يعيد null إن لا أرقام أصلًا. لا يتحقق من الصلاحية — انظر
        /// <see cref="IsValidEgyptianMobile"/>.
        /// </summary>
        public static string? NormalizePhone(string? value)
        {
            var digits = DigitsOnly(value);
            if (digits.Length == 0)
                return null;
            if (digits.StartsWith("0020", StringComparison.Ordinal))
                digits = "0" + digits.Substring(4);
            else if (digits.StartsWith("20", StringComparison.Ordinal)
                     && digits.Length == 12)
                digits = "0" + digits.Substring(2);
            else if (digits.Length == 10 && digits[0] == '1')
                digits = "0" + digits;
            return digits;
        }

        /// <summary>محمول مصري صالح الصيغة: 11 رقمًا، 01 ثم 0/1/2/5.</summary>
        public static bool IsValidEgyptianMobile(string? normalizedPhone)
        {
            if (normalizedPhone == null || normalizedPhone.Length != 11)
                return false;
            if (normalizedPhone[0] != '0' || normalizedPhone[1] != '1')
                return false;
            var third = normalizedPhone[2];
            if (third != '0' && third != '1' && third != '2' && third != '5')
                return false;
            foreach (var ch in normalizedPhone)
            {
                if (ch < '0' || ch > '9')
                    return false;
            }
            return true;
        }

        /// <summary>تطبيع الرقم القومي إلى أرقامه فقط؛ null إن لا أرقام.</summary>
        public static string? NormalizeNationalId(string? value)
        {
            var digits = DigitsOnly(value);
            return digits.Length == 0 ? null : digits;
        }

        /// <summary>
        /// صيغة الرقم القومي المصري: 14 رقمًا يبدأ بـ2 (مواليد 1900)
        /// أو 3 (مواليد 2000). لا فحص لرقم التحقق الأخير — خوارزميته
        /// غير منشورة رسميًا، ورفض رقم حقيقي أخطر من قبول صيغة سليمة.
        /// </summary>
        public static bool IsValidNationalId(string? normalizedNationalId)
        {
            if (normalizedNationalId == null
                || normalizedNationalId.Length != 14)
                return false;
            if (normalizedNationalId[0] != '2'
                && normalizedNationalId[0] != '3')
                return false;
            foreach (var ch in normalizedNationalId)
            {
                if (ch < '0' || ch > '9')
                    return false;
            }
            return true;
        }

        /// <summary>تطبيع الرقم الضريبي إلى أرقامه فقط؛ null إن لا أرقام.</summary>
        public static string? NormalizeTaxNumber(string? value)
        {
            var digits = DigitsOnly(value);
            return digits.Length == 0 ? null : digits;
        }

        /// <summary>صيغة رقم التسجيل الضريبي المصري: 9 أرقام.</summary>
        public static bool IsValidTaxNumber(string? normalizedTaxNumber)
        {
            if (normalizedTaxNumber == null
                || normalizedTaxNumber.Length != 9)
                return false;
            foreach (var ch in normalizedTaxNumber)
            {
                if (ch < '0' || ch > '9')
                    return false;
            }
            return true;
        }

        /// <summary>تطبيع البريد للمقارنة: قصّ الطرفين وأحرف صغيرة.</summary>
        public static string? NormalizeEmail(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            return value.Trim().ToLowerInvariant();
        }

        /// <summary>
        /// قيمة حشو لا تصلح دليل تكرار: أرقامها مكررة من رقم أو رقمين
        /// فقط (مثل 01000000000) — تُكتب مؤقتًا عند غياب الرقم الحقيقي،
        /// ومطابقتها بين طرفين لا تعني أنهما شخص واحد.
        /// </summary>
        public static bool IsPlaceholder(string? normalizedValue)
        {
            if (string.IsNullOrEmpty(normalizedValue))
                return true;
            var seen = new bool[10];
            var distinct = 0;
            foreach (var ch in normalizedValue)
            {
                if (ch < '0' || ch > '9')
                    continue;
                if (!seen[ch - '0'])
                {
                    seen[ch - '0'] = true;
                    distinct++;
                }
            }
            return distinct <= 2;
        }

        /// <summary>
        /// إخفاء معرّف حساس للعرض في تقارير التكرار: أول 3 أرقام وآخر
        /// رقمين فقط، فلا يتسرب الرقم القومي كاملًا في شاشة أو سجل.
        /// </summary>
        public static string Mask(string? normalizedValue)
        {
            if (string.IsNullOrEmpty(normalizedValue)
                || normalizedValue.Length <= 5)
                return "***";
            return normalizedValue.Substring(0, 3) + "***"
                + normalizedValue.Substring(normalizedValue.Length - 2);
        }
    }
}
