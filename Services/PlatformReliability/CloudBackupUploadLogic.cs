// CloudBackupUploadLogic.cs — حارس «رفع سحابة» لملف نسخة
// احتياطية (2026-12-26).
//
// ما كان موجودًا قبل هذا الملف ولا يُكرَّر هنا:
// - مزامنة قاعدة البيانات الحية مع Google Drive بحارس رفع
//   وأجيال ودمج ثلاثي (GoogleDriveSyncService وSyncUploadGuard)
//   — هذه مزامنة قاعدة، لا رفع ملفات نسخ احتياطية.
// - نسخ ملفات النسخ لمجلد محلي وسيط قد يزامنه برنامج خارجي
//   (CloudSyncService) — صرح بنفسه أنه ليس سحابة بذاته.
// - تشفير النسخ AES-256-GCM وتجربة الاستعادة دون مساس
//   بالبيانات (BackupFileEncryption وRestoreTrialService).
// الناقص: رفع ملف نسخة (شاملة بالمرفقات أو قاعدة) ككائن
// سحابي مستقل مؤرخ، بقواعد أمان صريحة. والقرار القائم اليوم
// (BackupSchedulerService) أن الأرشيف الشامل يبقى محليًا ولا
// رفع سحابي للمرفقات — لذلك هذا الملف منطق قرار نقي فقط،
// بلا شبكة ولا حساب ولا رفع فعلي، حتى يقرر الباشمهندس/سند
// تفعيل القناة وخصوصيتها وتكلفتها. عند التفعيل ينفَّذ هذا
// الحكم حرفيًا قبل أي بايت يغادر الجهاز.

namespace SimpleAccountingAppNew.Services.PlatformReliability
{
    /// <summary>
    /// مرشح رفع سحابي: ملف نسخة كما هو على القرص، مع بصمته
    /// وحالة تجربة استعادته. IsEncrypted كما يثبته فحص الترويسة
    /// (BackupFileEncryption.IsEncryptedFile) لا الامتداد وحده؛
    /// المستدعي يمرر نتيجة الفحص الحقيقي.
    /// </summary>
    public sealed record CloudBackupCandidate(
        string FileName,
        long SizeBytes,
        string Sha256Hex,
        bool IsEncrypted,
        DateTime CreatedAtUtc,
        bool? RestoreTrialPassed,
        DateTime? RestoreTrialAtUtc);

    /// <summary>
    /// سياسة الرفع: تشفير إلزامي، وتجربة استعادة ناجحة حديثة
    /// قبل الرفع، وعدد النسخ السحابية المحتفظ بها. الافتراضي
    /// يطابق فترة تجربة الاستعادة القائمة (30 يومًا).
    /// </summary>
    public sealed record CloudBackupUploadPolicy(
        bool RequireEncryption,
        bool RequireFreshRestoreTrial,
        int MaxRestoreTrialAgeDays,
        int KeepNewestCount)
    {
        public static CloudBackupUploadPolicy Default =>
            new(RequireEncryption: true,
                RequireFreshRestoreTrial: true,
                MaxRestoreTrialAgeDays: 30,
                KeepNewestCount: 7);
    }

    /// <summary>قرار الرفع: ارفع، أو تخطَّ لأنه موجود، أو امنع.</summary>
    public enum CloudBackupUploadDecision
    {
        Upload,
        SkipAlreadyUploaded,
        Blocked
    }

    /// <summary>قرار الرفع مع مفتاح الكائن السحابي وأسبابه.</summary>
    public sealed record CloudBackupUploadVerdict(
        CloudBackupUploadDecision Decision,
        string? ObjectKey,
        IReadOnlyList<string> ReasonsArabic);

    /// <summary>نسخة سحابية قائمة كما يعرفها المضيف عند الاحتفاظ.</summary>
    public sealed record UploadedCloudBackup(
        string ObjectKey,
        string Sha256Hex,
        DateTime CreatedAtUtc,
        long SizeBytes,
        bool IsLastVerifiedRestoreTrial);

