using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>خطأ يومية صوتية برسالة عربية جاهزة للعرض.</summary>
    public sealed class VoiceDailyLogException : InvalidOperationException
    {
        public VoiceDailyLogException(string message) : base(message) { }
    }

    /// <summary>
    /// نتيجة بوابة التسجيلات الحقيقية: تقييم مفرّغات تسجيلات
    /// موقع فعلية (عامية مصرية وضوضاء وأرقام وأسماء) قبل تفعيل
    /// التفريغ في الواجهة. بلا تقييم ناجح موثق يبقى التفريغ
    /// مقفلًا — استيراد الصوت والمراجعة اليدوية يعملان، لكن لا
    /// وعد تفريغ لم يُقَس على صوت المكتب الحقيقي (سند 2535).
    /// </summary>
    public sealed record TranscriptionGateEvaluation(
        int RecordingsEvaluated,
        int NumberOrNameErrors,
        int NumbersOrNamesChecked,
        string ModelName,
        string EvaluatedByUser,
        DateTime EvaluatedAtUtc,
        string? Notes)
    {
        /// <summary>نسبة أخطاء الأرقام/الأسماء المقاسة (0..1).</summary>
        public double ErrorRate => NumbersOrNamesChecked <= 0
            ? 1.0
            : (double)NumberOrNameErrors / NumbersOrNamesChecked;
    }

    /// <summary>
    /// منطق اليومية الصوتية النقي (بند 12): بوابة التسجيلات
    /// الحقيقية، مراجعة النص قبل الحفظ، الاحتفاظ بالصوت 90
    /// يومًا بعد الاعتماد، وصيغ الصوت المقبولة. بلا قاعدة ولا
    /// واجهة ولا شبكة — الصوت لا يغادر الجهاز افتراضيًا أبدًا.
    /// </summary>
    public static class VoiceDailyLogLogic
    {
        /// <summary>أقل عدد تسجيلات حقيقية لبوابة التفعيل.</summary>
        public const int GateMinimumRecordings = 5;

        /// <summary>أعلى نسبة أخطاء أرقام/أسماء مقبولة للبوابة.</summary>
        public const double GateMaximumErrorRate = 0.10;

        /// <summary>الاحتفاظ بالصوت بعد اعتماد النص (أيام).</summary>
        public const int DefaultAudioRetentionDays = 90;

        public static readonly string[] AudioExtensions =
            { ".wav", ".mp3", ".m4a", ".ogg" };

        public static bool IsAudioFile(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return false;
            string ext = Path.GetExtension(fileName.Trim()
                .TrimEnd('.', ' ')).ToLowerInvariant();
            return AudioExtensions.Contains(ext);
        }

        /// <summary>
        /// هل اجتاز التقييم البوابة؟ تسجيلات حقيقية كافية، وأرقام/
        /// أسماء فُحصت فعلًا، ونسبة خطئها ضمن الحد. تقييم ناقص
        /// أو قديم بلا نموذج مسمى لا يفتح التفريغ.
        /// </summary>
        public static bool GatePassed(
            TranscriptionGateEvaluation? evaluation,
            out string reason)
        {
            if (evaluation == null)
            {
                reason = "التفريغ الصوتي مقفل حتى تُقيَّم تسجيلات " +
                    "حقيقية من موقع المكتب (عامية وضوضاء وأرقام) " +
                    "ويُوثَّق التقييم — لا تفعيل على وعد.";
                return false;
            }
            if (evaluation.RecordingsEvaluated < GateMinimumRecordings)
            {
                reason = $"بوابة التسجيلات الحقيقية تحتاج " +
                    $"{GateMinimumRecordings} تسجيلات موقع فعلية على " +
                    $"الأقل، والمقيَّم حتى الآن " +
                    $"{evaluation.RecordingsEvaluated}.";
                return false;
            }
            if (evaluation.NumbersOrNamesChecked <= 0)
            {
                reason = "تقييم البوابة بلا فحص أرقام/أسماء — وهي " +
                    "أخطر أخطاء التفريغ في اليومية، فلا يفتح التفريغ.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(evaluation.ModelName)
                || string.IsNullOrWhiteSpace(evaluation.EvaluatedByUser))
            {
                reason = "تقييم البوابة ناقص التوثيق (النموذج أو " +
                    "المقيِّم غير مسمى) فلا يُعتمد.";
                return false;
            }
            if (evaluation.ErrorRate > GateMaximumErrorRate)
            {
                reason = $"أخطاء الأرقام/الأسماء في التسجيلات " +
                    $"الحقيقية {evaluation.ErrorRate:P0} أعلى من حد " +
                    $"البوابة {GateMaximumErrorRate:P0} — التفريغ " +
                    "يبقى مقفلًا ويُعاد التقييم بنموذج أفضل.";
                return false;
            }
            reason = $"بوابة التسجيلات الحقيقية مجتازة: " +
                $"{evaluation.RecordingsEvaluated} تسجيلًا، أخطاء " +
                $"أرقام/أسماء {evaluation.ErrorRate:P0}، نموذج " +
                $"{evaluation.ModelName}.";
            return true;
        }

        /// <summary>
        /// مراجعة النص قبل الحفظ إلزامية: نص مفرّغ خام بلا نص
        /// مراجع مؤكد لا يُحفظ يومية — المسودة مسودة حتى يقرأها
        /// إنسان ويصحح أرقامها وأسماءها.
        /// </summary>
        public static void RequireReviewedBeforeSave(
            string? rawTranscript, string? reviewedTranscript,
            bool reviewConfirmed)
        {
            if (string.IsNullOrWhiteSpace(rawTranscript)) return;
            if (string.IsNullOrWhiteSpace(reviewedTranscript))
                throw new VoiceDailyLogException(
                    "النص المفرّغ لم يُراجَع بعد — راجعه وصحّح " +
                    "الأرقام والأسماء في خانة النص المراجع قبل الحفظ.");
            if (!reviewConfirmed)
                throw new VoiceDailyLogException(
                    "أكّد أنك راجعت النص المفرّغ مقابل التسجيل قبل " +
                    "الحفظ — التفريغ يخطئ خصوصًا في الأرقام والأسماء.");
        }

        /// <summary>موعد حذف الصوت: الاعتماد + أيام الاحتفاظ.</summary>
        public static DateTime AudioDeleteAfter(
            DateTime approvedAtUtc,
            int retentionDays = DefaultAudioRetentionDays)
        {
            if (retentionDays < 0)
                throw new VoiceDailyLogException(
                    "أيام الاحتفاظ بالصوت لا تكون سالبة.");
            return approvedAtUtc.AddDays(retentionDays);
        }

        /// <summary>
        /// هل حان حذف صوت يومية؟ معتمدة فقط، وموعدها حلّ، ولم
        /// يُحذف قبلًا. مسودة صوتها لا يُحذف أبدًا بهذه الآلية —
        /// لم يُعتمد نصها بعد فالصوت أصلها الوحيد.
        /// </summary>
        public static bool AudioDueForDeletion(
            string logStatus, DateTime? deleteAfterUtc,
            DateTime? deletedAtUtc, DateTime nowUtc) =>
            logStatus == "معتمدة"
            && deleteAfterUtc.HasValue
            && deletedAtUtc == null
            && nowUtc >= deleteAfterUtc.Value;

        private static readonly Regex NumberToken = new(
            @"\d+(?:[.,]\d+)?", RegexOptions.Compiled);

        /// <summary>
        /// الأرقام الواردة في النص الخام لإبرازها للمراجع — أخطر
        /// مواضع خطأ التفريغ. استخراج فقط، لا تصحيح ولا اختراع.
        /// </summary>
        public static IReadOnlyList<string> NumbersInTranscript(
            string? transcript) =>
            string.IsNullOrWhiteSpace(transcript)
                ? Array.Empty<string>()
                : NumberToken.Matches(transcript)
                    .Select(m => m.Value).ToList();
    }
}
