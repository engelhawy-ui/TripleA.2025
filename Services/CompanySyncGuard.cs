using System.IO;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>عملية مزامنة/Drive يُفحص عزل الشركة قبلها.</summary>
    public enum CompanySyncOperation
    {
        /// <summary>اتصال صريح بحساب Google (يُربط بالشركة بعده).</summary>
        Connect,

        /// <summary>
        /// استخدام حساب مربوط: مزامنة، اعتماد نسخة، أو رفع
        /// كشف حساب عميل إلى Drive الشركة.
        /// </summary>
        Use,
    }

    /// <summary>قرار حارس مزامنة الشركة: سماح أو رفض مغلق بسبب عربي.</summary>
    public sealed record CompanySyncDecision(
        bool Allowed,
        string Reason,
        bool RequiresBinding = false,
        bool RequiresIdentityAdoption = false);

    /// <summary>
    /// مسارات ملفات مزامنة شركة واحدة داخل مجلد مزامنتها
    /// المعزول: نفس أسماء ملفات GoogleDriveSyncService
    /// القائمة، لكن تحت SyncFolderPath الشركة بدل مجلد
    /// TripleA العالمي، فلا حالة ولا رمز ولا أصل ولا مرحّل
    /// يتشاركه شركتان. للشركة الأولى التاريخية مجلدها هو
    /// مجلد TripleA القائم نفسه فتطابق المسارات الحالية حرفيًا.
    /// </summary>
    public sealed class CompanySyncPaths
    {
        public CompanySyncPaths(CompanyProfile company)
        {
            if (company == null)
                throw new ArgumentNullException(nameof(company));
            Folder = company.SyncFolderPath;
            RemoteFolderName = company.RemoteFolderName;
        }

        public string Folder { get; }
        public string RemoteFolderName { get; }
        public string TokenFolder => Path.Combine(Folder, "google-token");
        public string SyncStatePath => Path.Combine(Folder, "sync-state.json");
        public string PendingDownloadPath =>
            Path.Combine(Folder, "pending-download.db");
        public string AncestorPath => Path.Combine(Folder, "ancestor.db");
        public string MergeOutputPath =>
            Path.Combine(Folder, "merge-output.db");
        public string DownloadTempPath =>
            Path.Combine(Folder, "download-temp.db");
        public string ConflictsFolder => Path.Combine(Folder, "conflicts");
        public string RestoreMarkerPath =>
            Path.Combine(Folder, "restore-reconciliation.json");
        public string ProcessLockPath =>
            Path.Combine(Folder, "sync-process.lock");

        public string SnapshotPath(int processId) =>
            Path.Combine(Folder, $"sync-snapshot-{processId}.db");
    }

    /// <summary>
    /// حارس منع مزامنة شركة لحساب شركة أخرى، فشلًا مغلقًا:
    /// أي مجهول (شركة حالية، شركة العملية المفتوحة، هوية
    /// الحساب المتصل، هوية القاعدة) رفض لا سماح. يُستدعى
    /// قبل Connect/Sync/Adopt ورفع كشوف العملاء إلى Drive،
    /// بهوية حساب مؤكدة من Google (About: permissionId أو
    /// البريد) لا من اسم يعرضه المستخدم؛ تعذر جلب الهوية
    /// يعني رفضًا حتى لا تزامن شركة لحساب لا نعرفه.
    ///
    /// قواعد الرفض:
    /// - لا شركة حالية، أو حالية غير شركة العملية المفتوحة
    ///   (تبديل بانتظار إعادة تشغيل: مزامنة الإغلاق/البدء
    ///   ممنوعة حتى لا ترفع قاعدة الداخلة بحالة الخارجة).
    /// - القاعدة الحية ليست قاعدة الحالية المسجلة.
    /// - هوية القاعدة الحية غير هوية الشركة المربوطة، أو
    ///   حالة المزامنة تحمل هوية سلالة أخرى.
    /// - الحساب المتصل غير حساب الشركة المربوط، أو مربوط
    ///   بشركة أخرى، أو الشركة غير مربوطة بعد وعملية
    ///   الاستخدام تسبق ربطًا صريحًا عند الاتصال.
    /// - مجلد Drive المستخدم غير مجلد الشركة المسجل.
    /// </summary>
    public static class CompanySyncGuard
    {
        public static CompanySyncDecision Evaluate(
            IReadOnlyList<CompanyProfile> companies,
            CompanyProfile? current,
            string? processCompanyId,
            string? liveDatabasePath,
            string? liveDatabaseId,
            string? connectedAccountId,
            string? syncStateDatabaseId,
            CompanySyncOperation operation,
            string? actualRemoteFolderName = null)
        {
            if (companies == null)
                throw new ArgumentNullException(nameof(companies));

            CompanySyncDecision Deny(string reason) =>
                new(false, reason);

            if (current == null)
                return Deny(companies.Count == 0
                    ? "لم تُسجَّل أي شركة بعد؛ سجّل المكتب الحالي "
                      + "شركةً أولى قبل أي مزامنة حتى لا تزامن قاعدة "
                      + "بلا مالك معروف."
                    : "لا توجد شركة حالية مختارة؛ اختر الشركة من "
                      + "واجهة الشركات وأعد تشغيل البرنامج قبل المزامنة.");

            if (string.IsNullOrWhiteSpace(processCompanyId))
                return Deny(
                    "شركة العملية المفتوحة غير معروفة؛ توقفت المزامنة "
                    + "فشلًا مغلقًا. أعد تشغيل البرنامج حتى تُعرف "
                    + "الشركة التي فُتحت قاعدتها فعلًا.");
            if (!string.Equals(processCompanyId.Trim(), current.Id,
                    StringComparison.OrdinalIgnoreCase))
                return Deny(
                    "بُدّلت الشركة ولم يُعد تشغيل البرنامج بعد؛ "
                    + "المزامنة ممنوعة حتى إعادة التشغيل حتى لا "
                    + "تُرفع قاعدة شركة بحالة مزامنة أو حساب شركة أخرى.");

            if (string.IsNullOrWhiteSpace(liveDatabasePath)
                || !PathsEqual(liveDatabasePath, current.DatabasePath))
                return Deny(
                    "القاعدة الحية ليست قاعدة الشركة الحالية «"
                    + current.Name + "» المسجلة:\n"
                    + current.DatabasePath
                    + "\nتوقفت المزامنة حتى يزول انقسام السجل عن "
                    + "مسار القاعدة المعتمد.");

            string? liveId = Clean(liveDatabaseId);
            string? boundId = Clean(current.BoundDatabaseId);
            string? stateId = Clean(syncStateDatabaseId);
            if (boundId != null
                && !string.Equals(liveId, boundId, StringComparison.Ordinal))
                return Deny(
                    "هوية القاعدة الحية لا تطابق هوية قاعدة الشركة «"
                    + current.Name + "» المربوطة؛ توقفت المزامنة "
                    + "حتى لا تُرفع قاعدة غريبة باسمها أو فوق نسختها.");
            if (stateId != null
                && !string.Equals(stateId, liveId, StringComparison.Ordinal))
                return Deny(
                    "حالة المزامنة المحفوظة تخص سلالة قاعدة أخرى غير "
                    + "قاعدة الشركة «" + current.Name
                    + "» الحية؛ توقفت المزامنة حتى لا تختلط حالة "
                    + "شركة بقاعدة غيرها.");
            bool requiresIdentityAdoption = liveId == null;
            if (requiresIdentityAdoption
                && operation == CompanySyncOperation.Use)
                return Deny(
                    "قاعدة الشركة «" + current.Name + "» بلا هوية "
                    + "سلالة مؤكدة بعد؛ اربطها صراحة من اتصال "
                    + "المزامنة أولًا حتى لا تُعتمد قاعدة مجهولة صامتًا.");

            string? account = NormalizeAccount(connectedAccountId);
            if (account == null)
                return Deny(
                    "هوية حساب Google المتصل غير مؤكدة؛ توقفت "
                    + "المزامنة فشلًا مغلقًا حتى لا تزامن شركة «"
                    + current.Name + "» لحساب لا نعرفه.");

            string? boundAccount = NormalizeAccount(
                current.BoundSyncAccountId);
            if (boundAccount != null
                && !string.Equals(boundAccount, account,
                    StringComparison.OrdinalIgnoreCase))
                return Deny(
                    "الحساب المتصل ليس حساب مزامنة الشركة «"
                    + current.Name + "» المربوط؛ توقفت المزامنة "
                    + "حتى لا تذهب قاعدتها إلى حساب شركة أخرى. "
                    + "اتصل بحساب هذه الشركة، أو افصل ربطها صراحة "
                    + "من واجهة الشركات إن كان تغيير الحساب مقصودًا.");

            CompanyProfile? otherOwner = companies.FirstOrDefault(c =>
                !string.Equals(c.Id, current.Id,
                    StringComparison.OrdinalIgnoreCase)
                && string.Equals(NormalizeAccount(c.BoundSyncAccountId),
                    account, StringComparison.OrdinalIgnoreCase));
            if (otherOwner != null)
                return Deny(
                    "الحساب المتصل مربوط أصلًا بالشركة «"
                    + otherOwner.Name + "»؛ لن تزامن الشركة «"
                    + current.Name + "» إلى حساب شركة أخرى. "
                    + "استخدم حسابًا مستقلًا لها أو افصل ربط "
                    + "الأخرى صراحة بقرار واعٍ.");

            if (!string.IsNullOrWhiteSpace(actualRemoteFolderName)
                && !string.Equals(actualRemoteFolderName.Trim(),
                    current.RemoteFolderName,
                    StringComparison.OrdinalIgnoreCase))
                return Deny(
                    "مجلد Drive المستخدم «"
                    + actualRemoteFolderName.Trim()
                    + "» ليس مجلد الشركة «" + current.Name
                    + "» المسجل «" + current.RemoteFolderName
                    + "»؛ توقفت المزامنة حتى لا تختلط نسخ الشركات.");

            if (boundAccount == null
                && operation == CompanySyncOperation.Use)
                return new CompanySyncDecision(
                    false,
                    "الشركة «" + current.Name + "» غير مربوطة بحساب "
                    + "مزامنة بعد؛ اتصل بحسابها صراحة أولًا فيُربط "
                    + "بها، ثم زامن.",
                    RequiresBinding: true,
                    RequiresIdentityAdoption: requiresIdentityAdoption);

            return new CompanySyncDecision(
                true,
                boundAccount == null
                    ? "اتصال صريح: سيُربط هذا الحساب بالشركة «"
                      + current.Name + "» وحدها."
                    : "حساب وهوية ومجلد الشركة «" + current.Name
                      + "» متطابقة.",
                RequiresBinding: boundAccount == null,
                RequiresIdentityAdoption: requiresIdentityAdoption);
        }

        /// <summary>نفس الفحص رميًا عند الرفض، لحدود الخدمات.</summary>
        public static CompanySyncDecision EnsureAllowed(
            IReadOnlyList<CompanyProfile> companies,
            CompanyProfile? current,
            string? processCompanyId,
            string? liveDatabasePath,
            string? liveDatabaseId,
            string? connectedAccountId,
            string? syncStateDatabaseId,
            CompanySyncOperation operation,
            string? actualRemoteFolderName = null)
        {
            CompanySyncDecision decision = Evaluate(
                companies, current, processCompanyId, liveDatabasePath,
                liveDatabaseId, connectedAccountId, syncStateDatabaseId,
                operation, actualRemoteFolderName);
            if (!decision.Allowed)
                throw new InvalidOperationException(decision.Reason);
            return decision;
        }

        private static string? Clean(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string? NormalizeAccount(string? accountId)
        {
            string? clean = Clean(accountId);
            if (clean == null)
                return null;
            return clean.Contains('@')
                ? clean.ToLowerInvariant() : clean;
        }

        // تطابق بالمكان الفعلي بعد حل الروابط: قاعدة حية
        // عبر junction إلى قاعدة الشركة هي قاعدتها، ورابط
        // إلى قاعدة أخرى ليست هي ولو تشابه الشكل
        private static bool PathsEqual(string first, string second) =>
            DataMigration.PathsEqualActual(first, second);
    }
}
