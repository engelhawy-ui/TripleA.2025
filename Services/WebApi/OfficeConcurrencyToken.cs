// OfficeConcurrencyToken.cs
// رمز تزامن متفائل (optimistic concurrency) لطبقة الخدمات:
// العميل (WPF اليوم، ويب غدًا) يعيد الرمز الذي قرأه مع DTO،
// والخدمة تقارنه بنسخة السجل الحالية قبل الكتابة؛ نسخة قديمة
// تُرفض Conflict بدل الكتابة فوق تعديل غيرك بصمت.
//
// ملاحظات حدود:
// - الرمز ليس سرًا ولا صلاحية: لا يمنح حقًا، والمقارنة وحدها
//   لا تغني عن فحص الصلاحية بالفاعل الصريح.
// - لا عمود RowVersion في الكيانات اليوم؛ الرمز عقد نسخة
//   (رقم نسخة رتيب) جاهز للربط بعمود نسخة عند قرار ترحيل
//   مستقل من المنسق/سند. حتى ذلك الحين لا شيء هنا يمس قاعدة
//   البيانات ولا المزامنة.
// - الصيغة معتمة للعميل وموسومة بإصدارها ("v1.") حتى يمكن
//   تغيير التمثيل لاحقًا دون كسر عملاء قدامى: رمز بصيغة غير
//   معروفة يُرفض Validation لا يُفسَّر تخمينًا.
using System.Globalization;

namespace SimpleAccountingAppNew.Services.WebApi
{
    public static class OfficeConcurrencyToken
    {
        private const string Prefix = "v1.";

        /// <summary>رمز من رقم نسخة السجل (يبدأ من 1 عند الإنشاء).</summary>
        public static string FromVersion(long version)
        {
            if (version < 1)
                throw new ArgumentOutOfRangeException(nameof(version),
                    "رقم نسخة السجل يبدأ من 1.");
            return Prefix + version.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>قراءة رمز مقدَّم من العميل؛ false لأي صيغة غير معروفة.</summary>
        public static bool TryParse(string? token, out long version)
        {
            version = 0;
            if (string.IsNullOrWhiteSpace(token))
                return false;
            string trimmed = token.Trim();
            if (!trimmed.StartsWith(Prefix, StringComparison.Ordinal))
                return false;
            return long.TryParse(
                       trimmed.AsSpan(Prefix.Length),
                       NumberStyles.None, CultureInfo.InvariantCulture,
                       out version)
                   && version >= 1;
        }

        /// <summary>الرمز التالي بعد كتابة ناجحة (نسخة + 1).</summary>
        public static string Next(string currentToken)
        {
            if (!TryParse(currentToken, out long version))
                throw new ArgumentException(
                    "رمز تزامن غير صالح.", nameof(currentToken));
            return FromVersion(version + 1);
        }

        /// <summary>
        /// حارس التزامن: null إن طابق الرمز المقدَّم نسخة السجل
        /// الحالية؛ Validation إن غاب/فسدت صيغته؛ Conflict إن
        /// كان لنسخة أقدم (أو أحدث — كلاهما لا يطابق ما عندنا).
        /// التنفيذ المستقبلي يستدعيه داخل معاملة الكتابة نفسها
        /// بعد قراءة النسخة الحالية، لا قبلها بزمن.
        /// </summary>
        public static OfficeServiceResult<T>? Check<T>(
            string? presentedToken, long currentVersion)
        {
            if (!TryParse(presentedToken, out long presented))
                return OfficeServiceResult<T>.Fail(
                    OfficeServiceErrorCode.Validation,
                    "طلب تعديل بلا رمز نسخة صالح لا يُنفَّذ — حدّث البيانات وحاول من جديد.");
            if (presented != currentVersion)
                return OfficeServiceResult<T>.Fail(
                    OfficeServiceErrorCode.Conflict,
                    "عدّل مستخدم آخر هذا السجل بعد قراءتك — حدّث البيانات وراجع التعديل قبل الحفظ.");
            return null;
        }
    }
}
