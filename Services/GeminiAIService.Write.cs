// كتابة AI: صلاحية ونسخة أمان ومعاملة وتدقيق وحارس SyncId.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    public partial class GeminiAIService
    {
        // ================= كتابة AI: صلاحية ونسخة أمان ومعاملة وتدقيق =================

        /// <summary>
        /// كتابة قاعدة البيانات عبر محادثة الذكاء الاصطناعي محصورة
        /// بالمسؤول والمدير (Admin/Manager) — نفس من يملكون النسخ
        /// والاستعادة والإعدادات في مصفوفة v02.15.01. المحاسب والموظف
        /// والمشاهد يقرأون بالمساعد ولا يكتبون به، وغياب الجلسة مرفوض
        /// هنا صراحة لأن الكتابة إجراء مستخدم مباشر لا مسار داخلي.
        /// </summary>
        internal static bool CanRoleWriteViaAi(UserRole? role)
            => role is UserRole.Admin or UserRole.Manager;

        /// <summary>هل يستطيع المستخدم الحالي تنفيذ كتابة AI؟ (لإظهار/تعطيل زر التنفيذ)</summary>
        public static bool CurrentUserCanWriteViaAi
            => AppProfile.IsTrial
               && CanRoleWriteViaAi(PermissionService.CurrentRole);

        internal static string AiWriteDeniedMessage(UserRole? role)
            => "كتابة قاعدة البيانات عبر المساعد الذكي محصورة بالمسؤول والمدير فقط" +
               (role.HasValue
                   ? $"، ودورك الحالي ({PermissionService.RoleDisplayName(role)}) لا يملكها. اطلب التنفيذ من المدير أو نفّذ التعديل من شاشة البرنامج المختصة."
                   : "، ويلزم تسجيل الدخول أولًا.");

        /// <summary>مسار سجل تدقيق كتابة AI (JSON Lines بجانب بيانات المساعد).</summary>
        internal static string AiWriteAuditLogPath
            => Path.Combine(AppFolder, "ai-write-audit.log");

        private static readonly object AiWriteAuditLock = new object();

        /// <summary>
        /// إلحاق سطر تدقيق واحد. يرمي عند الفشل عمدًا: المستدعي قبل
        /// التنفيذ يوقف الكتابة إن تعذّر التسجيل، وبعد التنفيذ يحذّر.
        /// لا تُسجَّل أي مفاتيح أو أسرار — SQL كما وافق عليه المدير فقط.
        /// </summary>
        internal static void AppendAiWriteAudit(AiWriteAuditEntry entry)
        {
            Directory.CreateDirectory(AppFolder);
            lock (AiWriteAuditLock)
            {
                // سلسلة تجزئة: كل سطر يوقّع سابقه. ذيل تالف
                // يوقف الإلحاق (فلا تتفرع السلسلة صامتًا) —
                // وسطر «بدأت» الفاشل يوقف كتابة AI أصلًا.
                // أول سطر مربوط بعد سجل قديم غير مربوط يرتبط
                // ببصمة آخر سطر قديم كما هو، بلا ادعاء أن
                // التاريخ القديم كان مربوطًا.
                string prevHash = "GENESIS:AI-WRITE";
                long sequence = 1;
                if (File.Exists(AiWriteAuditLogPath))
                {
                    string? lastLine = null;
                    foreach (string line in File.ReadLines(
                                 AiWriteAuditLogPath, Encoding.UTF8))
                        if (!string.IsNullOrWhiteSpace(line))
                            lastLine = line;
                    if (lastLine != null)
                    {
                        AiWriteAuditEntry? last;
                        try
                        {
                            last = JsonSerializer
                                .Deserialize<AiWriteAuditEntry>(lastLine);
                        }
                        catch
                        {
                            last = null;
                        }
                        if (last == null)
                            throw new InvalidDataException(
                                "آخر سطر في سجل تدقيق كتابة المساعد الذكي تالف؛ أُوقف التسجيل حتى لا تتفرع السلسلة.");
                        if (!string.IsNullOrEmpty(last.Hash))
                        {
                            if (!AiWriteAuditHashMatches(last))
                                throw new InvalidDataException(
                                    "بصمة آخر سطر في سجل تدقيق كتابة المساعد الذكي لا تطابق محتواه؛ أُوقف التسجيل.");
                            prevHash = last.Hash;
                            sequence = last.Sequence + 1;
                        }
                        else
                        {
                            prevHash = "LEGACY:" + Convert.ToHexString(
                                SHA256.HashData(Encoding.UTF8
                                    .GetBytes(lastLine)))
                                .ToLowerInvariant();
                        }
                    }
                }
                entry.Id = Guid.NewGuid().ToString("N");
                entry.Sequence = sequence;
                entry.PrevHash = prevHash;
                entry.Hash = ComputeAiWriteAuditHash(entry);
                File.AppendAllText(AiWriteAuditLogPath,
                    JsonSerializer.Serialize(entry)
                    + Environment.NewLine, Encoding.UTF8);
            }
        }

        private static string?[] AiWriteAuditHashFields(
            AiWriteAuditEntry entry) => new[]
        {
            entry.PrevHash, entry.Id,
            entry.Sequence.ToString(
                CultureInfo.InvariantCulture),
            DateTime.SpecifyKind(entry.TimestampUtc,
                    DateTimeKind.Utc)
                .ToString("o",
                    CultureInfo.InvariantCulture),
            entry.Username, entry.Role, entry.Operation,
            entry.Sql, entry.Outcome,
            entry.RowsAffected?.ToString(
                CultureInfo.InvariantCulture),
            entry.SafetyBackupPath, entry.Detail,
        };

        internal static string ComputeAiWriteAuditHash(
            AiWriteAuditEntry entry) =>
            AuditHashChain.Compute("TRIPLEA-AI-WRITE-AUDIT-V2",
                AiWriteAuditHashFields(entry));

        internal static bool AiWriteAuditHashMatches(
            AiWriteAuditEntry entry) =>
            AuditHashChain.Matches(entry.Hash,
                "TRIPLEA-AI-WRITE-AUDIT-V2",
                AiWriteAuditHashFields(entry));

        /// <summary>
        /// نسخة أمان تلقائية كاملة قبل أي كتابة AI، في مجلد النسخ
        /// الاحتياطي نفسه وببادئة معروفة فتظهر في قائمة النسخ وقابلة
        /// للاستعادة كأي نسخة. تُفحص سلامتها قبل اعتمادها، ويُحتفظ
        /// بأحدث <see cref="AiWriteBackupsToKeep"/> منها فقط.
        /// </summary>
        internal static async Task<(string? path, string? error)> CreateAiWriteSafetyBackupAsync()
        {
            try
            {
                var backupService = new BackupService(null);
                string backupDir = backupService.GetBackupPath();
                Directory.CreateDirectory(backupDir);
                string destination = Path.Combine(backupDir,
                    AiWriteBackupPrefix + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".db");

                // المسار الفعلي قد يلحق .enc عند تفعيل التشفير،
                // والفحص يفك المشفرة مؤقتًا بكلمة السر المحفوظة.
                string? actual = await backupService.CreateDirectBackupWithPathAsync(destination);
                if (actual == null || !File.Exists(actual)
                    || new FileInfo(actual).Length == 0)
                {
                    return (null, "تعذّر إنشاء نسخة الأمان قبل الكتابة. " +
                                  (backupService.LastError ?? string.Empty));
                }
                if (!backupService.ValidateBackupFile(actual, null, out string validationError))
                {
                    return (null, "نسخة الأمان المنشأة لم تجتز فحص السلامة: " + validationError);
                }

                BackupFileStore.CleanupPattern(backupDir, AiWriteBackupPrefix,
                    AiWriteBackupsToKeep);
                return (actual, null);
            }
            catch (Exception ex)
            {
                return (null, "تعذّر إنشاء نسخة الأمان قبل الكتابة: " + ex.Message);
            }
        }

        // دالة لتنفيذ استعلام تعديل/إضافة على قاعدة البيانات.
        // لا تنفيذ إلا بكل الحراس معًا: دور مدير، SQL آمن بشرط غير
        // تافه، سطر تدقيق يُكتب قبل التنفيذ، نسخة أمان سليمة، ومعاملة
        // واحدة تُلغى كاملة إن تجاوزت الصفوف المتأثرة الحد.
        public async Task<(bool success, string? error)> ExecuteNonQueryAsync(string sql)
        {
            if (!_hasKey)
                return (false, "لم يتم العثور على مفتاح Gemini.");
            if (!AppProfile.IsTrial)
                return (false,
                    "كتابة المساعد الذكي المباشرة معطلة إنتاجيًا على "
                    + "PostgreSQL حتى تُبنى بصلاحية خادمية ونسخة سيرفر "
                    + "وتدقيق مركزي؛ القراءة فقط متاحة، والتعديل من "
                    + "شاشة البرنامج المختصة. لم يُكتب أي شيء.");

            var user = CurrentUser.LoggedInUser;
            var result = await ExecuteWriteCoreAsync(
                sql,
                user?.Username ?? string.Empty,
                user?.Role,
                async () =>
                {
                    var (path, error) = await CreateAiWriteSafetyBackupAsync();
                    if (path == null)
                        throw new InvalidOperationException(
                            error ?? "تعذّر إنشاء نسخة الأمان قبل الكتابة.");
                    return path;
                },
                () => new SqliteConnection(
                    SqliteConnectionStrings.ForPath(DataMigration.GetDatabasePath())),
                AppendAiWriteAudit);
            return (result.Success, result.Message);
        }

        /// <summary>
        /// قلب تنفيذ كتابة AI القابل للاختبار بقاعدة مؤقتة: لا يلمس
        /// قاعدة حقيقية ولا Drive؛ النسخة والاتصال والتدقيق تُحقن.
        /// ترتيب الحراس مقصود: صلاحية ← سلامة SQL ← تدقيق «بدأ» (شرط
        /// لا يقبل الفشل) ← نسخة أمان سليمة ← معاملة بحد صفوف.
        /// </summary>
        internal static async Task<AiWriteResult> ExecuteWriteCoreAsync(
            string sql,
            string username,
            UserRole? role,
            Func<Task<string?>> createSafetyBackupAsync,
            Func<DbConnection> connectionFactory,
            Action<AiWriteAuditEntry> appendAudit,
            int maxRows = MaxAiWriteRows)
        {
            string operation = FirstSqlKeyword(sql);
            AiWriteAuditEntry Entry(string outcome, int? rows = null,
                string? backup = null, string? detail = null) => new AiWriteAuditEntry
                {
                    Username = username ?? string.Empty,
                    Role = role?.ToString() ?? string.Empty,
                    Operation = operation,
                    Sql = sql ?? string.Empty,
                    Outcome = outcome,
                    RowsAffected = rows,
                    SafetyBackupPath = backup,
                    Detail = detail
                };
            void AuditBestEffort(AiWriteAuditEntry entry)
            {
                try { appendAudit(entry); } catch { /* الرفض/الفشل نفسه هو الرسالة */ }
            }
            AiWriteResult Fail(string message, string? backup = null, int rows = 0)
                => new AiWriteResult
                {
                    Success = false,
                    Message = message,
                    RowsAffected = rows,
                    SafetyBackupPath = backup
                };

            if (!CanRoleWriteViaAi(role))
            {
                string message = AiWriteDeniedMessage(role);
                AuditBestEffort(Entry("Rejected", detail: message));
                return Fail(message);
            }

            if (!IsSafeNonQuery(sql, out string reason))
            {
                AuditBestEffort(Entry("Rejected", detail: reason));
                return Fail(reason);
            }

            // سجل التدقيق شرط قبل التنفيذ لا توثيق بعده: إن تعذّرت
            // كتابته لا تُنفَّذ كتابة بلا أثر.
            try
            {
                appendAudit(Entry("Started"));
            }
            catch (Exception ex)
            {
                return Fail("تعذّرت كتابة سجل تدقيق كتابة الذكاء الاصطناعي، فلم يُنفَّذ شيء: "
                    + ex.Message);
            }

            string? backupPath;
            try
            {
                backupPath = await createSafetyBackupAsync();
            }
            catch (Exception ex)
            {
                AuditBestEffort(Entry("BackupFailed", detail: ex.Message));
                return Fail("تعذّر إنشاء نسخة الأمان قبل الكتابة، فلم يُنفَّذ شيء: "
                    + ex.Message);
            }
            if (string.IsNullOrWhiteSpace(backupPath) || !File.Exists(backupPath)
                || new FileInfo(backupPath).Length == 0)
            {
                const string message = "تعذّر إنشاء نسخة الأمان السليمة قبل الكتابة، فلم يُنفَّذ شيء.";
                AuditBestEffort(Entry("BackupFailed", backup: backupPath, detail: message));
                return Fail(message);
            }

            try
            {
                using var connection = connectionFactory();
                await connection.OpenAsync();
                using var transaction = connection.BeginTransaction();

                // هوية المزامنة: SQL الخام يتجاوز قيم C# الافتراضية
                // (SyncId = Guid جديد في النماذج)، وعمود القاعدة
                // افتراضيه '' في الترحيلات — INSERT بلا SyncId كان
                // يولّد صفوفًا بهوية فارغة مكررة تنكسر بها مطابقة
                // المزامنة/الدمج. لقطة مفاتيح الصفوف الفارغة قبل
                // التنفيذ داخل المعاملة نفسها تميّز ما أحدثته هذه
                // الكتابة عما كان فارغًا أصلًا (لا يُلمس).
                var syncIdPlan = await SyncIdGuardPlanAsync(
                    connection, transaction, sql);
                var emptySyncKeysBefore = syncIdPlan == null
                    ? null
                    : await EmptySyncIdKeysAsync(
                        connection, transaction, syncIdPlan);

                int rowsAffected;
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = sql;
                    command.CommandTimeout = 30;
                    rowsAffected = await command.ExecuteNonQueryAsync();
                }

                if (rowsAffected < 0 || rowsAffected > maxRows)
                {
                    transaction.Rollback();
                    string message = rowsAffected < 0
                        ? "تعذّر معرفة عدد الصفوف المتأثرة، فأُلغيت العملية كاملة ولم يتغير شيء."
                        : $"العملية تؤثر في {rowsAffected} صفًا، فوق الحد المسموح لكتابة الذكاء الاصطناعي ({maxRows} صفًا)، فأُلغيت كاملة ولم يتغير شيء. نفّذها على دفعات أصغر بشرط أدق أو من شاشة البرنامج المختصة.";
                    AuditBestEffort(Entry("RolledBack", rowsAffected, backupPath, message));
                    return Fail(message, backupPath, rowsAffected);
                }

                int repairedSyncIds = 0;
                if (syncIdPlan != null && emptySyncKeysBefore != null)
                {
                    var newEmpty = (await EmptySyncIdRowsAsync(
                            connection, transaction, syncIdPlan))
                        .Where(row => !emptySyncKeysBefore.Contains(row.Key))
                        .ToList();
                    if (newEmpty.Count > 0
                        && operation == "UPDATE")
                    {
                        // تفريغ هوية صف قائم لا يُصلَح صامتًا بهوية
                        // جديدة (تنقطع مطابقته بنسخة السحابة) —
                        // العملية كلها تُلغى ويُطلب تصحيح صريح.
                        transaction.Rollback();
                        string syncMessage =
                            $"التحديث يفرّغ SyncId في {newEmpty.Count} صفًا من جدول '{syncIdPlan.Table}' — هوية المزامنة لا تُفرَّغ، فأُلغيت العملية كاملة ولم يتغير شيء.";
                        AuditBestEffort(Entry("RolledBack",
                            rowsAffected, backupPath, syncMessage));
                        return Fail(syncMessage, backupPath, rowsAffected);
                    }
                    foreach (var row in newEmpty)
                    {
                        await RepairEmptySyncIdAsync(
                            connection, transaction, syncIdPlan, row);
                        repairedSyncIds++;
                    }
                }

                transaction.Commit();

                string message2 = $"تم تنفيذ العملية بنجاح. تأثر {rowsAffected} صفوف. " +
                    (repairedSyncIds > 0
                        ? $"وُلّد SyncId جديد لـ{repairedSyncIds} صفًا أُدخل بلا هوية مزامنة. "
                        : string.Empty) +
                    $"نسخة الأمان قبل التنفيذ: {Path.GetFileName(backupPath)}";
                try
                {
                    appendAudit(Entry("Committed", rowsAffected, backupPath,
                        detail: repairedSyncIds > 0
                            ? $"SyncId generated for {repairedSyncIds} inserted row(s) in {syncIdPlan!.Table}"
                            : null));
                }
                catch (Exception ex)
                {
                    // التنفيذ تمّ وحُفظ؛ لا نكذب بفشله، لكن غياب سطر
                    // الإتمام يُعلن صراحة (سطر «بدأ» موجود أصلًا).
                    message2 += $"\nتحذير: تعذّرت كتابة سطر إتمام سجل التدقيق: {ex.Message}";
                }

                return new AiWriteResult
                {
                    Success = true,
                    Message = message2,
                    RowsAffected = rowsAffected,
                    SafetyBackupPath = backupPath
                };
            }
            catch (Exception ex)
            {
                // التخلص من المعاملة دون Commit يلغيها في SQLite.
                LogError($"ExecuteNonQuery error: {ex.Message}");
                AuditBestEffort(Entry("Failed", backup: backupPath, detail: ex.Message));
                return Fail($"حدث خطأ ولم تُحفظ أي تغييرات (أُلغيت المعاملة): {ex.Message}",
                    backupPath);
            }
        }

        // ---------- حارس هوية المزامنة لكتابة AI ----------
        // الجدول المستهدف وعمود/أعمدة هويته (مفتاحه الأساسي،
        // أو rowid بلا مفتاح) إن كان يحمل عمود SyncId أصلًا.
        private sealed class SyncIdGuardPlan
        {
            public string Table = string.Empty;
            public List<string> IdentityColumns = new();
        }

        private sealed class EmptySyncIdRow
        {
            public string Key = string.Empty;
            public object?[] IdentityValues = Array.Empty<object?>();
        }

        private static string QuoteSqlIdentifier(string name)
            => "\"" + name.Replace("\"", "\"\"") + "\"";

        private static string? AiWriteTargetTable(string sql)
        {
            string stripped = StripSqlNoise(sql);
            var match = Regex.Match(stripped,
                @"^\s*(?:INSERT\s+(?:OR\s+\w+\s+)?INTO|UPDATE(?:\s+OR\s+\w+)?|DELETE\s+FROM)\s+(?:[A-Za-z_]\w*\s*\.\s*)?(""[^""]+""|\[[^\]]+\]|`[^`]+`|[A-Za-z_]\w*)",
                RegexOptions.IgnoreCase);
            if (!match.Success) return null;
            string raw = match.Groups[1].Value.Trim();
            if (raw.Length >= 2
                && ((raw[0] == '"' && raw[^1] == '"')
                    || (raw[0] == '`' && raw[^1] == '`')
                    || (raw[0] == '[' && raw[^1] == ']')))
                raw = raw[1..^1];
            return raw;
        }

        private static DbCommand SyncGuardCommand(
            DbConnection connection, DbTransaction transaction,
            string commandText)
        {
            var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = commandText;
            command.CommandTimeout = 30;
            return command;
        }

        private static async Task<SyncIdGuardPlan?> SyncIdGuardPlanAsync(
            DbConnection connection, DbTransaction transaction, string sql)
        {
            string? table = AiWriteTargetTable(sql);
            if (string.IsNullOrWhiteSpace(table)) return null;

            var columns = new List<(string Name, int Pk)>();
            using (var command = SyncGuardCommand(connection, transaction,
                       "SELECT name, pk FROM pragma_table_info(@table)"))
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = "@table";
                parameter.Value = table;
                command.Parameters.Add(parameter);
                using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    columns.Add((reader.GetString(0),
                        Convert.ToInt32(reader.GetValue(1),
                            CultureInfo.InvariantCulture)));
            }
            if (!columns.Any(c => string.Equals(c.Name, "SyncId",
                    StringComparison.OrdinalIgnoreCase)))
                return null;

            var identity = columns.Where(c => c.Pk > 0)
                .OrderBy(c => c.Pk).Select(c => c.Name).ToList();
            if (identity.Count == 0) identity.Add("rowid");
            return new SyncIdGuardPlan
            {
                Table = table,
                IdentityColumns = identity
            };
        }

        private static string SyncIdentityKey(object?[] values)
            => string.Join("\u001f", values.Select(v => v switch
            {
                null => "<null>",
                byte[] bytes => "blob:" + Convert.ToHexString(bytes),
                _ => v.GetType().Name + ":" + Convert.ToString(
                    v, CultureInfo.InvariantCulture)
            }));

        private static async Task<List<EmptySyncIdRow>> EmptySyncIdRowsAsync(
            DbConnection connection, DbTransaction transaction,
            SyncIdGuardPlan plan)
        {
            string identityList = string.Join(", ",
                plan.IdentityColumns.Select(QuoteSqlIdentifier));
            using var command = SyncGuardCommand(connection, transaction,
                $"SELECT {identityList} FROM {QuoteSqlIdentifier(plan.Table)} " +
                "WHERE \"SyncId\" IS NULL OR TRIM(\"SyncId\") = ''");
            var rows = new List<EmptySyncIdRow>();
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var values = new object?[plan.IdentityColumns.Count];
                for (int i = 0; i < values.Length; i++)
                    values[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                rows.Add(new EmptySyncIdRow
                {
                    Key = SyncIdentityKey(values),
                    IdentityValues = values
                });
            }
            return rows;
        }

        private static async Task<HashSet<string>> EmptySyncIdKeysAsync(
            DbConnection connection, DbTransaction transaction,
            SyncIdGuardPlan plan)
            => (await EmptySyncIdRowsAsync(connection, transaction, plan))
                .Select(r => r.Key).ToHashSet();

        private static async Task RepairEmptySyncIdAsync(
            DbConnection connection, DbTransaction transaction,
            SyncIdGuardPlan plan, EmptySyncIdRow row)
        {
            var conditions = new List<string>();
            using var command = SyncGuardCommand(connection, transaction, "");
            var syncParameter = command.CreateParameter();
            syncParameter.ParameterName = "@syncId";
            // صيغة النماذج نفسها (Guid نصي) لا hex الترحيلات القديم
            syncParameter.Value = Guid.NewGuid().ToString();
            command.Parameters.Add(syncParameter);
            for (int i = 0; i < plan.IdentityColumns.Count; i++)
            {
                string parameterName = "@id" + i;
                conditions.Add(
                    $"{QuoteSqlIdentifier(plan.IdentityColumns[i])} = {parameterName}");
                var parameter = command.CreateParameter();
                parameter.ParameterName = parameterName;
                parameter.Value = row.IdentityValues[i] ?? DBNull.Value;
                command.Parameters.Add(parameter);
            }
            command.CommandText =
                $"UPDATE {QuoteSqlIdentifier(plan.Table)} " +
                "SET \"SyncId\" = @syncId WHERE " +
                string.Join(" AND ", conditions) +
                " AND (\"SyncId\" IS NULL OR TRIM(\"SyncId\") = '')";
            int repaired = await command.ExecuteNonQueryAsync();
            if (repaired != 1)
                throw new InvalidOperationException(
                    $"تعذّر توليد SyncId لصف أُدخل بلا هوية في جدول '{plan.Table}' — أُلغيت كتابة الذكاء الاصطناعي كاملة.");
        }
    }
}
