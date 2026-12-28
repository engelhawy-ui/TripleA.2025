// أنواع حالة/نتيجة المزامنة السحابية (كانت أعلى GoogleDriveSyncService.cs).
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// معلومات قاعدة البيانات السحابية للاستخدام في أول تشغيل.
    /// </summary>
    public class CloudDatabaseInfo
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Md5Checksum { get; set; }
        public DateTime? ModifiedTime { get; set; }
    }

    /// <summary>
    /// نتيجة عملية المزامنة السحابية.
    /// </summary>
    public enum CloudSyncStatus
    {
        /// <summary>تم رفع قاعدة البيانات المحلية إلى جوجل درايف.</summary>
        Uploaded,
        /// <summary>تم تنزيل نسخة أحدث من السحابة وتجهيزها — تُطبق عند إعادة تشغيل البرنامج.</summary>
        Downloaded,
        /// <summary>النسختان متطابقتان، لا شيء للقيام به.</summary>
        UpToDate,
        /// <summary>تغيّرت النسختان معاً — حُفظت النسخة السحابية كملف تعارض ولم تُمس المحلية.</summary>
        Conflict,
        /// <summary>تغيّرت النسختان معاً ودُمجتا تلقائياً (دمج ثلاثي) — النتيجة مرفوعة ومُرحّلة للتطبيق عند إعادة التشغيل.</summary>
        Merged,
        /// <summary>القاعدة المحلية ليست القاعدة التي تعرفها المزامنة — رُفض الرفع حمايةً للنسخة السحابية.</summary>
        UnrecognizedLocalDatabase,
        /// <summary>نسخة درايف أحدث من المحلية (جيلاً أو محتوى) — منع حارس الرفع الكتابة فوقها وحُفظت كتعارض/تحذير.</summary>
        BlockedRemoteNewer,
        /// <summary>لا يوجد اتصال محفوظ بحساب جوجل.</summary>
        NotConnected,
        /// <summary>حدث خطأ (تفاصيله في ملف السجل).</summary>
        Error
    }

    /// <summary>
    /// كائن نتيجة المزامنة: الحالة + رسالة عربية ودودة للمستخدم.
    /// </summary>
    public sealed class CloudSyncResult
    {
        public CloudSyncStatus Status { get; set; }
        public string Message { get; set; } = string.Empty;
        public string? ConflictFilePath { get; set; }
        /// <summary>عدد تعارضات الدمج الحقيقية (عندما تكون الحالة Merged) — سُجلت في جدول _MergeConflicts وبانتظار قرار المستخدم.</summary>
        public int MergeConflictCount { get; set; }
    }

    /// <summary>
    /// يُرمى عندما لا يوجد ملف بيانات اعتماد جوجل (client_secret.json) في أي من مكاني البحث.
    /// الرسالة عربية واضحة وتخبر المستخدم أين يضع الملف بالضبط.
    /// </summary>
    public sealed class ClientSecretMissingException : Exception
    {
        public ClientSecretMissingException(string message) : base(message) { }
    }

    /// <summary>
    /// معلومات تنزيل سحابي مُرحّل (pending-download) بانتظار التطبيق عند بدء التشغيل التالي.
    /// </summary>
    public sealed class PendingDownloadInfo
    {
        public string? RemoteFileId { get; set; }
        public string? RemoteMd5 { get; set; }
        public string? RemoteModifiedTime { get; set; }
        /// <summary>بصمة SHA-256 لملف التنزيل المُرحّل نفسه (للتحقق بعد الاستبدال).</summary>
        public string? StagedFileHash { get; set; }
        /// <summary>
        /// هوية سلالة الملف المرحّل كما قُرئت منه لحظة الترحيل. عند التطبيق يجب أن
        /// تطابق هوية الملف الفعلية وهوية السلالة المتفق عليها، وإلا حُجر الملف.
        /// null في سجلات مرحّلة قبل هذا الحقل — عندها يُعتمد على DatabaseId في
        /// الحالة، وغيابهما معاً يعني سلالة غير قابلة للتحقق فيُحجر الملف.
        /// </summary>
        public string? DatabaseId { get; set; }
        /// <summary>بصمة محتوى الملف المرحّل لحظة الترحيل (تُقارن قبل التطبيق).</summary>
        public string? ContentFingerprint { get; set; }
        /// <summary>
        /// بصمة القاعدة الحية كما كانت لحظة بناء هذا الترحيل (لقطة المزامنة).
        /// ناتج دمج يُبنى من محلي متباعد عن آخر اتفاق عمدًا، فمقارنة الحي
        /// بآخر اتفاق عند التطبيق تحجره دائمًا؛ الصح مقارنته بلقطة البناء:
        /// يطبق إن لم يتغير بعدها، ويُحجر إن تغيّر شغل جديد بعد الترحيل.
        /// null في سجلات أقدم — عندها يبقى مرجع آخر اتفاق كما كان.
        /// </summary>
        public string? ExpectedLiveFingerprint { get; set; }
        /// <summary>جيل مزامنة الملف المرحّل لحظة الترحيل (للتسجيل والتحقق).</summary>
        public long? Generation { get; set; }
        /// <summary>اعتماد صريح بقرار المستخدم من بطاقة المزامنة: عند التطبيق لا تُقرأ القاعدة الحية (قد تكون تالفة) ولا تُقارن، ونسخة أمانها نسخ خام كما هي.</summary>
        public bool ExplicitAdopt { get; set; }
        public DateTime StagedUtc { get; set; }
    }

    /// <summary>
    /// حالة المزامنة المحفوظة محلياً في %AppData%\TripleA\sync-state.json
    /// </summary>
    public sealed class CloudSyncState
    {
        public string? RemoteFileId { get; set; }
        public string? RemoteFolderId { get; set; }
        /// <summary>بصمة SHA-256 لآخر لقطة محلية تمت مزامنتها بنجاح.</summary>
        public string? LastSyncedLocalHash { get; set; }
        /// <summary>قيمة md5Checksum للملف السحابي عند آخر مزامنة ناجحة.</summary>
        public string? LastSyncedRemoteMd5 { get; set; }
        public string? LastSyncedRemoteModifiedTime { get; set; }
        public DateTime? LastSyncUtc { get; set; }
        /// <summary>"Upload" أو "Download".</summary>
        public string? LastDirection { get; set; }
        public DateTime? LastConflictUtc { get; set; }
        public string? LastConflictFilePath { get; set; }
        public PendingDownloadInfo? PendingDownload { get; set; }
        /// <summary>بصمة محتوى نسخة الأصل المشترك (ancestor.db) عند آخر تقدم لها — إصدار 1.2.</summary>
        public string? AncestorFingerprint { get; set; }
        /// <summary>
        /// هوية سلالة قاعدة البيانات (GUID محفوظ داخل القاعدة نفسها في جدول _SyncMeta).
        /// بصمات المحتوى وحدها لا تفرّق بين «نسخة معدّلة من قاعدتنا» و«قاعدة غريبة» —
        /// الهوية وحدها تفرّق. انظر حارس القاعدة غير المعروفة في SyncCoreAsync.
        /// </summary>
        public string? DatabaseId { get; set; }
        /// <summary>
        /// جيل المزامنة (SyncGeneration في _SyncMeta) لآخر نسخة متفق عليها مع درايف.
        /// مرجع احتياطي فقط عند غياب جيل ملف الأصل — الحقيقة دائماً من الملفات نفسها
        /// (المحلي/المنزّل من درايف/الأصل)، لا من هذه الحالة وحدها.
        /// </summary>
        public long? LastSyncedGeneration { get; set; }
        /// <summary>وقت آخر تحذير مزامنة محفوظ (منع رفع/تعارض) — يُعرض في بطاقة المزامنة بصفحة النسخ الاحتياطي.</summary>
        public DateTime? LastWarningUtc { get; set; }
        /// <summary>
        /// نص آخر تحذير مزامنة بالعربية. يُحفظ عند منع الرفع أو التعارض حتى لا تبتلعه
        /// المزامنة التلقائية الصامتة، ويُمسح عند أول مزامنة نظيفة ناجحة.
        /// </summary>
        public string? LastWarningMessage { get; set; }
        /// <summary>
        /// نوع آخر تحذير محفوظ: Conflict / BlockedRemoteNewer / Unrecognized /
        /// MergeConflicts / Restore / Other — لشارة حالة المزامنة في الرئيسية
        /// حتى لا تستنتج النوع من نص الرسالة أو من توقيت آخر تعارض قديم
        /// (LastConflictUtc لا يُمسح أبداً فلا يصلح وحده دليل تعارض قائم).
        /// null في حالات محفوظة قبل هذا الحقل.
        /// </summary>
        public string? LastWarningKind { get; set; }
        /// <summary>وقت آخر مصالحة «اعتبار المستعادة هي الأساس» ناجحة.</summary>
        public DateTime? LastRestoreReconciledUtc { get; set; }
        /// <summary>
        /// هل محتوى ملف درايف الحالي مشفر (بند 22)؟ null = لم يُفحص
        /// بعد (حالة قبل هذا الحقل). يُحدَّث عند كل رفع/تنزيل فعلي
        /// من المحتوى نفسه، ويمنع مسار «محدّثة» السريع من ترك نسخة
        /// صريحة على درايف بعد تفعيل التشفير (أو مشفرة بعد تعطيله).
        /// </summary>
        public bool? RemoteEncrypted { get; set; }
        /// <summary>
        /// نسخة درايف مشفرة بكلمة السر السابقة لا الحالية: تُعاد
        /// كتابتها بالحالية في أول مزامنة ممكنة حتى يكتمل تدوير
        /// كلمة السر ولا تبقى نسخة درايف بالقديمة إلى أجل غير معلوم.
        /// </summary>
        public bool RemoteEncryptedWithPreviousPassword { get; set; }
        /// <summary>
        /// تحذير مجلدات TripleA مكررة على درايف (اختيار حتمي موثق في
        /// EnsureRemoteFolderAsync). يبقى ظاهرًا في الشارة حتى يؤكد
        /// بحث لاحق زوال التكرار — مزامنة نظيفة وحدها لا تمسحه، لأن
        /// التكرار خطر قائم لا حدث عابر.
        /// </summary>
        public string? DuplicateFolderWarning { get; set; }
        /// <summary>تحذير ملفات database.db مكررة داخل مجلد المزامنة — كسابقه.</summary>
        public string? DuplicateFileWarning { get; set; }
        public DateTime? DuplicateWarningUtc { get; set; }
    }

    /// <summary>خطورة شارة حالة المزامنة في الصفحة الرئيسية.</summary>
    public enum SyncBadgeSeverity
    {
        None,
        /// <summary>معلومة تنتظر إجراءً بسيطاً (تنزيل معلّق بانتظار إعادة التشغيل).</summary>
        Info,
        /// <summary>تحذير محفوظ أو مصالحة استعادة أو تعارضات دمج بانتظار الحسم.</summary>
        Warning,
        /// <summary>تعارض مزامنة أو منع رفع فوق سحابة أحدث — يحتاج مراجعة.</summary>
        Conflict
    }

    /// <summary>
    /// شارة حالة المزامنة: نص قصير للشارة وتفصيل كامل للتلميح (Tooltip).
    /// منطق نقي في <see cref="GoogleDriveSyncService.EvaluateSyncBadge"/>
    /// حتى يُختبر دون قرص أو شبكة.
    /// </summary>
    public sealed record SyncBadgeInfo(
        bool Visible, SyncBadgeSeverity Severity, string Text, string Detail);

    /// <summary>نتيجة مصالحة «اعتبار المستعادة هي الأساس».</summary>
    public sealed record RestoreReconciliationResult(
        bool Success, string Message, long? StampedGeneration);
}
