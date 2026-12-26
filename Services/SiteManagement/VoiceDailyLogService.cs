using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>فاعل اعتماد يومية: هوية ودور صريحان قابلان للاختبار.</summary>
    public sealed record DailyLogActor(int? UserId, string Username,
        UserRole Role);

    /// <summary>نتيجة تفريغ محلي: نص خام ومصدره الموثق.</summary>
    public sealed record TranscriptionResult(string RawTranscript,
        string Engine, string Model, DateTime TranscribedAtUtc);

    /// <summary>
    /// خدمة اليومية الصوتية واعتماد اليوميات (بند 12):
    /// - بوابة تسجيلات حقيقية موثقة قبل تفعيل التفريغ.
    /// - تفريغ محلي فقط عبر whisper.cpp إن ضُبط ثنائيه ونموذجه
    ///   على الجهاز — لا شبكة ولا إرسال صوت لأي خدمة، والنموذج
    ///   لا يُحزم في المثبّت ولا تحديثات الدلتا.
    /// - اعتماد أدمن/مدير بمنع اعتماد الذات، واستثناء غياب
    ///   معتمِد آخر يتحقق منه النظام بسبب مكتوب و«اعتماد ذاتي»
    ///   في سجل تدقيق الموقع.
    /// - حذف الصوت بعد 90 يومًا من اعتماد النص (قابل للضبط)،
    ///   والصور والنص المعتمد لا يُمسان.
    /// </summary>
    public sealed class VoiceDailyLogService
    {
        public const string GateMetaKey = "VoiceDailyLog.TranscriptionGate";
        public const string WhisperExeMetaKey = "VoiceDailyLog.WhisperExePath";
        public const string WhisperModelMetaKey = "VoiceDailyLog.WhisperModelPath";

        private readonly AppDbContext _context;

        /// <summary>مشغّل عملية التفريغ — قابل للاستبدال في الاختبارات.</summary>
        internal Func<string, string, string, CancellationToken,
            Task<string>>? TranscribeOverride { get; set; }

        public VoiceDailyLogService(AppDbContext context) =>
            _context = context;

        public static DailyLogActor? CurrentActor =>
            CurrentUser.LoggedInUser is { } user
                ? new DailyLogActor(user.Id, user.Username, user.Role)
                : null;

        // ---------- بوابة التسجيلات الحقيقية ----------
        public async Task<TranscriptionGateEvaluation?> GetGateAsync()
        {
            var entry = await _context.AppMetaEntries
                .FirstOrDefaultAsync(e => e.Key == GateMetaKey);
            if (entry == null || string.IsNullOrWhiteSpace(entry.Value))
                return null;
            try
            {
                return JsonSerializer
                    .Deserialize<TranscriptionGateEvaluation>(entry.Value);
            }
            catch
            {
                // توثيق تالف = بوابة مقفلة، لا فتح صامت.
                return null;
            }
        }

        /// <summary>
        /// توثيق تقييم البوابة (أدمن/مدير فقط). التقييم نفسه قد
        /// يكون فاشلًا ويُحفظ كما هو — البوابة تحكم، لا الحفظ.
        /// </summary>
        public async Task RecordGateEvaluationAsync(
            TranscriptionGateEvaluation evaluation, DailyLogActor actor)
        {
            RequireApprover(actor, "توثيق بوابة التفريغ الصوتي");
            if (evaluation.RecordingsEvaluated < 0
                || evaluation.NumberOrNameErrors < 0
                || evaluation.NumbersOrNamesChecked < 0
                || evaluation.NumberOrNameErrors
                    > evaluation.NumbersOrNamesChecked)
                throw new VoiceDailyLogException(
                    "أرقام تقييم البوابة غير منطقية — راجع عدد " +
                    "التسجيلات والأخطاء والمفحوص.");
            var stored = evaluation with
            {
                Notes = evaluation.Notes is { Length: > 120 }
                    ? evaluation.Notes[..120]
                    : evaluation.Notes
            };
            string json = JsonSerializer.Serialize(stored);
            var entry = await _context.AppMetaEntries
                .FirstOrDefaultAsync(e => e.Key == GateMetaKey);
            if (entry == null)
                _context.AppMetaEntries.Add(new AppMetaEntry
                {
                    Key = GateMetaKey, Value = json,
                    LastUpdated = DateTime.Now
                });
            else
            {
                entry.Value = json;
                entry.LastUpdated = DateTime.Now;
            }
            await _context.SaveChangesAsync();
        }

        public async Task<(bool Passed, string Reason)> GateStateAsync()
        {
            var evaluation = await GetGateAsync();
            bool passed = VoiceDailyLogLogic.GatePassed(
                evaluation, out string reason);
            return (passed, reason);
        }

        // ---------- التفريغ المحلي ----------
        /// <summary>
        /// تفريغ ملف صوتي محليًا. يرفض قبل البوابة، وقبل ضبط
        /// whisper.cpp ونموذجه، ولصيغة غير صوتية — برسائل عربية
        /// صريحة. لا اتصال شبكة في هذا المسار إطلاقًا.
        /// </summary>
        public async Task<TranscriptionResult> TranscribeLocalAsync(
            string audioPath, CancellationToken cancellation = default)
        {
            if (!VoiceDailyLogLogic.IsAudioFile(audioPath))
                throw new VoiceDailyLogException(
                    "الملف ليس تسجيلًا صوتيًا مدعومًا (WAV/MP3/M4A/OGG).");
            if (!File.Exists(audioPath))
                throw new VoiceDailyLogException(
                    "ملف التسجيل غير موجود على الجهاز.");
            var (passed, reason) = await GateStateAsync();
            if (!passed)
                throw new VoiceDailyLogException(reason);

            string? exe = await MetaValueAsync(WhisperExeMetaKey);
            string? model = await MetaValueAsync(WhisperModelMetaKey);
            if (TranscribeOverride == null
                && (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)
                    || string.IsNullOrWhiteSpace(model)
                    || !File.Exists(model)))
                throw new VoiceDailyLogException(
                    "محرك التفريغ المحلي (whisper.cpp) أو نموذجه غير " +
                    "مضبوط على هذا الجهاز — النموذج يُنزَّل مرة واحدة " +
                    "باختيارك ولا يأتي مع تحديثات البرنامج. الصوت " +
                    "يبقى على الجهاز ولا يُرسل لأي خدمة.");

            string text = TranscribeOverride != null
                ? await TranscribeOverride(
                    exe ?? "whisper.cpp", model ?? "model",
                    audioPath, cancellation)
                : await RunWhisperCppAsync(
                    exe!, model!, audioPath, cancellation);
            if (string.IsNullOrWhiteSpace(text))
                throw new VoiceDailyLogException(
                    "التفريغ لم ينتج نصًا — جودة الصوت ضعيفة أو " +
                    "التسجيل فارغ. راجع التسجيل أو اكتب اليومية يدويًا.");
            return new TranscriptionResult(
                text.Trim(), "whisper.cpp (محلي)",
                Path.GetFileName(model ?? "نموذج محلي"),
                DateTime.UtcNow);
        }

        private async Task<string?> MetaValueAsync(string key) =>
            (await _context.AppMetaEntries
                .FirstOrDefaultAsync(e => e.Key == key))?.Value;

        /// <summary>
        /// تشغيل whisper-cli كعملية محلية معزولة قابلة للإلغاء،
        /// عربية صراحة (-l ar)، وناتج نصي في ملف مؤقت يُحذف.
        /// </summary>
        private static async Task<string> RunWhisperCppAsync(
            string exe, string model, string audioPath,
            CancellationToken cancellation)
        {
            string outBase = Path.Combine(Path.GetTempPath(),
                "triplea-voice-" + Guid.NewGuid().ToString("N"));
            var start = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.ArgumentList.Add("-m");
            start.ArgumentList.Add(model);
            start.ArgumentList.Add("-l");
            start.ArgumentList.Add("ar");
            start.ArgumentList.Add("-otxt");
            start.ArgumentList.Add("-of");
            start.ArgumentList.Add(outBase);
            start.ArgumentList.Add("-f");
            start.ArgumentList.Add(audioPath);
            try
            {
                using var process = Process.Start(start)
                    ?? throw new VoiceDailyLogException(
                        "تعذر تشغيل محرك التفريغ المحلي على هذا الجهاز.");
                using var timeout = CancellationTokenSource
                    .CreateLinkedTokenSource(cancellation);
                timeout.CancelAfter(TimeSpan.FromMinutes(15));
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    try { process.Kill(entireProcessTree: true); }
                    catch { /* العملية انتهت أصلًا */ }
                    throw new VoiceDailyLogException(
                        cancellation.IsCancellationRequested
                            ? "أُلغي التفريغ — التسجيل واليومية كما هما."
                            : "التفريغ تجاوز مهلته فأُوقف — جرّب تسجيلًا أقصر.");
                }
                string txt = outBase + ".txt";
                if (process.ExitCode != 0 || !File.Exists(txt))
                    throw new VoiceDailyLogException(
                        "محرك التفريغ المحلي لم يكمل — تحقق من صيغة " +
                        "التسجيل (WAV أوضحها) ومن سلامة النموذج.");
                return await File.ReadAllTextAsync(txt, cancellation);
            }
            finally
            {
                try
                {
                    string txt = outBase + ".txt";
                    if (File.Exists(txt)) File.Delete(txt);
                }
                catch { /* ملف مؤقت يتيم لا يعطّل اليومية */ }
            }
        }

        // ---------- اعتماد اليومية ----------
        private static void RequireApprover(
            DailyLogActor? actor, string action)
        {
            if (actor == null
                || !PermissionService.Can(
                    actor.Role, AppPermission.ApproveDailyLogs))
                throw new VoiceDailyLogException(
                    $"{action} للمسؤول أو المدير فقط.");
        }

        /// <summary>
        /// هل يوجد معتمِد آخر نشط غير هذا المستخدم؟ النظام يفحص
        /// بنفسه — «مفيش معتمد تاني» ليست ادعاءً من المستخدم.
        /// </summary>
        public async Task<bool> AnotherApproverExistsAsync(
            DailyLogActor actor) =>
            await _context.Users.AnyAsync(u =>
                u.IsActive
                && (u.Role == UserRole.Admin
                    || u.Role == UserRole.Manager)
                && (actor.UserId == null || u.Id != actor.UserId)
                && u.Username != actor.Username);

        /// <summary>
        /// اعتماد يومية مسودة: أدمن/مدير، ومنع اعتماد الذات إن
        /// وُجد معتمِد آخر، وإلا اعتماد ذاتي بسبب مكتوب يظهر في
        /// السجل. عند الاعتماد يُضبط موعد حذف الصوت (90 يومًا).
        /// </summary>
        public async Task<SiteDailyLog> ApproveAsync(
            int logId, DailyLogActor actor,
            string? selfApprovalReason = null,
            int audioRetentionDays =
                VoiceDailyLogLogic.DefaultAudioRetentionDays)
        {
            RequireApprover(actor, "اعتماد اليومية");
            var log = await _context.SiteDailyLogs.FindAsync(logId)
                ?? throw new VoiceDailyLogException("اليومية غير موجودة.");
            if (log.LogStatus == "معتمدة")
                throw new VoiceDailyLogException(
                    "اليومية معتمدة أصلًا.");
            if (!string.IsNullOrWhiteSpace(log.RawTranscript)
                && string.IsNullOrWhiteSpace(log.ReviewedTranscript))
                throw new VoiceDailyLogException(
                    "يومية صوتية بنص مفرّغ غير مراجع لا تُعتمد — " +
                    "راجع النص أولًا.");

            bool isRecorder = !string.IsNullOrWhiteSpace(log.RecordedByUser)
                && string.Equals(log.RecordedByUser, actor.Username,
                    StringComparison.OrdinalIgnoreCase);
            bool selfApproval = false;
            if (isRecorder)
            {
                if (await AnotherApproverExistsAsync(actor))
                    throw new VoiceDailyLogException(
                        "لا تعتمد يوميتك بنفسك ويوجد مسؤول/مدير آخر " +
                        "متاح — يعتمدها هو.");
                if (string.IsNullOrWhiteSpace(selfApprovalReason))
                    throw new VoiceDailyLogException(
                        "اعتماد ذاتي عند غياب معتمِد آخر يحتاج سببًا " +
                        "مكتوبًا يُحفظ في السجل.");
                selfApproval = true;
            }

            var now = DateTime.UtcNow;
            log.LogStatus = "معتمدة";
            log.ApprovedByUser = actor.Username;
            log.ApprovedAtUtc = now;
            log.IsSelfApproval = selfApproval;
            log.SelfApprovalReason = selfApproval
                ? selfApprovalReason!.Trim() : null;
            log.AudioDeleteAfterUtc = VoiceDailyLogLogic
                .AudioDeleteAfter(now, audioRetentionDays);
            log.UpdatedAtUtc = now;
            _context.SiteAuditLogs.Add(new SiteAuditLog
            {
                ProjectId = log.ProjectId,
                EventType = selfApproval
                    ? "DailyLogSelfApproved" : "DailyLogApproved",
                Description = selfApproval
                    ? $"اعتماد ذاتي ليومية {log.LogDate:yyyy-MM-dd} " +
                      $"بسبب: {log.SelfApprovalReason}"
                    : $"اعتماد يومية {log.LogDate:yyyy-MM-dd}",
                PerformedByUser = actor.Username,
                PerformedAt = now
            });
            await _context.SaveChangesAsync();
            return log;
        }

        /// <summary>
        /// إلغاء اعتماد قبل أي تعديل على معتمدة، بسبب موثق.
        /// موعد حذف الصوت يُلغى معه — الصوت لا يُحذف عن مسودة.
        /// </summary>
        public async Task<SiteDailyLog> UnapproveAsync(
            int logId, DailyLogActor actor, string reason)
        {
            RequireApprover(actor, "إلغاء اعتماد اليومية");
            if (string.IsNullOrWhiteSpace(reason))
                throw new VoiceDailyLogException(
                    "سبب إلغاء الاعتماد مطلوب ويُحفظ في السجل.");
            var log = await _context.SiteDailyLogs.FindAsync(logId)
                ?? throw new VoiceDailyLogException("اليومية غير موجودة.");
            if (log.LogStatus != "معتمدة")
                throw new VoiceDailyLogException(
                    "اليومية ليست معتمدة أصلًا.");
            var now = DateTime.UtcNow;
            log.LogStatus = "مسودة";
            log.ApprovedByUser = null;
            log.ApprovedAtUtc = null;
            log.IsSelfApproval = false;
            log.SelfApprovalReason = null;
            log.AudioDeleteAfterUtc = null;
            log.UpdatedAtUtc = now;
            _context.SiteAuditLogs.Add(new SiteAuditLog
            {
                ProjectId = log.ProjectId,
                EventType = "DailyLogUnapproved",
                Description = $"إلغاء اعتماد يومية " +
                    $"{log.LogDate:yyyy-MM-dd} بسبب: {reason.Trim()}",
                PerformedByUser = actor.Username,
                PerformedAt = now
            });
            await _context.SaveChangesAsync();
            return log;
        }

        // ---------- الاحتفاظ بالصوت ----------
        /// <summary>
        /// حذف تسجيلات اليوميات المعتمدة التي حلّ موعدها (90
        /// يومًا بعد الاعتماد افتراضيًا): ملف الصوت وصف مرفقه
        /// فقط، والنص المعتمد والصور باقية. يرجع عدد اليوميات
        /// التي حُذف صوتها فعلًا — لا ادعاء بلا حذف.
        /// </summary>
        public async Task<int> DeleteExpiredAudioAsync(
            DateTime? nowUtc = null)
        {
            var now = nowUtc ?? DateTime.UtcNow;
            var due = await _context.SiteDailyLogs
                .Include(l => l.Attachments)
                .Where(l => l.LogStatus == "معتمدة"
                            && l.AudioDeleteAfterUtc != null
                            && l.AudioDeleteAfterUtc <= now
                            && l.AudioDeletedAtUtc == null)
                .ToListAsync();
            int cleaned = 0;
            foreach (var log in due.Where(l =>
                         VoiceDailyLogLogic.AudioDueForDeletion(
                             l.LogStatus, l.AudioDeleteAfterUtc,
                             l.AudioDeletedAtUtc, now)))
            {
                var audio = log.Attachments.Where(a =>
                    string.Equals(a.FileType, "audio",
                        StringComparison.OrdinalIgnoreCase)
                    || VoiceDailyLogLogic.IsAudioFile(a.FileName))
                    .ToList();
                bool failed = false;
                foreach (var attachment in audio)
                {
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(attachment.FilePath)
                            && File.Exists(attachment.FilePath))
                            File.Delete(attachment.FilePath);
                    }
                    catch
                    {
                        // ملف مقفل/غير قابل للحذف: لا نختم الحذف
                        // كذبًا — تبقى اليومية لموعد لاحق.
                        failed = true;
                        break;
                    }
                    _context.SiteAttachments.Remove(attachment);
                }
                if (failed) continue;
                log.AudioDeletedAtUtc = now;
                log.UpdatedAtUtc = now;
                _context.SiteAuditLogs.Add(new SiteAuditLog
                {
                    ProjectId = log.ProjectId,
                    EventType = "DailyLogAudioDeleted",
                    Description = $"حذف تسجيل يومية " +
                        $"{log.LogDate:yyyy-MM-dd} بعد انتهاء احتفاظ " +
                        $"الـ{ VoiceDailyLogLogic.DefaultAudioRetentionDays} " +
                        "يومًا من الاعتماد — النص المعتمد باقٍ",
                    PerformedByUser = "نظام",
                    PerformedAt = now
                });
                cleaned++;
            }
            if (cleaned > 0)
                await _context.SaveChangesAsync();
            return cleaned;
        }
    }
}
