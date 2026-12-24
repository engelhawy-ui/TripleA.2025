using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// تنظيف مرة واحدة لروابط كشف الحساب بعد إلغاء الميزة بأمر
    /// المستخدم (2026-12-24): يقرأ سجل الروابط المحلي القديم فقط،
    /// ويعرض عدده قبل أي حذف (وضع تجريبي)، ولا يحذف من Drive إلا
    /// ملفًا تحقق أنه بنمط ملفات الكشف التي أنشأها التطبيق، ثم
    /// يسجل العدد في سجل تدقيق الجهاز ويمسح السجل. فشل ملف يبقيه
    /// في السجل لإعادة المحاولة، ولا يمس أي بيانات أخرى.
    /// </summary>
    public sealed class StatementLinkCleanupService
    {
        public sealed class RegistryEntry
        {
            public string FileId { get; set; } = string.Empty;
            public int ClientId { get; set; }
            public string Url { get; set; } = string.Empty;
            public DateTime CreatedAtUtc { get; set; }
            public DateTime ExpiresAtUtc { get; set; }
        }

        public sealed record Preview(int Count, string? Error);
        public sealed record Result(int Deleted, int Failed, string? Error);

        private readonly string _registryPath;
        private readonly Func<string, CancellationToken, Task<bool>> _verify;
        private readonly Func<string, CancellationToken, Task> _delete;
        private readonly Func<int, int, bool> _audit;

        public StatementLinkCleanupService(
            string? registryPath = null,
            Func<string, CancellationToken, Task<bool>>? verify = null,
            Func<string, CancellationToken, Task>? delete = null,
            Func<int, int, bool>? audit = null)
        {
            _registryPath = registryPath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "TripleA", "statement-links.json");
            var drive = new GoogleDriveSyncService();
            _verify = verify ?? drive.IsStatementLinkFileAsync;
            _delete = delete ?? drive.DeleteSharedFileAsync;
            _audit = audit ?? ((deleted, failed) => DeviceAudit.TryRecord(
                DeviceAuditCategory.Settings,
                "StatementLinksCleanup",
                $"تنظيف روابط كشف الحساب الملغاة: حُذف {deleted} ملف من Drive، وفشل {failed}.",
                failed == 0 ? "Success" : "Failure",
                reference: $"deleted={deleted};failed={failed}"));
        }

        /// <summary>وضع تجريبي: العدد فقط، بلا أي حذف أو تعديل.</summary>
        public Preview PreviewCleanup()
        {
            try
            {
                return new Preview(LoadRegistry().Count, null);
            }
            catch (Exception ex)
            {
                return new Preview(0,
                    "تعذّرت قراءة سجل روابط الكشف القديم، فلم يُحذف شيء: " + ex.Message);
            }
        }

        public async Task<Result> CleanupAsync(
            CancellationToken cancellationToken = default)
        {
            List<RegistryEntry> entries;
            try
            {
                entries = LoadRegistry();
            }
            catch (Exception ex)
            {
                return new Result(0, 0,
                    "تعذّرت قراءة سجل روابط الكشف القديم، فلم يُحذف شيء: " + ex.Message);
            }
            if (entries.Count == 0)
            {
                TryDeleteRegistry();
                return new Result(0, 0, null);
            }

            var remaining = new List<RegistryEntry>();
            int deleted = 0;
            foreach (var entry in entries)
            {
                try
                {
                    if (!await _verify(entry.FileId, cancellationToken))
                        throw new InvalidOperationException(
                            "الملف لا يطابق نمط ملفات كشف الحساب التي أنشأها التطبيق.");
                    await _delete(entry.FileId, cancellationToken);
                    deleted++;
                }
                catch
                {
                    remaining.Add(entry);
                }
            }

            int failed = remaining.Count;
            bool audited = _audit(deleted, failed);
            if (failed == 0)
            {
                TryDeleteRegistry();
            }
            else
            {
                SaveRegistry(remaining);
            }
            return new Result(deleted, failed,
                audited ? null : "تم التنظيف لكن تعذّر كتابة سطر سجل التدقيق.");
        }

        private List<RegistryEntry> LoadRegistry()
        {
            if (!File.Exists(_registryPath))
                return new List<RegistryEntry>();
            var entries = JsonSerializer.Deserialize<List<RegistryEntry>>(
                File.ReadAllText(_registryPath))
                ?? throw new InvalidDataException("السجل فارغ المحتوى.");
            if (entries.Any(e => string.IsNullOrWhiteSpace(e.FileId)
                    || e.ClientId <= 0))
                throw new InvalidDataException(
                    "السجل يحمل مدخلًا ناقصًا، فتوقف التنظيف قبل أي حذف.");
            // معرف مكرر لا يُحذف مرتين ولا يُعدّ مرتين.
            return entries
                .GroupBy(e => e.FileId, StringComparer.Ordinal)
                .Select(g => g.First())
                .ToList();
        }

        private void SaveRegistry(List<RegistryEntry> entries)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_registryPath)!);
            File.WriteAllText(_registryPath,
                JsonSerializer.Serialize(entries,
                    new JsonSerializerOptions { WriteIndented = true }));
        }

        private void TryDeleteRegistry()
        {
            try
            {
                if (File.Exists(_registryPath))
                    File.Delete(_registryPath);
            }
            catch
            {
                // بقاء سجل فارغ/منتهٍ لا يعيد الميزة؛ المحاولة
                // التالية ترى صفرًا وتمسحه.
            }
        }
    }
}