    /// <summary>
    /// منطق رفع النسخ السحابي النقي: أهلية الملف، مفتاح كائن
    /// حتمي بعدم تكرار، واختيار ما يُحذف عند تجاوز الاحتفاظ.
    /// لا شبكة هنا؛ التنفيذ عند المضيف بعد هذا الحكم.
    /// </summary>
    public static class CloudBackupUploadLogic
    {
        /// <summary>
        /// الحكم على مرشح واحد. alreadyUploadedHashes بصمات
        /// النسخ الموجودة سحابيًا: نفس المحتوى لا يُرفع ثانية
        /// مهما تغير اسم الملف المحلي.
        /// </summary>
        public static CloudBackupUploadVerdict Evaluate(
            CloudBackupCandidate candidate,
            CloudBackupUploadPolicy policy,
            DateTime nowUtc,
            IEnumerable<string?>? alreadyUploadedHashes = null)
        {
            policy ??= CloudBackupUploadPolicy.Default;
            var reasons = new List<string>();
            if (candidate == null)
                return Blocked("لا ملف نسخة مرشح للرفع.");

            string name = (candidate.FileName ?? string.Empty).Trim();
            if (!IsCompleteBackupName(name))
                reasons.Add(
                    "الملف ليس نسخة مكتملة قابلة للرفع " +
                    "(المقبول .db.enc أو .zip.enc فقط، " +
                    "لا ملفات مؤقتة ولا WAL).");
            if (candidate.SizeBytes <= 0)
                reasons.Add("ملف النسخة فارغ.");
            if (!SiteUpdateGuard.IsSha256Hex(candidate.Sha256Hex))
                reasons.Add("بصمة النسخة SHA-256 غير صالحة.");
            if (policy.RequireEncryption && !candidate.IsEncrypted)
                reasons.Add(
                    "الرفع السحابي للنسخ المشفرة فقط: فعّل تشفير " +
                    "النسخ أولًا، ولا تُرفع نسخة صريحة أبدًا.");
            if (policy.RequireFreshRestoreTrial)
            {
                if (candidate.RestoreTrialPassed != true
                    || !candidate.RestoreTrialAtUtc.HasValue)
                    reasons.Add(
                        "لا تجربة استعادة ناجحة لهذه النسخة بعد؛ " +
                        "جرّب استعادتها أولًا ثم ارفعها.");
                else if (nowUtc - candidate.RestoreTrialAtUtc.Value
                         > TimeSpan.FromDays(
                             Math.Max(1,
                                 policy.MaxRestoreTrialAgeDays)))
                    reasons.Add(
                        "تجربة استعادة هذه النسخة قديمة؛ أعد " +
                        "التجربة قبل الرفع حتى لا تحفظ سحابيًا " +
                        "نسخة غير مثبتة.");
            }

            if (reasons.Count > 0)
                return new CloudBackupUploadVerdict(
                    CloudBackupUploadDecision.Blocked, null, reasons);

            string hash = candidate.Sha256Hex.Trim()
                .ToLowerInvariant();
            if (alreadyUploadedHashes != null
                && alreadyUploadedHashes.Any(other =>
                    string.Equals(other?.Trim(), hash,
                        StringComparison.OrdinalIgnoreCase)))
                return new CloudBackupUploadVerdict(
                    CloudBackupUploadDecision.SkipAlreadyUploaded,
                    ObjectKeyFor(candidate),
                    new[]
                    {
                        "نفس محتوى النسخة موجود سحابيًا بنفس " +
                        "البصمة؛ لا رفع مكرر."
                    });

            return new CloudBackupUploadVerdict(
                CloudBackupUploadDecision.Upload,
                ObjectKeyFor(candidate),
                Array.Empty<string>());
        }

