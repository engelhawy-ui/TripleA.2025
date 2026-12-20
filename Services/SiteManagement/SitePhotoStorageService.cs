using SimpleAccountingAppNew.Models.SiteManagement;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public sealed record StageSuggestion(int StageId, string StageName, int Confidence, DateTime PhotoDate, string Reason);
    public sealed record MobilePhotoPackageItem(string File, string? OriginalName, string? Sha256, string? CapturedAt, int? StageId, string? StageName);
    public sealed record MobilePhotoPackage(string? ProjectCode, int? ProjectId, List<MobilePhotoPackageItem> Items);

    /// <summary>
    /// مسارات موحدة لصور/مرفقات المواقع داخل ملف العميل، وتصنيف
    /// مرحلة مقترح من تاريخ الصورة. لا ينقل ملفات قديمة ولا يغيّر
    /// مسارات قائمة (مثل صور 278)؛ يطبق على الإضافات الجديدة فقط.
    /// </summary>
    public static class SitePhotoStorageService
    {
        public static string StageFolderName(SiteProjectStage? stage) =>
            stage == null ? "00-غير مصنفة" :
            $"{Math.Max(1, stage.SortOrder):00}-{ClientContractFileService.SanitizeName(stage.StageName, "مرحلة")}";

        public static string ProjectPhotosFolder(string clientFilesRoot, string? clientName, string? clientCode,
            string? projectCode, string? projectName)
        {
            string client = ClientContractFileService.ResolveClientFolderPath(clientFilesRoot, clientName, clientCode);
            string project = ClientContractFileService.SanitizeName(
                string.IsNullOrWhiteSpace(projectCode) ? projectName : $"{projectCode} - {projectName}", "مشروع");
            return Path.Combine(client, project, "صور الموقع");
        }

        public static string UnifiedFileName(SiteProjectStage? stage, DateTime date, int sequence, string extension)
        {
            string stageName = stage == null ? "غير مصنفة" :
                ClientContractFileService.SanitizeName(stage.StageName, "مرحلة");
            string ext = (extension ?? string.Empty).Trim().TrimStart('.').ToLowerInvariant();
            string name = $"{stageName}-{date:yyyy-MM-dd}-{Math.Max(1, sequence):000}";
            return ext.Length == 0 ? name : $"{name}.{ext}";
        }

        public static string NextUnifiedPath(string folder, SiteProjectStage? stage, DateTime date, string extension)
        {
            Directory.CreateDirectory(folder);
            for (int seq = 1; ; seq++)
            {
                string candidate = Path.Combine(folder, UnifiedFileName(stage, date, seq, extension));
                if (!File.Exists(candidate)) return candidate;
            }
        }

        public static string Sha256Hex(byte[] data) =>
            Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

        public static string? Sha256HexOfFile(string path)
        {
            try
            {
                using var stream = File.OpenRead(path);
                return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            }
            catch { return null; }
        }

        public static DateTime? PhotoDate(byte[] data, string? fileName)
        {
            // EXIF DateTaken عبر WPF المدمج (بلا مكتبة خارجية).
            try
            {
                using var ms = new MemoryStream(data);
                var frame = BitmapFrame.Create(ms, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnLoad);
                if (frame.Metadata is BitmapMetadata meta && meta.DateTaken is { } taken &&
                    DateTime.TryParse(taken, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                    return parsed;
            }
            catch { /* اسم الملف هو البديل */ }

            string name = Path.GetFileNameWithoutExtension(fileName ?? string.Empty);
            foreach (Match m in Regex.Matches(name, @"(20\d{2})[-_]?([01]\d)[-_]?([0-3]\d)"))
            {
                if (DateTime.TryParseExact($"{m.Groups[1].Value}-{m.Groups[2].Value}-{m.Groups[3].Value}",
                        "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    return d;
            }
            return null;
        }

        public static StageSuggestion? SuggestStage(DateTime? photoDate, IEnumerable<SiteProjectStage> stages)
        {
            if (photoDate == null) return null;
            var date = photoDate.Value.Date;
            var list = stages.OrderBy(s => s.SortOrder).ToList();
            var inside = list.Where(s =>
            {
                var start = (s.ActualStartDate ?? s.PlannedStartDate)?.Date;
                var end = (s.ActualEndDate ?? s.PlannedEndDate)?.Date;
                return start != null && end != null && date >= start && date <= end;
            }).ToList();
            if (inside.Count == 1)
                return new StageSuggestion(inside[0].Id, inside[0].StageName, 95, date,
                    "تاريخ الصورة داخل فترة المرحلة");
            if (inside.Count > 1)
                return new StageSuggestion(inside[0].Id, inside[0].StageName, 55, date,
                    "تاريخ الصورة داخل أكثر من مرحلة متداخلة");

            SiteProjectStage? nearest = null; double best = double.MaxValue;
            foreach (var s in list)
            {
                var start = (s.ActualStartDate ?? s.PlannedStartDate)?.Date;
                var end = (s.ActualEndDate ?? s.PlannedEndDate)?.Date;
                if (start == null || end == null) continue;
                double distance = date < start ? (start.Value - date).TotalDays :
                                  date > end ? (date - end.Value).TotalDays : 0;
                if (distance < best) { best = distance; nearest = s; }
            }
            if (nearest != null && best <= 14)
                return new StageSuggestion(nearest.Id, nearest.StageName, 70, date,
                    $"أقرب مرحلة لتاريخ الصورة بفارق {best:0} يوم");
            return null;
        }

        public static MobilePhotoPackage ParseMobilePackage(string manifestJson)
        {
            using var doc = JsonDocument.Parse(manifestJson);
            var root = doc.RootElement;
            string? projectCode = null; int? projectId = null;
            int? packageStageId = null; string? packageStageName = null;
            if (root.TryGetProperty("project", out var project) && project.ValueKind == JsonValueKind.Object)
            {
                projectCode = project.TryGetProperty("code", out var pc) ? pc.GetString() : null;
                projectId = project.TryGetProperty("id", out var pi) && pi.TryGetInt32(out var piv) ? piv : null;
            }
            else
            {
                projectCode = root.TryGetProperty("projectCode", out var pc) ? pc.GetString() : null;
                projectId = root.TryGetProperty("projectId", out var pi) && pi.TryGetInt32(out var piv) ? piv : null;
            }
            if (root.TryGetProperty("stage", out var stage) && stage.ValueKind == JsonValueKind.Object)
            {
                packageStageId = stage.TryGetProperty("id", out var si) && si.TryGetInt32(out var siv) ? siv : null;
                packageStageName = stage.TryGetProperty("name", out var sn) ? sn.GetString() : null;
            }
            var items = new List<MobilePhotoPackageItem>();
            if (root.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    string file = item.TryGetProperty("storedFileName", out var sf) ? sf.GetString() ?? string.Empty :
                        item.TryGetProperty("file", out var f) ? f.GetString() ?? string.Empty : string.Empty;
                    // مسار آمن داخل الحزمة فقط: لا مطلق ولا صعود لمجلد أعلى
                    file = file.Replace('\\', '/').TrimStart('/');
                    if (string.IsNullOrWhiteSpace(file) || file.Split('/').Contains("..")) continue;
                    items.Add(new MobilePhotoPackageItem(
                        file,
                        item.TryGetProperty("originalFileName", out var on) ? on.GetString() :
                            item.TryGetProperty("originalName", out var on2) ? on2.GetString() : null,
                        item.TryGetProperty("sha256", out var sh) ? sh.GetString() : null,
                        item.TryGetProperty("exifDateTimeOriginal", out var ca) ? ca.GetString() :
                            item.TryGetProperty("capturedAt", out var ca2) ? ca2.GetString() : null,
                        item.TryGetProperty("stageId", out var isi) && isi.TryGetInt32(out var isiv) ? isiv : packageStageId,
                        item.TryGetProperty("stageName", out var isn) ? isn.GetString() : packageStageName));
                }
            }
            return new MobilePhotoPackage(projectCode, projectId, items);
        }
    }
}
