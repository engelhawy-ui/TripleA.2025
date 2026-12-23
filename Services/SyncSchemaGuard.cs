using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// حارس مخطط المزامنة (شرط سند 2069/2070): جهاز على إصدار
    /// أقدم لا يزامن ضد قاعدة سحابية بمخطط أحدث، حتى لا يعدّل
    /// ماليًا بلا سطر تدقيق ولا يمحو جداول/صفوفًا لا يعرفها
    /// إصداره (AuditEntries ثم CashFlowPlanItems...).
    ///
    /// القاعدة غير متماثلة عمدًا:
    /// - سحابة فيها ترحيلات ليست في المحلية = هذا الجهاز أقدم
    ///   من مخطط السحابة: تُرفض المزامنة كلها (رفعًا وتنزيلًا
    ///   ودمجًا) برسالة تطلب تحديث البرنامج أولًا.
    /// - محلية أحدث مخططًا من السحابة = مسار الترقية الطبيعي:
    ///   يُسمح، فالرفع/الدمج ينشر الترحيل الجديد، والدمج
    ///   الثلاثي مثبت بالاختبارات أنه يحفظ صفوف الجداول
    ///   الجديدة حتى لو غابت عن طرف قديم.
    /// - غياب جدول تاريخ الترحيلات في طرف يُعامل كمجموعة
    ///   فارغة: سحابة بلا تاريخ ومحلية بتاريخ = ترقية مسموحة،
    ///   والعكس رفض. فشل قراءة ملف لا يفتح بابًا: يُرجع null
    ///   ويقرر المستدعي (المزامنة ترفض عند تعذر الفحص).
    /// </summary>
    public static class SyncSchemaGuard
    {
        public sealed record Result(
            bool Allowed,
            IReadOnlyList<string> RemoteOnlyMigrations,
            string Message);

        /// <summary>ترحيلات قاعدة من __EFMigrationsHistory، أو null عند تعذر القراءة.</summary>
        public static IReadOnlyCollection<string>? ReadMigrations(string dbPath)
        {
            try
            {
                var builder = new SqliteConnectionStringBuilder
                {
                    DataSource = dbPath,
                    Mode = SqliteOpenMode.ReadOnly,
                    Pooling = false
                };
                using var connection = new SqliteConnection(builder.ToString());
                connection.Open();
                using var exists = connection.CreateCommand();
                exists.CommandText =
                    "SELECT COUNT(*) FROM sqlite_master " +
                    "WHERE type='table' AND name='__EFMigrationsHistory'";
                if (Convert.ToInt64(exists.ExecuteScalar()) == 0)
                    return Array.Empty<string>();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT MigrationId FROM __EFMigrationsHistory";
                var migrations = new List<string>();
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    if (!reader.IsDBNull(0))
                        migrations.Add(reader.GetString(0));
                }
                return migrations;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>قرار نقي من مجموعتي ترحيلات.</summary>
        public static Result Evaluate(
            IReadOnlyCollection<string> localMigrations,
            IReadOnlyCollection<string> remoteMigrations)
        {
            var local = new HashSet<string>(
                localMigrations, StringComparer.Ordinal);
            var remoteOnly = remoteMigrations
                .Where(m => !local.Contains(m))
                .OrderBy(m => m, StringComparer.Ordinal)
                .ToList();
            if (remoteOnly.Count == 0)
                return new Result(true, remoteOnly, string.Empty);
            return new Result(
                false,
                remoteOnly,
                "أوقفت المزامنة: نسخة قاعدة البيانات على جوجل درايف " +
                "من إصدار أحدث من برنامج هذا الجهاز، والمزامنة الآن " +
                "قد تمحو بيانات لا يعرفها هذا الإصدار أو تعدّل بلا " +
                "سجل تدقيق. حدّث البرنامج على هذا الجهاز أولًا ثم " +
                "زامن. لم يتم تغيير أي نسخة.");
        }

        /// <summary>فحص ملفين؛ تعذر قراءة أيهما رفض صريح لا سماح صامت.</summary>
        public static Result EvaluateFiles(string localPath, string remotePath)
        {
            var local = ReadMigrations(localPath);
            var remote = ReadMigrations(remotePath);
            if (local == null || remote == null)
                return new Result(
                    false,
                    Array.Empty<string>(),
                    "أوقفت المزامنة: تعذر فحص مخطط قاعدة البيانات " +
                    "للتأكد من توافق الإصدارات، فلم أخاطر بالمزامنة. " +
                    "لم يتم تغيير أي نسخة.");
            return Evaluate(local, remote);
        }
    }
}
