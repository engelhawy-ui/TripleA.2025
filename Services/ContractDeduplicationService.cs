using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>نتيجة تشغيل تنظيف العقود المكررة من التحويل القديم.</summary>
    public sealed class ContractDeduplicationResult
    {
        public int DeletedSupervisionContracts { get; internal set; }
        public int DeletedLicenseContracts { get; internal set; }
        public List<string> DeletedDescriptions { get; } = new();
        public List<string> SkippedDescriptions { get; } = new();
        public int TotalDeleted => DeletedSupervisionContracts + DeletedLicenseContracts;
    }

    /// <summary>
    /// تنظيف آمن للعقود المكررة الناتجة عن تحويل نظام العقود القديم
    /// (ملاحظة «محوّل تلقائيًا من نظام العقود القديم»).
    ///
    /// القواعد الصارمة:
    /// - لا يُنظر إلا في عقود تحمل علامة التحويل في ملاحظاتها؛ أي عقد آخر
    ///   لا يُمسّ مهما تكرر رقمه.
    /// - المجموعة المكررة يجب أن تتطابق تمامًا في: النوع (جدول منفصل لكل
    ///   نوع)، رقم العقد، العميل، المهندس، التاريخ، الأتعاب (ونوعها/نسبتها
    ///   للإشراف)، ونص الملاحظة كاملًا.
    /// - يُحذف صف واحد فقط من كل مجموعة في كل تشغيل (الأعلى رقمًا/الأحدث
    ///   إدخالًا)، ويبقى الأقدم. التشغيل التالي ينظّف أي نسخة زائدة أخرى،
    ///   فالعملية Idempotent وتنتهي عند نسخة واحدة.
    /// - إن وُجد أي ارتباط بأي نسخة في المجموعة — دفعات أتعاب، قيود
    ///   استحقاق، تاريخ شروط، مشاريع موقع، فواتير دفع مباشر، مصروفات
    ///   خدمة، دفعة أولى مسجلة… — لا يُحذف شيء من المجموعة كلها ويُسجَّل
    ///   السبب. الفحص شامل لكل علاقات FK في نموذج EF التي تشير إلى جدول
    ///   العقد (بما فيها أي علاقة ظل Shadow أو مستقبلية)، لا قائمة يدوية
    ///   قد تنسى جدولًا.
    /// - كل الحذف داخل Transaction واحدة، ويُسجَّل في سجل البرنامج.
    /// </summary>
    public static class ContractDeduplicationService
    {
        /// <summary>علامة التحويل في ملاحظات العقود المحوّلة من النظام القديم.</summary>
        public const string LegacyConversionNoteMarker = "محوّل تلقائيًا من نظام العقود القديم";

        private const string LogSource = "ContractDeduplication";

        /// <summary>
        /// ينظّف المكررات المطابقة غير المرتبطة. آمن للتكرار عند كل بدء
        /// تشغيل. <paramref name="log"/> اختياري لالتقاط رسائل التسجيل
        /// (اختبارات)؛ بدونه تُكتب في سجل البرنامج.
        /// </summary>
        public static ContractDeduplicationResult Cleanup(
            AppDbContext context, Action<string>? log = null)
        {
            ArgumentNullException.ThrowIfNull(context);
            var result = new ContractDeduplicationResult();
            void Log(string message)
            {
                if (log != null) log(message);
                else
                {
                    tritriple.Services.LoggingService.LogInfo(LogSource, message);
                    System.Diagnostics.Debug.WriteLine($"[{LogSource}] {message}");
                }
            }

            // Transaction واحدة لكل الحذف؛ إن كان المستدعي داخل Transaction
            // قائمة نعمل ضمنها ولا نلتزم/نتراجع نيابة عنه.
            // تنظيف نظامي عند بدء التشغيل، لا حذف يباشره المستخدم.
            using var systemScope = PermissionService.BeginSystemSaveScope("تنظيف عقود مكررة عند بدء التشغيل");
            using var transaction = context.Database.CurrentTransaction == null
                ? context.Database.BeginTransaction()
                : null;

            CleanupSupervisionDuplicates(context, result, Log);
            CleanupLicenseDuplicates(context, result, Log);

            if (result.TotalDeleted > 0)
                context.SaveChanges();
            transaction?.Commit();

            if (result.TotalDeleted > 0 || result.SkippedDescriptions.Count > 0)
                Log($"انتهى تنظيف العقود المكررة من التحويل القديم: حُذف {result.TotalDeleted} " +
                    $"نسخة مكررة، وتُركت {result.SkippedDescriptions.Count} مجموعة دون حذف (الأسباب مسجلة أعلاه).");
            return result;
        }

        private static void CleanupSupervisionDuplicates(
            AppDbContext context, ContractDeduplicationResult result, Action<string> log)
        {
            // المؤرشف خارج التنظيف: أرشفته قرار إغلاق متعمد فلا
            // تُحذف نسخته ولا تُقارن بنسخة نشطة مطابقة
            var converted = context.ProfessionalSupervisionContracts
                .Where(c => !c.IsArchived
                    && c.Notes.Contains(LegacyConversionNoteMarker))
                .OrderBy(c => c.ID)
                .ToList();

            var exactGroups = converted
                .Where(c => !string.IsNullOrWhiteSpace(c.ContractNumber))
                .GroupBy(c => new
                {
                    Number = c.ContractNumber.Trim(),
                    c.ClientId,
                    c.EngineerId,
                    c.ContractDate,
                    c.TotalFees,
                    FeesType = c.FeesType ?? string.Empty,
                    c.FeesPercentage,
                    c.ContractKind,
                    Notes = c.Notes ?? string.Empty
                })
                .Where(g => g.Count() > 1)
                .ToList();

            foreach (var group in exactGroups)
            {
                var copies = group.OrderBy(c => c.ID).ToList();
                var links = copies.ToDictionary(
                    c => c.ID,
                    c => FindForeignKeyLinks(context, typeof(ProfessionalSupervisionContract), c.ID));
                var linked = copies.Where(c => links[c.ID].Count > 0).ToList();
                if (linked.Count > 0)
                {
                    var reason = string.Join("؛ ", linked.Select(c =>
                        $"النسخة #{c.ID} مرتبطة بـ {string.Join("، ", links[c.ID])}"));
                    var message =
                        $"لم يُحذف أي نسخة من عقد الإشراف المكرر {group.Key.Number} " +
                        $"({copies.Count} نسخ مطابقة من التحويل القديم): {reason}. " +
                        "الحذف ممنوع مع أي ارتباط — يحتاج مراجعة يدوية.";
                    result.SkippedDescriptions.Add(message);
                    log(message);
                    continue;
                }

                var victim = copies[^1];
                context.ProfessionalSupervisionContracts.Remove(victim);
                result.DeletedSupervisionContracts++;
                var deleted =
                    $"حُذفت نسخة مكررة غير مرتبطة من عقد الإشراف {group.Key.Number} " +
                    $"(المحذوفة #{victim.ID}، والمتبقية #{copies[0].ID}، " +
                    $"العميل #{group.Key.ClientId}، التاريخ {group.Key.ContractDate:yyyy-MM-dd}، " +
                    $"الأتعاب {group.Key.TotalFees?.ToString("N2") ?? "—"}).";
                result.DeletedDescriptions.Add(deleted);
                log(deleted);
            }

            LogNearDuplicates(
                converted.Select(c => (c.ContractNumber?.Trim() ?? string.Empty, c.ID)),
                exactGroups.SelectMany(g => g.Select(c => c.ID)).ToHashSet(),
                "عقد الإشراف", result, log);
        }

        private static void CleanupLicenseDuplicates(
            AppDbContext context, ContractDeduplicationResult result, Action<string> log)
        {
            var converted = context.ProfessionalLicenseContracts
                .Where(c => !c.IsArchived
                    && c.Notes.Contains(LegacyConversionNoteMarker))
                .OrderBy(c => c.ID)
                .ToList();

            var exactGroups = converted
                .Where(c => !string.IsNullOrWhiteSpace(c.ContractNumber))
                .GroupBy(c => new
                {
                    Number = c.ContractNumber.Trim(),
                    c.ClientId,
                    c.EngineerId,
                    c.ContractDate,
                    c.TotalFees,
                    Notes = c.Notes ?? string.Empty
                })
                .Where(g => g.Count() > 1)
                .ToList();

            foreach (var group in exactGroups)
            {
                var copies = group.OrderBy(c => c.ID).ToList();
                var links = copies.ToDictionary(c => c.ID, c =>
                {
                    var found = FindForeignKeyLinks(
                        context, typeof(ProfessionalLicenseContract), c.ID);
                    // الدفعة الأولى ربط مالي بلا FK عكسي: قيدها في حسابات
                    // العميل/الخزينة (DownPaymentTransactionId) أو مجرد
                    // تسجيلها على العقد يمنع الحذف.
                    if (c.DownPaymentTransactionId.HasValue)
                        found.Add($"دفعة أولى مسجلة في الخزينة (معاملة #{c.DownPaymentTransactionId.Value})");
                    else if (c.HasDownPayment || c.DownPaymentAmount > 0)
                        found.Add($"دفعة أولى مسجلة على العقد ({c.DownPaymentAmount:N2})");
                    return found;
                });
                var linked = copies.Where(c => links[c.ID].Count > 0).ToList();
                if (linked.Count > 0)
                {
                    var reason = string.Join("؛ ", linked.Select(c =>
                        $"النسخة #{c.ID} مرتبطة بـ {string.Join("، ", links[c.ID])}"));
                    var message =
                        $"لم يُحذف أي نسخة من عقد التراخيص المكرر {group.Key.Number} " +
                        $"({copies.Count} نسخ مطابقة من التحويل القديم): {reason}. " +
                        "الحذف ممنوع مع أي ارتباط — يحتاج مراجعة يدوية.";
                    result.SkippedDescriptions.Add(message);
                    log(message);
                    continue;
                }

                var victim = copies[^1];
                context.ProfessionalLicenseContracts.Remove(victim);
                result.DeletedLicenseContracts++;
                var deleted =
                    $"حُذفت نسخة مكررة غير مرتبطة من عقد التراخيص {group.Key.Number} " +
                    $"(المحذوفة #{victim.ID}، والمتبقية #{copies[0].ID}، " +
                    $"العميل #{group.Key.ClientId}، التاريخ {group.Key.ContractDate:yyyy-MM-dd}، " +
                    $"الأتعاب {group.Key.TotalFees:N2}).";
                result.DeletedDescriptions.Add(deleted);
                log(deleted);
            }

            LogNearDuplicates(
                converted.Select(c => (c.ContractNumber?.Trim() ?? string.Empty, c.ID)),
                exactGroups.SelectMany(g => g.Select(c => c.ID)).ToHashSet(),
                "عقد التراخيص", result, log);
        }

        /// <summary>
        /// أرقام مكررة بعلامة التحويل لكن غير مطابقة تمامًا (اختلاف عميل/
        /// تاريخ/أتعاب/ملاحظة): لا حذف أبدًا، وتسجيل للمراجعة اليدوية فقط.
        /// </summary>
        private static void LogNearDuplicates(
            IEnumerable<(string Number, int Id)> converted,
            HashSet<int> exactGroupIds,
            string kindLabel,
            ContractDeduplicationResult result,
            Action<string> log)
        {
            foreach (var byNumber in converted
                         .Where(c => c.Number.Length > 0)
                         .GroupBy(c => c.Number)
                         .Where(g => g.Count() > 1 && g.All(c => !exactGroupIds.Contains(c.Id))))
            {
                var message =
                    $"تُرك {kindLabel} {byNumber.Key} دون حذف: {byNumber.Count()} نسخ بعلامة " +
                    "التحويل القديم لكنها غير مطابقة تمامًا (اختلاف في العميل/المهندس/التاريخ/" +
                    "الأتعاب/الملاحظة) — يحتاج مراجعة يدوية.";
                result.SkippedDescriptions.Add(message);
                log(message);
            }
        }

        /// <summary>
        /// كل الصفوف المرتبطة بعقد عبر أي FK في نموذج EF يشير إلى جدوله:
        /// للإشراف يشمل مشاريع الموقع وقيود الاستحقاق وروابط دفعات الأتعاب
        /// وتاريخ الشروط وفواتير الدفع المباشر؛ وللتراخيص مصروفات الخدمة.
        /// أي علاقة لا يمكن فحصها (مركبة/بلا جدول) تُعامل كرابط مانع —
        /// الفشل الآمن هو عدم الحذف.
        /// </summary>
        private static List<string> FindForeignKeyLinks(
            AppDbContext context, Type principalType, int contractId)
        {
            var links = new List<string>();
            var connection = context.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen) connection.Open();
            try
            {
                foreach (var entityType in context.Model.GetEntityTypes())
                {
                    foreach (var foreignKey in entityType.GetForeignKeys()
                                 .Where(fk => fk.PrincipalEntityType.ClrType == principalType))
                    {
                        var table = entityType.GetTableName();
                        if (table == null || foreignKey.Properties.Count != 1)
                        {
                            links.Add($"علاقة غير قابلة للفحص الآلي في {entityType.ClrType.Name}");
                            continue;
                        }

                        var column = foreignKey.Properties[0].GetColumnName(
                            StoreObjectIdentifier.Table(table, entityType.GetSchema()));
                        if (column == null)
                        {
                            links.Add($"علاقة غير قابلة للفحص الآلي في {entityType.ClrType.Name}");
                            continue;
                        }

                        using var command = connection.CreateCommand();
                        command.Transaction =
                            context.Database.CurrentTransaction?.GetDbTransaction();
                        command.CommandText =
                            $"SELECT COUNT(*) FROM {Quote(table)} WHERE {Quote(column)} = @id";
                        var parameter = command.CreateParameter();
                        parameter.ParameterName = "@id";
                        parameter.Value = contractId;
                        command.Parameters.Add(parameter);
                        var count = Convert.ToInt64(command.ExecuteScalar() ?? 0L);
                        if (count > 0)
                            links.Add($"{table}.{column} ×{count}");
                    }
                }
            }
            finally
            {
                if (!wasOpen) connection.Close();
            }
            return links;
        }

        private static string Quote(string identifier) =>
            "\"" + identifier.Replace("\"", "\"\"") + "\"";
    }
}