        /// <summary>
        /// اسم نسخة مكتملة مشفرة: .db.enc أو .zip.enc، وبلا
        /// علامات ملفات وسيطة أثناء الإنشاء/الاستعادة. نفس
        /// استبعادات CloudSyncService.IsCopyableBackupFileName
        /// مضافًا إليها اشتراط التشفير في الامتداد نفسه.
        /// </summary>
        public static bool IsCompleteBackupName(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                return false;
            string name = fileName.Trim();
            if (name.Contains('/') || name.Contains('\\'))
                return false;
            string lower = name.ToLowerInvariant();
            if (lower.Contains(".tmp-") || lower.Contains(".plain-")
                || lower.Contains(".restore-")
                || lower.Contains(".pre-restore-")
                || lower.EndsWith("-wal", StringComparison.Ordinal)
                || lower.EndsWith("-shm", StringComparison.Ordinal))
                return false;
            return lower.EndsWith(".db.enc", StringComparison.Ordinal)
                   || lower.EndsWith(".zip.enc",
                       StringComparison.Ordinal);
        }

        /// <summary>
        /// مفتاح كائن حتمي: backups/سنة/شهر/أول-16-من-البصمة-اسم.
        /// نفس المحتوى يعطي نفس المفتاح فلا تتكدس نسخ مكررة،
        /// والاسم الأصلي يبقى مقروءًا للإنسان عند الاسترجاع.
        /// أحرف الاسم غير الآمنة للمفتاح تُستبدل بشرطة.
        /// </summary>
        public static string ObjectKeyFor(
            CloudBackupCandidate candidate)
        {
            string hash = (candidate.Sha256Hex ?? string.Empty)
                .Trim().ToLowerInvariant();
            string prefix = hash.Length >= 16 ? hash[..16] : hash;
            string safeName = new string(
                (candidate.FileName ?? "backup.zip.enc").Trim()
                .Select(c => char.IsLetterOrDigit(c)
                             || c is '.' or '-' or '_'
                    ? c
                    : '-').ToArray());
            DateTime created = candidate.CreatedAtUtc;
            return $"backups/{created:yyyy}/{created:MM}/" +
                   $"{prefix}-{safeName}";
        }

        /// <summary>
        /// ما يُحذف سحابيًا عند تجاوز الاحتفاظ: الأقدم أولًا بعد
        /// إبقاء أحدث KeepNewestCount، ولا يُحذف أبدًا آخر نسخة
        /// مجربة الاستعادة بنجاح ولا أحدث نسخة على الإطلاق —
        /// فلا يبقى المكتب بلا نسخة مثبتة بسبب تنظيف آلي.
        /// </summary>
        public static IReadOnlyList<UploadedCloudBackup>
            SelectRetentionDeletions(
                IEnumerable<UploadedCloudBackup> uploaded,
                CloudBackupUploadPolicy policy)
        {
            policy ??= CloudBackupUploadPolicy.Default;
            var ordered = (uploaded
                    ?? Array.Empty<UploadedCloudBackup>())
                .Where(u => u != null)
                .OrderByDescending(u => u.CreatedAtUtc)
                .ThenBy(u => u.ObjectKey, StringComparer.Ordinal)
                .ToList();
            int keep = Math.Max(1, policy.KeepNewestCount);
            if (ordered.Count <= keep)
                return Array.Empty<UploadedCloudBackup>();

            var protectedKeys = new HashSet<string>(
                StringComparer.Ordinal)
            {
                ordered[0].ObjectKey
            };
            UploadedCloudBackup? lastVerified = ordered
                .FirstOrDefault(u => u.IsLastVerifiedRestoreTrial);
            if (lastVerified != null)
                protectedKeys.Add(lastVerified.ObjectKey);

            return ordered
                .Skip(keep)
                .Where(u => !protectedKeys.Contains(u.ObjectKey))
                .OrderBy(u => u.CreatedAtUtc)
                .ToList();
        }

        private static CloudBackupUploadVerdict Blocked(
            string reason) =>
            new(CloudBackupUploadDecision.Blocked, null,
                new[] { reason });
    }
}
