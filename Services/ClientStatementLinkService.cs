using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// كشف حساب عميل برابط آمن للواتساب: صفحة HTML ثابتة تُرفع إلى
    /// Google Drive الخاص بالمستخدم نفسه (نفس حساب مزامنة البرنامج،
    /// بلا أي خدمة جديدة) باسم عشوائي غير قابل للتخمين، وتُشارك
    /// «أي شخص لديه الرابط — للعرض فقط». حدود الخصوصية بصراحة:
    /// من يصله الرابط يستطيع فتح الكشف حتى انتهاء الصلاحية أو
    /// الإلغاء، لذلك الصلاحية قصيرة (7 أيام) والإلغاء يحذف الملف
    /// من Drive نهائيًا، والمنتهية تُحذف عند أول استخدام تالٍ
    /// للخدمة. لا يُرسل شيء تلقائيًا لأي عميل.
    /// </summary>
    public sealed class ClientStatementLinkService
    {
        public static readonly TimeSpan DefaultValidity = TimeSpan.FromDays(7);

        private readonly GoogleDriveSyncService _drive;
        private readonly string _registryPath;

        public ClientStatementLinkService(GoogleDriveSyncService? drive = null, string? registryPath = null)
        {
            _drive = drive ?? new GoogleDriveSyncService();
            _registryPath = registryPath ?? AppProfile.RoamingPath("TripleA", "statement-links.json");
        }

        public sealed class StatementLink
        {
            public string FileId { get; set; } = string.Empty;
            public int ClientId { get; set; }
            public string Url { get; set; } = string.Empty;
            public DateTime CreatedAtUtc { get; set; }
            public DateTime ExpiresAtUtc { get; set; }
        }

        /// <summary>اسم ملف عشوائي 128 بت — لا يحمل اسم العميل ولا رقمه.</summary>
        public static string NewStatementFileName()
        {
            byte[] bytes = RandomNumberGenerator.GetBytes(16);
            return "statement-" + Convert.ToHexString(bytes).ToLowerInvariant() + ".html";
        }

        public async Task<StatementLink> CreateLinkAsync(
            int clientId, string html, TimeSpan? validity = null,
            CancellationToken cancellationToken = default)
        {
            AppProfile.ThrowIfTrial("CreateLinkAsync");
            await CleanupExpiredAsync(cancellationToken);
            var (fileId, url) = await _drive.UploadSharedHtmlAsync(
                NewStatementFileName(), html, cancellationToken);
            var now = DateTime.UtcNow;
            var link = new StatementLink
            {
                FileId = fileId,
                ClientId = clientId,
                Url = url,
                CreatedAtUtc = now,
                ExpiresAtUtc = now + (validity ?? DefaultValidity)
            };
            var links = LoadRegistry();
            links.Add(link);
            SaveRegistry(links);
            return link;
        }

        /// <summary>إلغاء كل روابط عميل: حذف الملفات من Drive ثم من السجل.</summary>
        public async Task<int> RevokeClientLinksAsync(
            int clientId, CancellationToken cancellationToken = default)
        {
            AppProfile.ThrowIfTrial("RevokeClientLinksAsync");
            var links = LoadRegistry();
            var mine = links.Where(l => l.ClientId == clientId).ToList();
            foreach (var link in mine)
                await _drive.DeleteSharedFileAsync(link.FileId, cancellationToken);
            if (mine.Count > 0)
                SaveRegistry(links.Except(mine).ToList());
            return mine.Count;
        }

        /// <summary>حذف الروابط المنتهية من Drive والسجل.</summary>
        public async Task<int> CleanupExpiredAsync(CancellationToken cancellationToken = default)
        {
            AppProfile.ThrowIfTrial("CleanupExpiredAsync");
            var links = LoadRegistry();
            var expired = links.Where(l => l.ExpiresAtUtc <= DateTime.UtcNow).ToList();
            foreach (var link in expired)
            {
                try { await _drive.DeleteSharedFileAsync(link.FileId, cancellationToken); }
                catch { /* ملف محذوف يدويًا أصلًا — يكفي إخراجه من السجل */ }
            }
            if (expired.Count > 0)
                SaveRegistry(links.Except(expired).ToList());
            return expired.Count;
        }

        public IReadOnlyList<StatementLink> ActiveLinksFor(int clientId)
            => LoadRegistry()
                .Where(l => l.ClientId == clientId && l.ExpiresAtUtc > DateTime.UtcNow)
                .ToList();

        private List<StatementLink> LoadRegistry()
        {
            try
            {
                if (!File.Exists(_registryPath)) return new List<StatementLink>();
                return JsonSerializer.Deserialize<List<StatementLink>>(
                    File.ReadAllText(_registryPath)) ?? new List<StatementLink>();
            }
            catch { return new List<StatementLink>(); }
        }

        private void SaveRegistry(List<StatementLink> links)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_registryPath)!);
            File.WriteAllText(_registryPath,
                JsonSerializer.Serialize(links, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
