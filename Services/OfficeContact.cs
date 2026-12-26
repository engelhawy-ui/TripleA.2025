using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>سطر تواصل واحد جاهز للعرض والنسخ.</summary>
    public sealed record OfficeContactEntry(string Label, string Value);

    /// <summary>
    /// بيانات تواصل المكتب كما هي مضبوطة في الإعدادات فعلًا —
    /// لا قيمة مخترعة: الحقل الفارغ لا يظهر، والعنوان الافتراضي
    /// غير المضبوط («Default Address») لا يظهر. بريد الدعم
    /// الثابت للبرنامج يظهر فقط إن لم يُضبط بريد مكتب، حتى
    /// يبقى للإبلاغ عن مشكلة عنوان دائمًا.
    /// </summary>
    public static class OfficeContact
    {
        /// <summary>بريد دعم البرنامج (كان مكتوبًا في الشاشات).</summary>
        public const string SupportEmail = "eng.elhawy@gmail.com";

        public static IReadOnlyList<OfficeContactEntry> Entries(
            string? companyName, string? address, string? phone,
            string? email, string? whatsApp, string? website)
        {
            var entries = new List<OfficeContactEntry>();
            Add(entries, "المكتب", companyName);
            if (!string.Equals(address?.Trim(), "Default Address",
                    StringComparison.OrdinalIgnoreCase))
                Add(entries, "العنوان", address);
            Add(entries, "الهاتف", phone);
            Add(entries, "واتساب", whatsApp);
            if (!string.IsNullOrWhiteSpace(email))
                Add(entries, "البريد الإلكتروني", email);
            else
                entries.Add(new OfficeContactEntry(
                    "بريد الدعم والإبلاغ", SupportEmail));
            Add(entries, "الموقع", website);
            return entries;
        }

        private static void Add(
            List<OfficeContactEntry> entries, string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                entries.Add(new OfficeContactEntry(label, value.Trim()));
        }

        /// <summary>البريد الذي يفتحه زر الإبلاغ: بريد المكتب أو الدعم.</summary>
        public static string ReportEmail(string? officeEmail) =>
            string.IsNullOrWhiteSpace(officeEmail)
                ? SupportEmail
                : officeEmail.Trim();

        /// <summary>
        /// رقم واتساب دوليًا بلا رموز لرابط wa.me: الرقم المصري
        /// المحلي (يبدأ بصفر) يسبقه كود مصر، والدولي كما هو.
        /// null إن لم يبقَ رقم صالح.
        /// </summary>
        public static string? WhatsAppNumber(string? whatsApp)
        {
            if (string.IsNullOrWhiteSpace(whatsApp))
                return null;
            string digits = new(whatsApp.Where(char.IsDigit).ToArray());
            if (digits.StartsWith("00", StringComparison.Ordinal))
                digits = digits[2..];
            if (digits.StartsWith("0", StringComparison.Ordinal))
                digits = "20" + digits[1..];
            return digits.Length is >= 10 and <= 15 ? digits : null;
        }

        public static string? WhatsAppUrl(string? whatsApp)
        {
            string? number = WhatsAppNumber(whatsApp);
            return number == null ? null : "https://wa.me/" + number;
        }

        /// <summary>رابط موقع صالح للفتح، أو null إن لم يُضبط.</summary>
        public static string? WebsiteUrl(string? website)
        {
            if (string.IsNullOrWhiteSpace(website))
                return null;
            string url = website.Trim();
            if (!url.Contains("://", StringComparison.Ordinal))
                url = "https://" + url;
            return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
                && (uri.Scheme == Uri.UriSchemeHttp
                    || uri.Scheme == Uri.UriSchemeHttps)
                ? uri.ToString()
                : null;
        }

        /// <summary>
        /// رابط بريد الإبلاغ بموضوع يحمل إصدار البرنامج، حتى
        /// يعرف المستلم النسخة من أول سطر.
        /// </summary>
        public static string ReportMailtoUrl(string? officeEmail)
        {
            string subject = Uri.EscapeDataString(
                $"بلاغ عن مشكلة في TRIPLE.A {AppVersion.Display}");
            return $"mailto:{ReportEmail(officeEmail)}?subject={subject}";
        }
    }
}
