using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// قرار حارس الرفع قبل أي مزامنة صاعدة إلى السحابة.
    /// </summary>
    public enum SyncGuardDecision
    {
        /// <summary>الرفع آمن: النسخة المحلية سليلة مؤكدة لنسخة السحابة أو لا توجد نسخة سحابية أصلًا.</summary>
        AllowUpload,

        /// <summary>المحلي والسحابة متطابقان بالبصمة، لا شيء يُرفع ولا يُنزَّل.</summary>
        UpToDate,

        /// <summary>السحابة أحدث والمحلي لم يتغير عن الأصل: نزّل السحابة ولا ترفع.</summary>
        DownloadRemote,

        /// <summary>الطرفان تباعدا أو الحالة غير معروفة بما يكفي: أوقف الرفع وادمج/اعرض تعارضًا.</summary>
        MergeOrConflict,

        /// <summary>السحابة أحدث من المحلي (جيلًا أو محتوى): الرفع ممنوع منعًا باتًا لأنه سيمحو بيانات أحدث.</summary>
        BlockRemoteNewer,
    }

    /// <summary>
    /// مدخلات حارس الرفع. كل البصمات بصمات محتوى (SHA-256 مثلًا) تُقارن دون حساسية لحالة الأحرف.
    /// </summary>
    /// <remarks>
    /// قاعدة تصميم مقصودة بعد حادثة 2026-12-13: لا تُستخدم حالة المزامنة المحفوظة
    /// (<see cref="LastSyncedLocalHash"/>) أبدًا لتبرير الرفع؛ تُستخدم فقط في الاتجاه الآمن
    /// (إثبات أن المحلي لم يتغير منذ آخر مزامنة فيُسمح بالتنزيل). والجيل (generation)
    /// المحلي الأكبر وحده لا يبرّر الرفع أيضًا: الجيل عدّاد يُحجز محليًا وقد تحمله نسخة
    /// مستعادة أو فرع تباعد عن نسخة درايف الحالية، فلا يثبت أن المحلي سليلها. الرفع
    /// لا يُبرَّر إلا بإثبات بالبصمة أن نسخة السحابة الحالية هي الأصل المتفق عليه نفسه
    /// (لم تتغير منذ الاتفاق) والمحلي معدَّل عنها، مع فحص احتواء الصفوف عند غياب الأجيال.
    /// </remarks>
    public sealed record SyncGuardInput
    {
        /// <summary>بصمة محتوى القاعدة المحلية الحالية، أو null إن لم توجد قاعدة محلية.</summary>
        public string? LocalHash { get; init; }

        /// <summary>بصمة محتوى نسخة السحابة الحالية الفعلية، أو null إن لم توجد نسخة على السحابة.</summary>
        public string? RemoteHash { get; init; }

        /// <summary>بصمة آخر أصل مشترك معروف بين المحلي والسحابة، أو null إن فُقدت الحالة.</summary>
        public string? AncestorHash { get; init; }

        /// <summary>
        /// بصمة المحلي كما سُجّلت في sync-state عند آخر مزامنة ناجحة.
        /// لا تُبرّر الرفع أبدًا (قد تكون حالة قديمة كاذبة — هذا كان سبب الحادثة)؛
        /// تُستخدم فقط لإثبات أن المحلي لم يتغير فيُختار التنزيل بدل التعارض.
        /// </summary>
        public string? LastSyncedLocalHash { get; init; }

        /// <summary>جيل القاعدة المحلية (عدّاد متزايد داخل القاعدة)، أو null في النسخ القديمة (legacy).</summary>
        public long? LocalGeneration { get; init; }

        /// <summary>جيل نسخة السحابة الحالية، أو null إن كان غير معروف/legacy.</summary>
        public long? RemoteGeneration { get; init; }

        /// <summary>جيل الأصل المشترك، أو null إن كان غير معروف.</summary>
        public long? AncestorGeneration { get; init; }

        /// <summary>
        /// هل محتوى السحابة الحالي معروف ومتحقق منه (نُزّل وفُحص، أو بصمته مطابقة لآخر محتوى معروف)؟
        /// false تعني أن على السحابة محتوى لم نتحقق منه بعد، فلا رفع فوقه ولا تنزيل أعمى منه
        /// ما لم تثبت البصمة أو الأجيال العلاقة بيقين.
        /// </summary>
        public bool RemoteKnown { get; init; }

        /// <summary>
        /// هل تفتقد النسخة المحلية صفوفًا موجودة في الأصل؟ (نتيجة
        /// <see cref="SyncUploadGuard.HasMissingAncestorRows"/>). true تعني أن المحلي نسخة
        /// قديمة/ناقصة ورفعها فوق سحابة مطابقة للأصل سيمحو تلك الصفوف.
        /// </summary>
        public bool LocalMissingAncestorRows { get; init; }

        /// <summary>
        /// هل بيانات المستخدم المحلية مطابقة للأصل رغم اختلاف بصمة المحتوى
        /// بسبب ترحيل مخطط/ختم جيل فقط؟ (نتيجة SyncDataComparison).
        /// true مع سحابة أحدث جيلًا تعني: تنزيل تلقائي آمن لا تعارض يدوي،
        /// لأن لا شغل محليًا يُفقد. لا تبرّر رفعًا أبدًا.
        /// </summary>
        public bool LocalDataUnchangedSinceAncestor { get; init; }
    }

    /// <summary>نتيجة تقييم الحارس: القرار وسببه بالعربية جاهز للعرض/التسجيل.</summary>
    public sealed record SyncGuardResult(SyncGuardDecision Decision, string Reason)
    {
        /// <summary>اختصار: هل الرفع مسموح؟</summary>
        public bool IsUploadAllowed => Decision == SyncGuardDecision.AllowUpload;

        public void Deconstruct(out SyncGuardDecision decision, out string reason)
        {
            decision = Decision;
            reason = Reason;
        }
    }

    /// <summary>جدول في الأصل تفتقد النسخة المحلية صفوفًا منه، وعدد الصفوف المفقودة.</summary>
    public sealed record MissingAncestorRowsInfo(string TableName, long MissingRowCount);

    /// <summary>
    /// حارس منع الرفع الأعمى فوق نسخة سحابية أحدث.
    /// </summary>
    /// <remarks>
    /// الدافع: حادثة 2026-12-13 — رُفعت نسخة كاملة إلى Drive ثم بعد 16 ثانية رُفعت فوقها
    /// نسخة محلية قديمة، لأن قرار الرفع اعتمد على علمَي localChanged/remoteChanged من
    /// sync-state المحفوظة بدل مقارنة المحتوى الفعلي الحالي للسحابة بالأصل والمحلي.
    /// هذا الحارس قرار نقي (pure) بلا أي وصول للشبكة أو القرص في <see cref="Evaluate"/>:
    /// المستدعي يجلب بصمة السحابة الفعلية الحالية (وأجيالها إن وُجدت) ويمررها هنا،
    /// ولا يرفع إلا إذا كان القرار <see cref="SyncGuardDecision.AllowUpload"/>.
    /// </remarks>
    public static class SyncUploadGuard
    {
        private static bool HashEquals(string? a, string? b) =>
            a is not null && b is not null &&
            string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

        private static bool HasHash(string? hash) => !string.IsNullOrWhiteSpace(hash);

        /// <summary>
        /// يقيّم هل يجوز رفع النسخة المحلية فوق نسخة السحابة الحالية.
        /// القواعد بالترتيب: لا سحابة ⇒ رفع؛ تطابق ⇒ محدَّث؛ أجيال معروفة تحسم؛
        /// وإلا مقارنة ثلاثية بالبصمات مع الأصل، وأي غموض ⇒ تعارض لا رفع.
        /// </summary>
        public static SyncGuardResult Evaluate(SyncGuardInput input)
        {
            ArgumentNullException.ThrowIfNull(input);

            string? local = HasHash(input.LocalHash) ? input.LocalHash : null;
            string? remote = HasHash(input.RemoteHash) ? input.RemoteHash : null;
            string? ancestor = HasHash(input.AncestorHash) ? input.AncestorHash : null;

            // لا محلي ولا سحابة: لا شيء يُفعل.
            if (local is null && remote is null)
                return new(SyncGuardDecision.UpToDate, "لا توجد نسخة محلية ولا نسخة سحابية؛ لا شيء للمزامنة.");

            // لا سحابة: أول رفع آمن دائمًا (لا شيء يُمحى).
            if (remote is null)
                return new(SyncGuardDecision.AllowUpload, "لا توجد نسخة على السحابة؛ الرفع الأول آمن.");

            // لا محلي والسحابة موجودة: تنزيل.
            if (local is null)
                return new(SyncGuardDecision.DownloadRemote, "لا توجد نسخة محلية والسحابة موجودة؛ يُنزَّل محتوى السحابة.");

            // تطابق المحتوى بالبصمة: محدَّث مهما قالت الحالة المحفوظة.
            if (HashEquals(local, remote))
                return new(SyncGuardDecision.UpToDate, "النسخة المحلية مطابقة لنسخة السحابة بالبصمة؛ لا رفع ولا تنزيل.");

            bool generationsKnown = input.LocalGeneration.HasValue && input.RemoteGeneration.HasValue;

            if (generationsKnown)
            {
                long localGen = input.LocalGeneration!.Value;
                long remoteGen = input.RemoteGeneration!.Value;

                // محلي أقدم جيلًا من السحابة: منع مطلق للرفع — هذه هي الحادثة
                // بعينها لو تكررت بأجيال. لكن المنع لا يعني تعارضًا يدويًا:
                // إن لم تتغير بيانات المستخدم محليًا عن الأصل (اختلاف البصمة
                // من ترحيل مخطط/ختم فقط) فالتنزيل التلقائي آمن ولا يفقد شغلًا.
                if (localGen < remoteGen)
                {
                    bool localUnchanged = input.LocalDataUnchangedSinceAncestor
                        || (ancestor is not null && HashEquals(local, ancestor));
                    if (localUnchanged && input.RemoteKnown)
                        return new(SyncGuardDecision.DownloadRemote,
                            $"جيل السحابة ({remoteGen}) أحدث من المحلي ({localGen}) وبيانات هذا الجهاز لم تتغير عن آخر اتفاق؛ " +
                            "تُنزَّل نسخة السحابة وتُطبَّق تلقائيًا دون تعارض يدوي.");
                    return new(SyncGuardDecision.BlockRemoteNewer,
                        $"جيل النسخة المحلية ({localGen}) أقدم من جيل السحابة ({remoteGen})؛ الرفع ممنوع لأنه سيمحو بيانات أحدث على السحابة.");
                }

                // محلي أقدم من الأصل نفسه: نسخة مسترجعة قديمة، لا تُرفع فوق أي شيء.
                if (input.AncestorGeneration.HasValue && localGen < input.AncestorGeneration.Value)
                    return new(SyncGuardDecision.BlockRemoteNewer,
                        $"جيل النسخة المحلية ({localGen}) أقدم من جيل الأصل المشترك ({input.AncestorGeneration.Value})؛ النسخة المحلية قديمة والرفع ممنوع.");

                // محلي أحدث جيلًا وحده لا يثبت أنه سليل نسخة درايف الحالية:
                // الجيل يُحجز في الحي بعد كل اتفاق (G+1) وقد تتقدم نسخة مستعادة
                // أو فرع متباعد بأجيال دون أن يمر بنسخة درايف الحالية أصلًا،
                // فرفعه فوقها يمحو ما أضافه جهاز آخر. الإثبات الوحيد المقبول:
                // بصمة نسخة السحابة الحالية هي بصمة الأصل المتفق عليه نفسه،
                // أي لم تتغير السحابة منذ الاتفاق والمحلي تعديل لاحق لها —
                // عندها فقط يكون الحذف المحلي حذفًا مشروعًا لا نسخة ناقصة.
                if (localGen > remoteGen)
                {
                    if (ancestor is not null && HashEquals(remote, ancestor))
                        return new(SyncGuardDecision.AllowUpload,
                            $"جيل النسخة المحلية ({localGen}) أحدث من جيل السحابة ({remoteGen}) وبصمة السحابة مطابقة للأصل المتفق عليه؛ " +
                            "السحابة لم تتغير منذ الاتفاق والمحلي سليل مؤكد لها، والرفع آمن.");

                    if (ancestor is not null && HashEquals(local, ancestor))
                    {
                        if (!input.RemoteKnown)
                            return new(SyncGuardDecision.MergeOrConflict,
                                "النسخة المحلية مطابقة للأصل لكن محتوى السحابة الحالي غير معروف/غير متحقق منه؛ يُفحص محتوى السحابة قبل أي تنزيل أو رفع.");
                        return new(SyncGuardDecision.DownloadRemote,
                            "النسخة المحلية مطابقة للأصل والسحابة تغيّرت عنه؛ الجيل المحلي الأكبر مجرد حجز محلي لا يبرّر الرفع، فيُنزَّل محتوى السحابة ولا يُرفع شيء.");
                    }

                    return new(SyncGuardDecision.MergeOrConflict,
                        $"جيل النسخة المحلية ({localGen}) أكبر من جيل السحابة ({remoteGen})، لكن الجيل الأكبر وحده لا يثبت أن المحلي سليل نسخة درايف الحالية " +
                        (ancestor is null
                            ? "ولا يوجد أصل معروف تُقارن به بصمة السحابة؛ "
                            : "وبصمة السحابة مختلفة عن الأصل المتفق عليه؛ ") +
                        "يُوقف الرفع ويُدمج الطرفان أو يُحسم التعارض حتى لا تُمحى بيانات درايف الحالية.");
                }

                // جيلان متساويان وبصمتان مختلفتان: الحسم بمقارنة الأصل.
                if (ancestor is null)
                    return new(SyncGuardDecision.MergeOrConflict,
                        "الجيلان متساويان لكن البصمتين مختلفتان ولا يوجد أصل معروف للمقارنة؛ يُوقف الرفع ويُدمج/يُعرض تعارض.");

                if (HashEquals(remote, ancestor))
                {
                    // السحابة لم تتغير عن الأصل والمحلي تغيّر بنفس الجيل:
                    // إن كان المحلي ناقص صفوف الأصل فهو نسخة قديمة متنكرة، لا تعديل مشروع.
                    if (input.LocalMissingAncestorRows)
                        return new(SyncGuardDecision.BlockRemoteNewer,
                            "السحابة مطابقة للأصل لكن النسخة المحلية تفتقد صفوفًا موجودة في الأصل؛ المحلي نسخة قديمة ناقصة والرفع ممنوع.");
                    return new(SyncGuardDecision.AllowUpload,
                        "السحابة مطابقة للأصل والنسخة المحلية معدَّلة ولا تفتقد صفوفًا من الأصل؛ الرفع آمن.");
                }

                if (HashEquals(local, ancestor))
                {
                    if (!input.RemoteKnown)
                        return new(SyncGuardDecision.MergeOrConflict,
                            "النسخة المحلية مطابقة للأصل لكن محتوى السحابة الحالي غير معروف/غير متحقق منه؛ يُفحص محتوى السحابة قبل أي تنزيل أو رفع.");
                    return new(SyncGuardDecision.DownloadRemote,
                        "النسخة المحلية مطابقة للأصل والسحابة تغيّرت؛ يُنزَّل محتوى السحابة ولا يُرفع شيء.");
                }

                return new(SyncGuardDecision.MergeOrConflict,
                    "الجيلان متساويان والطرفان مختلفان عن الأصل؛ تباعد حقيقي يحتاج دمجًا أو حسم تعارض، والرفع ممنوع.");
            }

            // ===== مسار legacy: الأجيال غير معروفة (أو معروفة جزئيًا) =====
            // هنا لا ثقة إلا بالبصمات الفعلية وفحص احتواء الصفوف؛ sync-state لا تبرر رفعًا أبدًا.

            if (ancestor is not null)
            {
                if (HashEquals(remote, ancestor))
                {
                    // السحابة هي الأصل نفسه بالبصمة (محتوى معروف يقينًا ولو قال RemoteKnown غير ذلك)
                    // والمحلي مختلف عنها: إما تعديل مشروع أو نسخة قديمة ناقصة — فحص الصفوف يحسم.
                    if (input.LocalMissingAncestorRows)
                        return new(SyncGuardDecision.BlockRemoteNewer,
                            "السحابة مطابقة للأصل لكن النسخة المحلية تفتقد صفوفًا موجودة في الأصل؛ المحلي نسخة قديمة ناقصة ورفعها سيمحو صفوفًا كاملة، فالرفع ممنوع.");
                    return new(SyncGuardDecision.AllowUpload,
                        "السحابة مطابقة للأصل والنسخة المحلية معدَّلة ولا تفتقد صفوفًا من الأصل؛ الرفع آمن.");
                }

                // من هنا السحابة مختلفة عن الأصل وعن المحلي (التطابق عولج أعلاه).
                if (!input.RemoteKnown)
                    return new(SyncGuardDecision.MergeOrConflict,
                        "محتوى السحابة الحالي غير معروف/غير متحقق منه ومختلف عن الأصل والمحلي؛ الرفع ممنوع حتى يُفحص محتوى السحابة ويُدمج أو يُحسم التعارض.");

                if (HashEquals(local, ancestor))
                    return new(SyncGuardDecision.DownloadRemote,
                        "النسخة المحلية مطابقة للأصل والسحابة تغيّرت؛ يُنزَّل محتوى السحابة ولا يُرفع شيء.");

                return new(SyncGuardDecision.MergeOrConflict,
                    "الطرفان مختلفان عن الأصل وعن بعضهما؛ تباعد حقيقي يحتاج دمجًا أو حسم تعارض، والرفع ممنوع.");
            }

            // لا أصل معروف والسحابة مختلفة عن المحلي (حالة مفقودة/legacy بلا مرجع):
            // لا رفع أبدًا — حتى لو طابقت بصمة السحابة ما في sync-state، فالحالة قد تكون كاذبة
            // (هذا بالضبط ما حدث في الحادثة). الاستثناء الوحيد الآمن: إثبات أن المحلي لم يتغير
            // منذ آخر مزامنة، فالتنزيل لا يفقد شيئًا.
            if (HashEquals(local, input.LastSyncedLocalHash))
                return new(SyncGuardDecision.DownloadRemote,
                    "لا يوجد أصل معروف، لكن النسخة المحلية لم تتغير منذ آخر مزامنة والسحابة مختلفة؛ التنزيل آمن ولا يُرفع شيء.");

            return new(SyncGuardDecision.MergeOrConflict,
                "لا يوجد أصل معروف والسحابة مختلفة عن النسخة المحلية؛ الحالة مفقودة والرفع الأعمى ممنوع — يُفحص المحتوى ويُدمج أو يُحسم التعارض.");
        }

        // ===== فحص احتواء الصفوف (SQLite، قراءة فقط) =====

        /// <summary>جداول داخلية لا تُقارن: بيانات المزامنة نفسها ليست بيانات مستخدم.</summary>
        private static readonly HashSet<string> ExcludedTables =
            new(StringComparer.OrdinalIgnoreCase) { "_SyncMeta", "_MergeConflicts" };

        /// <summary>
        /// هل تفتقد النسخة المحلية صفوفًا موجودة في الأصل؟
        /// تُقارن جداول المستخدم ذات المفتاح الأساسي (PK) بمفاتيح الصفوف نفسها،
        /// وتُستبعد جداول <c>_SyncMeta</c> و<c>_MergeConflicts</c> و<c>sqlite_*</c>.
        /// </summary>
        /// <remarks>
        /// <para>قراءة فقط تمامًا: تُفتح القاعدتان بـ Mode=ReadOnly وPooling=False ولا يُكتب فيهما شيء.</para>
        /// <para>جداول بلا PK: تُقارن بعدد الصفوف فقط (محلي أقل من الأصل ⇒ مفقود) — مقارنة أضعف
        /// موثقة هنا صراحة؛ جداول التطبيق الأساسية كلها ذات PK فلا يمسّ هذا القيد البيانات المهمة.</para>
        /// <para>صفوف PK فيه مكوّن NULL (مسموح في SQLite لغير INTEGER PRIMARY KEY): تُقارن بالعدد
        /// بين الأصل والمحلي لأن المطابقة بالمفتاح غير ممكنة.</para>
        /// <para>جدول موجود في الأصل وغائب محليًا وبه صفوف، أو عمود PK غائب محليًا (انحراف مخطط)،
        /// أو ملف أصل/محلي غير موجود أصلًا: كلها تُعيد true — فشل آمن (fail-safe) يمنع الرفع
        /// بدل السماح الأعمى، وعلى المستدعي تسجيل السبب عبر <see cref="FindMissingAncestorRows"/>.</para>
        /// <para>ملحوظة: حذف مشروع لصفوف من نسخة محلية معدَّلة سيظهر هنا «مفقودًا» أيضًا؛
        /// لهذا لا يُستخدم هذا الفحص وحده إلا في مسار legacy/الجيل المتساوي حيث لا دليل آخر
        /// يميّز الحذف المشروع من النسخة القديمة الناقصة — والمنع الآمن خير من محو بيانات.</para>
        /// </remarks>
        public static bool HasMissingAncestorRows(string ancestorPath, string localPath) =>
            FindMissingAncestorRows(ancestorPath, localPath, earlyExit: true).Count > 0;

        /// <summary>
        /// تفصيل <see cref="HasMissingAncestorRows"/>: كل جدول أصل تفتقد النسخة المحلية صفوفًا منه
        /// وعدد الصفوف المفقودة، للتسجيل والعرض على المستخدم. قائمة فارغة تعني الاحتواء كاملًا.
        /// </summary>
        public static IReadOnlyList<MissingAncestorRowsInfo> FindMissingAncestorRows(
            string ancestorPath, string localPath) =>
            FindMissingAncestorRows(ancestorPath, localPath, earlyExit: false);

        private static IReadOnlyList<MissingAncestorRowsInfo> FindMissingAncestorRows(
            string ancestorPath, string localPath, bool earlyExit)
        {
            if (string.IsNullOrWhiteSpace(ancestorPath))
                throw new ArgumentException("مسار قاعدة الأصل فارغ.", nameof(ancestorPath));
            if (string.IsNullOrWhiteSpace(localPath))
                throw new ArgumentException("مسار القاعدة المحلية فارغ.", nameof(localPath));

            var missing = new List<MissingAncestorRowsInfo>();

            // فشل آمن: بلا ملف أصل أو محلي لا يمكن إثبات الاحتواء، فلا رفع.
            if (!File.Exists(ancestorPath) || !File.Exists(localPath))
            {
                missing.Add(new MissingAncestorRowsInfo("(ملف مفقود)", 1));
                return missing;
            }

            using var ancestor = OpenReadOnly(ancestorPath);
            using var local = OpenReadOnly(localPath);

            foreach (string table in GetUserTables(ancestor))
            {
                long missingCount = CountMissingRows(ancestor, local, table);
                if (missingCount > 0)
                {
                    missing.Add(new MissingAncestorRowsInfo(table, missingCount));
                    if (earlyExit)
                        return missing;
                }
            }

            return missing;
        }

        private static SqliteConnection OpenReadOnly(string path)
        {
            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            };
            var connection = new SqliteConnection(builder.ConnectionString);
            connection.Open();
            return connection;
        }

        private static List<string> GetUserTables(SqliteConnection connection)
        {
            var tables = new List<string>();
            using var cmd = connection.CreateCommand();
            cmd.CommandText =
                "SELECT name FROM sqlite_master WHERE type = 'table' " +
                "AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\' ORDER BY name;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                string name = reader.GetString(0);
                if (!ExcludedTables.Contains(name))
                    tables.Add(name);
            }
            return tables;
        }

        private static bool TableExists(SqliteConnection connection, string table)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
            cmd.Parameters.AddWithValue("$name", table);
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
        }

        /// <summary>أعمدة المفتاح الأساسي مرتبة بترتيبها داخل المفتاح، أو قائمة فارغة إن لم يوجد PK.</summary>
        private static List<string> GetPrimaryKeyColumns(SqliteConnection connection, string table)
        {
            var pk = new List<(int Ordinal, string Column)>();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info({QuoteIdentifier(table)});";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                // table_info: cid, name, type, notnull, dflt_value, pk (0 = ليس جزءًا من PK)
                int pkOrdinal = reader.GetInt32(5);
                if (pkOrdinal > 0)
                    pk.Add((pkOrdinal, reader.GetString(1)));
            }
            return pk.OrderBy(p => p.Ordinal).Select(p => p.Column).ToList();
        }

        private static HashSet<string> GetColumnNames(SqliteConnection connection, string table)
        {
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info({QuoteIdentifier(table)});";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                columns.Add(reader.GetString(1));
            return columns;
        }

        private static long CountRows(SqliteConnection connection, string table)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM {QuoteIdentifier(table)};";
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        private static long CountMissingRows(SqliteConnection ancestor, SqliteConnection local, string table)
        {
            long ancestorCount = CountRows(ancestor, table);
            if (ancestorCount == 0)
                return 0;

            // جدول الأصل غائب محليًا وبه بيانات: كل صفوفه مفقودة.
            if (!TableExists(local, table))
                return ancestorCount;

            List<string> pkColumns = GetPrimaryKeyColumns(ancestor, table);

            // بلا PK: مقارنة عدد فقط (موثقة في ملخص الدالة العامة).
            if (pkColumns.Count == 0)
            {
                long localCount = CountRows(local, table);
                return localCount < ancestorCount ? ancestorCount - localCount : 0;
            }

            // انحراف مخطط: عمود PK غير موجود محليًا ⇒ لا يمكن إثبات الاحتواء ⇒ فشل آمن.
            HashSet<string> localColumns = GetColumnNames(local, table);
            if (pkColumns.Any(c => !localColumns.Contains(c)))
                return ancestorCount;

            var (localKeys, localNullKeyRows) = LoadPrimaryKeys(local, table, pkColumns);
            var (ancestorKeys, ancestorNullKeyRows) = LoadPrimaryKeys(ancestor, table, pkColumns);

            long missing = ancestorKeys.Count(key => !localKeys.Contains(key));
            if (ancestorNullKeyRows > localNullKeyRows)
                missing += ancestorNullKeyRows - localNullKeyRows;
            return missing;
        }

        private static (HashSet<string> Keys, long NullKeyRows) LoadPrimaryKeys(
            SqliteConnection connection, string table, IReadOnlyList<string> pkColumns)
        {
            string columnList = string.Join(", ", pkColumns.Select(QuoteIdentifier));
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT {columnList} FROM {QuoteIdentifier(table)};";

            var keys = new HashSet<string>(StringComparer.Ordinal);
            long nullKeyRows = 0;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var sb = new StringBuilder();
                bool hasNull = false;
                for (int i = 0; i < pkColumns.Count; i++)
                {
                    object value = reader.GetValue(i);
                    if (value is DBNull)
                    {
                        hasNull = true;
                        break;
                    }
                    AppendKeyPart(sb, value);
                }

                if (hasNull)
                    nullKeyRows++;
                else
                    keys.Add(sb.ToString());
            }
            return (keys, nullKeyRows);
        }

        /// <summary>
        /// تسلسل قيمة PK مع وسم نوع وطول، حتى لا تتصادم قيم مختلفة (مثل النص "1" والعدد 1،
        /// أو مكوّنات مركبة تلتبس حدودها).
        /// </summary>
        private static void AppendKeyPart(StringBuilder sb, object value)
        {
            switch (value)
            {
                case long l:
                    sb.Append('I').Append(l.ToString(CultureInfo.InvariantCulture)).Append(';');
                    break;
                case double d:
                    sb.Append('R')
                      .Append(BitConverter.DoubleToInt64Bits(d).ToString(CultureInfo.InvariantCulture))
                      .Append(';');
                    break;
                case string s:
                    sb.Append('T').Append(s.Length.ToString(CultureInfo.InvariantCulture))
                      .Append(':').Append(s).Append(';');
                    break;
                case byte[] blob:
                    sb.Append('B').Append(Convert.ToHexString(blob)).Append(';');
                    break;
                default:
                    string text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
                    sb.Append('T').Append(text.Length.ToString(CultureInfo.InvariantCulture))
                      .Append(':').Append(text).Append(';');
                    break;
            }
        }

        private static string QuoteIdentifier(string identifier) =>
            "\"" + identifier.Replace("\"", "\"\"") + "\"";
    }
}
