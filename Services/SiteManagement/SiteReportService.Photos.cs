// SiteReportService.Photos.cs
// جزء من SiteReportService: قراءة صور التقرير وتجهيزها ونزع بياناتها الوصفية — نُقل حرفيًا من SiteReportService.cs بلا تغيير سلوك.
using System.IO;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public partial class SiteReportService
    {
        private static bool IsImageAttachment(SiteAttachment attachment)
        {
            if (!string.IsNullOrWhiteSpace(attachment.FileType))
                return attachment.FileType.Contains("image", StringComparison.OrdinalIgnoreCase);
            var extension = Path.GetExtension(attachment.FileName ?? string.Empty).ToLowerInvariant();
            return extension is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp";
        }

        /// <summary>
        /// مسار الصورة الفعلي: المسجل إن وُجد، وإلا المصغرة، وإلا
        /// بحث بالاسم نفسه داخل ملف العميل (مسارات 278 اليدوية
        /// ومجلدات المراحل) حتى لا تختفي صورة موجودة لمجرد تغير
        /// جذر أو نقل مجلد. لا بحث خارج ملف العميل.
        /// </summary>
        internal static string? ResolvePhotoPath(
            string? filePath, string? thumbnailPath, string? fileName,
            string? clientName, string? clientCode,
            string? clientFilesRootOverride = null)
        {
            if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
                return filePath;
            if (!string.IsNullOrWhiteSpace(thumbnailPath)
                && File.Exists(thumbnailPath))
                return thumbnailPath;
            if (string.IsNullOrWhiteSpace(fileName))
                return filePath;
            try
            {
                string root = clientFilesRootOverride
                    ?? ClientContractFileService.BaseClientFilesPath;
                string clientFolder = ClientContractFileService
                    .ResolveClientFolderPath(root, clientName, clientCode);
                if (!Directory.Exists(clientFolder))
                    return filePath;
                return Directory.EnumerateFiles(
                        clientFolder, Path.GetFileName(fileName),
                        SearchOption.AllDirectories)
                    .FirstOrDefault() ?? filePath;
            }
            catch
            {
                return filePath;
            }
        }

        private static byte[]? TryReadPhotoBytes(string? filePath)
            => TryReadPhoto(filePath).Bytes;

        /// <summary>
        /// يقرأ الصورة مرة واحدة: تاريخ الالتقاط من EXIF الأصل
        /// (قبل النزع)، والبايتات الخارجة منزوعة البيانات الوصفية.
        /// </summary>
        private static (byte[]? Bytes, DateTime? CapturedAt) TryReadPhoto(
            string? filePath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                    return (null, null);
                var raw = File.ReadAllBytes(filePath);
                return (PrepareReportPhotoBytes(raw), ExtractCaptureDate(raw));
            }
            catch
            {
                // تُصرَّح «غير متوفرة» في المستند بدل إسقاط التقرير
                return (null, null);
            }
        }

        /// <summary>
        /// بايتات صورة التقرير: إعادة ترميز مصغّرة (أقصى بعد
        /// 1280) تطبّق اتجاه EXIF قبل نزع بياناته وتحدّ حجم
        /// المستند والذاكرة مهما كثرت الصور المختارة، بلا سقف
        /// عدد يخفي أحدث المراحل. ما تعذّر فك ترميزه يخرج
        /// منزوع البيانات الوصفية إن كان حجمه معقولًا، وإلا
        /// يُعلن غير متوفر بدل تضخيم التقرير.
        /// </summary>
        internal static byte[]? PrepareReportPhotoBytes(byte[] raw)
        {
            var resized = EmployeeAttachmentService.CreateThumbnailBytes(
                raw, maxDimension: 1280);
            if (resized is { Length: > 0 })
                return resized;
            var stripped = StripImageMetadata(raw);
            return stripped is { Length: <= 2_000_000 } ? stripped : null;
        }

        /// <summary>
        /// تاريخ التقاط JPEG من EXIF ‏(DateTimeOriginal ‏0x9003،
        /// وإلا DateTime ‏0x0132 في IFD0). لا حقل تاريخ التقاط في
        /// SiteAttachment، فهذا هو المصدر الوحيد؛ غيابه أو تلف
        /// البنية يعيد null فيُعرض تاريخ الرفع باسمه لا مخترعًا.
        /// </summary>
        internal static DateTime? ExtractCaptureDate(byte[] bytes)
        {
            try
            {
                if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8)
                    return null;
                var i = 2;
                while (i + 4 <= bytes.Length && bytes[i] == 0xFF)
                {
                    var marker = bytes[i + 1];
                    if (marker == 0xDA) break; // بدء بيانات الصورة
                    var length = (bytes[i + 2] << 8) | bytes[i + 3];
                    if (length < 2 || i + 2 + length > bytes.Length)
                        return null;
                    if (marker == 0xE1 && length >= 8
                        && System.Text.Encoding.ASCII.GetString(
                               bytes, i + 4, 6) == "Exif\0\0")
                    {
                        return ParseExifDate(bytes, i + 10, i + 2 + length);
                    }
                    i += 2 + length;
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        private static DateTime? ParseExifDate(byte[] bytes, int tiff, int end)
        {
            if (tiff + 8 > end) return null;
            var little = bytes[tiff] == (byte)'I' && bytes[tiff + 1] == (byte)'I';
            var big = bytes[tiff] == (byte)'M' && bytes[tiff + 1] == (byte)'M';
            if (!little && !big) return null;

            ushort U16(int offset) => little
                ? (ushort)(bytes[offset] | (bytes[offset + 1] << 8))
                : (ushort)((bytes[offset] << 8) | bytes[offset + 1]);
            uint U32(int offset) => little
                ? (uint)(bytes[offset] | (bytes[offset + 1] << 8)
                         | (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24))
                : (uint)((bytes[offset] << 24) | (bytes[offset + 1] << 16)
                         | (bytes[offset + 2] << 8) | bytes[offset + 3]);

            string? ReadAsciiTag(int ifdOffset, ushort tag)
            {
                if (ifdOffset < tiff || ifdOffset + 2 > end) return null;
                var count = U16(ifdOffset);
                for (var e = 0; e < count; e++)
                {
                    var entry = ifdOffset + 2 + e * 12;
                    if (entry + 12 > end) return null;
                    if (U16(entry) != tag || U16(entry + 2) != 2) continue;
                    var size = (int)U32(entry + 4);
                    if (size <= 0) return null;
                    var valueOffset = size <= 4
                        ? entry + 8
                        : tiff + (int)U32(entry + 8);
                    if (valueOffset < tiff || valueOffset + size > end)
                        return null;
                    return System.Text.Encoding.ASCII
                        .GetString(bytes, valueOffset, size)
                        .TrimEnd('\0', ' ');
                }
                return null;
            }

            uint? ReadLongTag(int ifdOffset, ushort tag)
            {
                if (ifdOffset < tiff || ifdOffset + 2 > end) return null;
                var count = U16(ifdOffset);
                for (var e = 0; e < count; e++)
                {
                    var entry = ifdOffset + 2 + e * 12;
                    if (entry + 12 > end) return null;
                    if (U16(entry) == tag)
                        return U32(entry + 8);
                }
                return null;
            }

            var ifd0 = tiff + (int)U32(tiff + 4);
            string? text = null;
            if (ReadLongTag(ifd0, 0x8769) is { } exifOffset)
                text = ReadAsciiTag(tiff + (int)exifOffset, 0x9003);
            text ??= ReadAsciiTag(ifd0, 0x0132);
            if (text == null) return null;
            return DateTime.TryParseExact(text.Trim(),
                       new[] { "yyyy:MM:dd HH:mm:ss", "yyyy:MM:dd HH:mm" },
                       System.Globalization.CultureInfo.InvariantCulture,
                       System.Globalization.DateTimeStyles.None,
                       out var captured)
                && captured.Year >= 1990
                && captured <= DateTime.Now.AddDays(1)
                ? captured
                : null;
        }

        /// <summary>
        /// تكاليف المشروع وتحمل العميل من مصدرين بلا ازدواج:
        /// مصروفات الموقع ProjectCost المرتبطة بالمشروع، وفواتير
        /// الشراء التي دفعها العميل مباشرة (Payer != Office) المعتمدة
        /// المرتبطة بالمشروع نفسه — أو بعقد إشراف المشروع عند غياب
        /// SiteProjectId بشرط ألا يشارك العقد مشروع آخر وألا يختلف
        /// عميل الفاتورة عن عميل المشروع. فاتورة تطابق مصروف موقع
        /// ClientDirect تمامًا (مشروع/تاريخ/مبلغ) تُحسب مرة واحدة
        /// ويُوثَّق منع الازدواج تحذيرًا في التقرير. مبالغ النيابة
        /// PassThrough خارج تكاليف المشروع (قسمها المسترد قائم).
        /// </summary>
        /// <summary>
        /// ينزع بيانات EXIF/GPS والنصوص الوصفية من الصورة قبل
        /// خروجها للعميل، أيًا كانت صيغتها: مقاطع APPn/COM في
        /// JPEG (عدا JFIF وAdobe اللازمين للعرض)، وقطع
        /// eXIf/tEXt/iTXt/zTXt/tIME في PNG، وتعليقات GIF،
        /// وقطع EXIF/XMP في WebP. بنية تالفة أو صيغة مجهولة
        /// تعيد null فتُعلن الصورة غير متوفرة بدل تسريب بياناتها.
        /// </summary>
        internal static byte[]? StripImageMetadata(byte[] bytes)
        {
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xD8)
                return StripJpegMetadata(bytes);
            if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50
                && bytes[2] == 0x4E && bytes[3] == 0x47)
                return StripPngMetadata(bytes);
            if (bytes.Length >= 6 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I'
                && bytes[2] == (byte)'F')
                return StripGifMetadata(bytes);
            if (bytes.Length >= 12
                && System.Text.Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF"
                && System.Text.Encoding.ASCII.GetString(bytes, 8, 4) == "WEBP")
                return StripWebpMetadata(bytes);
            // BMP بلا بيانات وصفية قياسية؛ غيره مجهول فلا يخرج.
            if (bytes.Length >= 2 && bytes[0] == (byte)'B' && bytes[1] == (byte)'M')
                return bytes;
            return null;
        }

        private static byte[]? StripJpegMetadata(byte[] bytes)
        {
            using var output = new MemoryStream();
            output.Write(bytes, 0, 2);
            var i = 2;
            while (i + 4 <= bytes.Length && bytes[i] == 0xFF)
            {
                var marker = bytes[i + 1];
                if (marker == 0xDA) // SOS: بيانات الصورة نفسها بعدها
                {
                    output.Write(bytes, i, bytes.Length - i);
                    return output.ToArray();
                }
                var length = (bytes[i + 2] << 8) | bytes[i + 3];
                if (length < 2 || i + 2 + length > bytes.Length)
                    return null;
                // APP0 ‏(JFIF) وAPP14 ‏(Adobe) للعرض؛ بقية APPn
                // ‏(EXIF/GPS/XMP/ICC/تعليقات) وCOM تُنزع.
                bool keep = marker is not (>= 0xE1 and <= 0xEF) and not 0xFE
                            || marker == 0xEE;
                if (keep)
                    output.Write(bytes, i, 2 + length);
                i += 2 + length;
            }
            return null; // لا SOS: ملف ناقص
        }

        private static byte[]? StripPngMetadata(byte[] bytes)
        {
            using var output = new MemoryStream();
            output.Write(bytes, 0, 8);
            var i = 8;
            var sawIhdr = false;
            var sawIend = false;
            while (i + 12 <= bytes.Length)
            {
                var length = (bytes[i] << 24) | (bytes[i + 1] << 16)
                             | (bytes[i + 2] << 8) | bytes[i + 3];
                if (length < 0 || i + 12 + length > bytes.Length)
                    return null;
                var type = System.Text.Encoding.ASCII.GetString(bytes, i + 4, 4);
                if (!sawIhdr && type != "IHDR")
                    return null;
                sawIhdr = true;
                if (type is not ("eXIf" or "tEXt" or "iTXt" or "zTXt" or "tIME"))
                    output.Write(bytes, i, 12 + length);
                i += 12 + length;
                if (type == "IEND")
                {
                    sawIend = true;
                    break;
                }
            }
            return sawIhdr && sawIend ? output.ToArray() : null;
        }

        private static byte[]? StripGifMetadata(byte[] bytes)
        {
            // ترويسة 6 + واصف شاشة 7 + جدول ألوان عام اختياري
            if (bytes.Length < 13)
                return null;
            var i = 13;
            if ((bytes[10] & 0x80) != 0)
                i += 3 * (1 << ((bytes[10] & 0x07) + 1));
            if (i > bytes.Length)
                return null;
            using var output = new MemoryStream();
            output.Write(bytes, 0, i);

            bool CopySubBlocks(ref int pos, bool copy)
            {
                while (pos < bytes.Length)
                {
                    var size = bytes[pos];
                    if (pos + 1 + size > bytes.Length)
                        return false;
                    if (copy)
                        output.Write(bytes, pos, 1 + size);
                    pos += 1 + size;
                    if (size == 0)
                        return true;
                }
                return false;
            }

            while (i < bytes.Length)
            {
                var introducer = bytes[i];
                if (introducer == 0x3B) // نهاية الملف
                {
                    output.WriteByte(0x3B);
                    return output.ToArray();
                }
                if (introducer == 0x21) // امتداد: التعليق FE يُنزع
                {
                    if (i + 2 > bytes.Length)
                        return null;
                    var label = bytes[i + 1];
                    var start = i;
                    i += 2;
                    // امتداد التطبيق FF: كتلة ثابتة 11 قبل الفرعيات
                    if (label == 0xFF)
                    {
                        if (i + 12 > bytes.Length)
                            return null;
                        i += 12;
                    }
                    if (!CopySubBlocks(ref i, copy: false))
                        return null;
                    if (label != 0xFE)
                        output.Write(bytes, start, i - start);
                    continue;
                }
                if (introducer == 0x2C) // واصف صورة
                {
                    if (i + 10 > bytes.Length)
                        return null;
                    var start = i;
                    var packed = bytes[i + 9];
                    i += 10;
                    if ((packed & 0x80) != 0)
                        i += 3 * (1 << ((packed & 0x07) + 1));
                    if (i >= bytes.Length)
                        return null;
                    i++; // حد أدنى لحجم رمز LZW
                    if (!CopySubBlocks(ref i, copy: false))
                        return null;
                    output.Write(bytes, start, i - start);
                    continue;
                }
                return null;
            }
            return null;
        }

        private static byte[]? StripWebpMetadata(byte[] bytes)
        {
            using var output = new MemoryStream();
            output.Write(bytes, 0, 12);
            var i = 12;
            while (i + 8 <= bytes.Length)
            {
                var type = System.Text.Encoding.ASCII.GetString(bytes, i, 4);
                var length = bytes[i + 4] | (bytes[i + 5] << 8)
                             | (bytes[i + 6] << 16) | (bytes[i + 7] << 24);
                if (length < 0 || i + 8 + length > bytes.Length)
                    return null;
                var padded = length + (length % 2);
                if (type is not ("EXIF" or "XMP "))
                    output.Write(bytes, i, Math.Min(8 + padded, bytes.Length - i));
                i += 8 + padded;
            }
            if (i < bytes.Length)
                return null;
            var result = output.ToArray();
            // حجم RIFF = طول الملف − 8
            var riffSize = result.Length - 8;
            result[4] = (byte)riffSize;
            result[5] = (byte)(riffSize >> 8);
            result[6] = (byte)(riffSize >> 16);
            result[7] = (byte)(riffSize >> 24);
            return result;
        }
    }
}
