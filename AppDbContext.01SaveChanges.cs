// لقطات حالة القيود وحارس الحفظ المتزامن وغير المتزامن والتخلص من المعلّق.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using System.IO;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Models.Quantity;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew
{
    public partial class AppDbContext
    {

        // ---------- سجل تدقيق تغييرات البيانات (بند 6) ----------
        // الالتقاط قبل الحفظ (قيم قديمة)، والكتابة في معاملة
        // الحفظ نفسها بعد توليد مفاتيح الصفوف: لا تغيير مالي
        // بلا سطر تدقيق، وفشل السطر يراجع التغيير كله.
        //
        // إصلاحا مراجعة سند (2026-12-23):
        // (3) الحفظ على مرحلتين بـacceptAllChangesOnSuccess:false
        //     وحده كان يعيد إدراج الصفوف في المرحلة الثانية
        //     (الكيان يبقى Added ومفتاحه المولّد لا يصل إليه قبل
        //     AcceptAllChanges). الآن: لقطة حالات قبل الحفظ، ثم
        //     قبول داخلي بعد مرحلة البيانات (تنتشر المفاتيح
        //     الحقيقية لسطر التدقيق ولا تُدرج الصفوف ثانية)، ثم
        //     مرحلة أسطر التدقيق. إن طلب المستدعي false تُستعاد
        //     حالات ما قبل الحفظ (Added/Modified بقيمها الأصلية/
        //     Deleted) بعد الالتزام فيبقى عقده مع EF كما هو:
        //     عليه AcceptAllChanges بنفسه، وحفظ ثانٍ قبل القبول
        //     خطأ مفتاح مكرر صريح كما في EF الأصلي لا إدراج صامت
        //     مكرر. عند فشل/تراجع معاملتنا الخاصة يُنظَّف
        //     المتعقّب (DiscardPendingChanges، موجة مقارنة
        //     2026-12-26) فلا تُكتب عملية فاشلة مع حفظ لاحق
        //     على سياق طويل العمر؛ الاستعادة تبقى لمعاملة
        //     خارجية يملكها المستدعي وحده.
        // (4) قفل عملية واحد (SemaphoreSlim) للمسارين المتزامن
        //     وغير المتزامن معًا — قفلان منفصلان كانا يسمحان
        //     لحفظ متزامن وآخر غير متزامن بحساب التسلسل نفسه.
        //     التداخل المسموح لنفس السياق فقط (مالك القفل في
        //     AsyncLocal)؛ سياق آخر متداخل داخل حفظ جارٍ على
        //     الخيط نفسه سينتظر — لا مسار قائم يفعل ذلك.
        //     الانتظارات الداخلية ConfigureAwait(false) حتى لا
        //     يتعطل المسار غير المتزامن على خيط واجهة ينتظر
        //     القفل في حفظ متزامن.
        private static readonly System.Threading.SemaphoreSlim
            AuditSaveGate = new(1, 1);
        private static readonly System.Threading.AsyncLocal<AppDbContext?>
            AuditSaveOwner = new();

        /// <summary>لقطة حالة كيان قبل الحفظ لاستعادتها عند false/الفشل.</summary>
        private sealed class EntryStateSnapshot
        {
            public EntityEntry Entry = null!;
            public EntityState State;
            public PropertyValues OriginalValues = null!;
            public bool[] ModifiedFlags = Array.Empty<bool>();
        }

        private System.Collections.Generic.List<EntryStateSnapshot>
            SnapshotEntryStates() =>
            ChangeTracker.Entries()
                .Where(e => e.State is EntityState.Added
                    or EntityState.Modified or EntityState.Deleted)
                .Select(e => new EntryStateSnapshot
                {
                    Entry = e,
                    State = e.State,
                    OriginalValues = e.OriginalValues.Clone(),
                    ModifiedFlags = e.Properties
                        .Select(p => p.IsModified).ToArray()
                })
                .ToList();

        private static void RestoreEntryStates(
            System.Collections.Generic.List<EntryStateSnapshot> snapshots)
        {
            foreach (var snapshot in snapshots)
            {
                var entry = snapshot.Entry;
                switch (snapshot.State)
                {
                    case EntityState.Added:
                        // المفتاح المولّد الحقيقي باقٍ في الكيان؛
                        // قبول المستدعي يحوّله Unchanged
                        entry.State = EntityState.Added;
                        break;
                    case EntityState.Deleted:
                        entry.State = EntityState.Deleted;
                        break;
                    case EntityState.Modified:
                        entry.State = EntityState.Modified;
                        entry.OriginalValues
                            .SetValues(snapshot.OriginalValues);
                        var properties = entry.Properties.ToList();
                        for (int i = 0;
                             i < properties.Count
                             && i < snapshot.ModifiedFlags.Length;
                             i++)
                            properties[i].IsModified =
                                snapshot.ModifiedFlags[i];
                        break;
                }
            }
        }

        private void DetachUnsavedAuditDrafts(
            System.Collections.Generic.List<DataAuditService.Draft> drafts)
        {
            // أسطر تدقيق لم تُحفظ لا تبقى معلقة لتُكتب في
            // حفظ لاحق بلا تغييرها
            foreach (var draft in drafts)
                if (Entry(draft.Audit).State == EntityState.Added)
                    Entry(draft.Audit).State = EntityState.Detached;
        }

        /// <summary>
        /// تنظيف متعقّب التغييرات بعد تراجع/فشل كتابة فعلي:
        /// المضاف يُفصل، والمعدَّل/المحذوف تُستعاد قيمه الأصلية
        /// ويصير Unchanged. بلا هذا تبقى عملية «فاشلة» معلّقة
        /// على سياق طويل العمر (صفحة فواتير الشراء بسياق ثابت
        /// مثلًا) فتُكتب جزئيًا مع أول حفظ لاحق ناجح لعمل آخر.
        /// يُستدعى تلقائيًا عند فشل حفظ بلا معاملة خارجية (التراجع
        /// الضمني/معاملتنا الخاصة)، ويدويًا من المستدعي بعد
        /// Rollback لمعاملته الخارجية. إعادة المحاولة بعد إصلاح
        /// السبب تكون بإعادة الإضافة/التعديل صراحة من الشاشة،
        /// لا ببقاء الحالة معلّقة.
        /// </summary>
        public void DiscardPendingChanges()
        {
            ChangeTracker.DetectChanges();
            foreach (var entry in ChangeTracker.Entries().ToList())
            {
                switch (entry.State)
                {
                    case EntityState.Added:
                        entry.State = EntityState.Detached;
                        break;
                    case EntityState.Modified:
                    case EntityState.Deleted:
                        entry.CurrentValues
                            .SetValues(entry.OriginalValues);
                        entry.State = EntityState.Unchanged;
                        break;
                }
            }
        }

        // فشل كتابة بلا معاملة خارجية = تراجع ضمني تمّ فعلًا،
        // فالمتعقّب يُنظَّف. بمعاملة خارجية القرار للمستدعي:
        // قد يصلح ويعيد داخل المعاملة، أو يتراجع وينظّف بنفسه.
        private void DiscardIfNoExternalTransaction()
        {
            if (!Database.IsRelational()
                || Database.CurrentTransaction == null)
                DiscardPendingChanges();
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            GuardSavePermissions();
            GuardAppendOnlyRecords();
            GuardContractArchiveState();
            GuardPeriodsAndReversals();
            // مهمة 46: RowVersion يزيد مركزيًا إن نسيه مسار
            // الكتابة؛ من زاده يدويًا لا يُزاد ثانية.
            RowVersionBump.BumpModified(this);
            if (!DataAuditService.HasAuditedChanges(this))
            {
                try
                {
                    return base.SaveChanges(acceptAllChangesOnSuccess);
                }
                catch
                {
                    DiscardIfNoExternalTransaction();
                    throw;
                }
            }
            bool nested = ReferenceEquals(AuditSaveOwner.Value, this);
            if (!nested)
                AuditSaveGate.Wait();
            var previousOwner = AuditSaveOwner.Value;
            AuditSaveOwner.Value = this;
            try
            {
                var drafts = DataAuditService.Capture(this);
                if (drafts.Count == 0)
                {
                    try
                    {
                        return base.SaveChanges(
                            acceptAllChangesOnSuccess);
                    }
                    catch
                    {
                        DiscardIfNoExternalTransaction();
                        throw;
                    }
                }
                var snapshots = SnapshotEntryStates();
                bool ownTransaction = Database.IsRelational()
                    && Database.CurrentTransaction == null;
                using var transaction = ownTransaction
                    ? Database.BeginTransaction()
                    : null;
                try
                {
                    int written = base.SaveChanges(
                        acceptAllChangesOnSuccess: false);
                    // قبول داخلي: تنتشر المفاتيح المولّدة ولا
                    // تُدرج الصفوف ثانية في مرحلة التدقيق
                    ChangeTracker.AcceptAllChanges();
                    DataAuditService.CompleteAndAttach(this, drafts);
                    // مراجعة سند الثانية (3): أسطر التدقيق
                    // تفصيل داخلي لا يدخل قيمة الإرجاع؛ العقد
                    // قبل بند 6 أن الإرجاع عدد تغييرات
                    // المستدعي، ومستدعٍ يقارن العدد (لا يوجد
                    // حاليًا — فُحصت كل المواضع) لا ينكسر
                    base.SaveChanges(
                        acceptAllChangesOnSuccess: false);
                    transaction?.Commit();
                    if (acceptAllChangesOnSuccess)
                        ChangeTracker.AcceptAllChanges();
                    else
                    {
                        foreach (var draft in drafts)
                            Entry(draft.Audit).State = EntityState.Unchanged;
                        RestoreEntryStates(snapshots);
                    }
                    // مرجع رأس السلسلة خارج القاعدة بعد الالتزام
                    // (إصلاح 6)؛ مع معاملة خارجية ينتظر التزام
                    // المستدعي ويُصلحه التحقق بالتقدم للأمام
                    if (ownTransaction || !Database.IsRelational())
                        DataAuditService.RecordChainHeadReference(drafts);
                    return written;
                }
                catch
                {
                    transaction?.Rollback();
                    DetachUnsavedAuditDrafts(drafts);
                    // تراجع معاملتنا الخاصة (أو غير علائقية):
                    // تنظيف المتعقّب فلا تُكتب العملية الفاشلة
                    // مع حفظ لاحق. معاملة خارجية: استعادة
                    // الحالات والمستدعي يقرر (إصلاح/تراجع+تنظيف).
                    if (ownTransaction || !Database.IsRelational())
                    {
                        // الاستعادة أولًا: مرحلة البيانات قد
                        // قبلت الحالات داخليًا قبل فشل التدقيق،
                        // فبلا لقطة تبقى كيانات Unchanged
                        // بمفاتيح مولّدة لصفوف تراجعت
                        RestoreEntryStates(snapshots);
                        DiscardPendingChanges();
                    }
                    else
                        RestoreEntryStates(snapshots);
                    throw;
                }
            }
            finally
            {
                AuditSaveOwner.Value = previousOwner;
                if (!nested)
                    AuditSaveGate.Release();
            }
        }

        public override async Task<int> SaveChangesAsync(
            bool acceptAllChangesOnSuccess,
            CancellationToken cancellationToken = default)
        {
            GuardSavePermissions();
            GuardAppendOnlyRecords();
            await GuardContractArchiveStateAsync(cancellationToken)
                .ConfigureAwait(false);
            await GuardPeriodsAndReversalsAsync(cancellationToken)
                .ConfigureAwait(false);
            RowVersionBump.BumpModified(this);
            if (!DataAuditService.HasAuditedChanges(this))
            {
                try
                {
                    return await base.SaveChangesAsync(
                        acceptAllChangesOnSuccess, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch
                {
                    DiscardIfNoExternalTransaction();
                    throw;
                }
            }
            bool nested = ReferenceEquals(AuditSaveOwner.Value, this);
            if (!nested)
                await AuditSaveGate.WaitAsync(cancellationToken)
                    .ConfigureAwait(false);
            var previousOwner = AuditSaveOwner.Value;
            AuditSaveOwner.Value = this;
            try
            {
                var drafts = await DataAuditService.CaptureAsync(
                    this, cancellationToken).ConfigureAwait(false);
                if (drafts.Count == 0)
                {
                    try
                    {
                        return await base.SaveChangesAsync(
                            acceptAllChangesOnSuccess,
                            cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch
                    {
                        DiscardIfNoExternalTransaction();
                        throw;
                    }
                }
                var snapshots = SnapshotEntryStates();
                bool ownTransaction = Database.IsRelational()
                    && Database.CurrentTransaction == null;
                await using var transaction = ownTransaction
                    ? await Database.BeginTransactionAsync(cancellationToken)
                        .ConfigureAwait(false)
                    : null;
                try
                {
                    int written = await base.SaveChangesAsync(
                        acceptAllChangesOnSuccess: false, cancellationToken)
                        .ConfigureAwait(false);
                    ChangeTracker.AcceptAllChanges();
                    DataAuditService.CompleteAndAttach(this, drafts);
                    // كالمزامن: أسطر التدقيق لا تدخل الإرجاع
                    await base.SaveChangesAsync(
                        acceptAllChangesOnSuccess: false, cancellationToken)
                        .ConfigureAwait(false);
                    if (transaction != null)
                        await transaction.CommitAsync(cancellationToken)
                            .ConfigureAwait(false);
                    if (acceptAllChangesOnSuccess)
                        ChangeTracker.AcceptAllChanges();
                    else
                    {
                        foreach (var draft in drafts)
                            Entry(draft.Audit).State = EntityState.Unchanged;
                        RestoreEntryStates(snapshots);
                    }
                    if (ownTransaction || !Database.IsRelational())
                        DataAuditService.RecordChainHeadReference(drafts);
                    return written;
                }
                catch
                {
                    if (transaction != null)
                        await transaction.RollbackAsync(cancellationToken)
                            .ConfigureAwait(false);
                    DetachUnsavedAuditDrafts(drafts);
                    if (ownTransaction || !Database.IsRelational())
                    {
                        // الاستعادة أولًا: مرحلة البيانات قد
                        // قبلت الحالات داخليًا قبل فشل التدقيق،
                        // فبلا لقطة تبقى كيانات Unchanged
                        // بمفاتيح مولّدة لصفوف تراجعت
                        RestoreEntryStates(snapshots);
                        DiscardPendingChanges();
                    }
                    else
                        RestoreEntryStates(snapshots);
                    throw;
                }
            }
            finally
            {
                AuditSaveOwner.Value = previousOwner;
                if (!nested)
                    AuditSaveGate.Release();
            }
        }
    }
}
