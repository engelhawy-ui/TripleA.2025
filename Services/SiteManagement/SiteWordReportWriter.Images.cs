// SiteWordReportWriter.Images.cs
// جزء من SiteWordReportWriter: كشف نوع الصورة وقراءة أبعادها — نُقل حرفيًا من SiteReportService.cs بلا تغيير سلوك.
using System.IO;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    using DocumentFormat.OpenXml;
    using DocumentFormat.OpenXml.Packaging;
    using DocumentFormat.OpenXml.Wordprocessing;

    public sealed partial class SiteWordReportWriter
    {
        private static PartTypeInfo? DetectImagePartType(byte[] bytes)
        {
            if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
                return ImagePartType.Png;
            if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
                return ImagePartType.Jpeg;
            if (bytes.Length >= 6 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F')
                return ImagePartType.Gif;
            if (bytes.Length >= 2 && bytes[0] == (byte)'B' && bytes[1] == (byte)'M')
                return ImagePartType.Bmp;
            return null;
        }

        /// <summary>أبعاد الصورة من ترويستها (PNG/JPEG/GIF/BMP) بلا مكتبة صور.</summary>
        private static (int Width, int Height) ReadImageSize(byte[] bytes)
        {
            try
            {
                // PNG: IHDR عند الإزاحة 16 (عرض/ارتفاع big-endian).
                if (bytes.Length >= 24 && bytes[0] == 0x89 && bytes[1] == 0x50)
                {
                    return (ReadBigEndian32(bytes, 16), ReadBigEndian32(bytes, 20));
                }
                // GIF: little-endian عند 6/8.
                if (bytes.Length >= 10 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I')
                {
                    return (bytes[6] | (bytes[7] << 8), bytes[8] | (bytes[9] << 8));
                }
                // BMP: little-endian عند 18/22.
                if (bytes.Length >= 26 && bytes[0] == (byte)'B' && bytes[1] == (byte)'M')
                {
                    return (ReadLittleEndian32(bytes, 18), Math.Abs(ReadLittleEndian32(bytes, 22)));
                }
                // JPEG: مسح علامات SOF0/SOF2.
                if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xD8)
                {
                    var i = 2;
                    while (i + 9 < bytes.Length)
                    {
                        if (bytes[i] != 0xFF) { i++; continue; }
                        var marker = bytes[i + 1];
                        if (marker is 0xC0 or 0xC1 or 0xC2)
                        {
                            var height = (bytes[i + 5] << 8) | bytes[i + 6];
                            var width = (bytes[i + 7] << 8) | bytes[i + 8];
                            return (width, height);
                        }
                        if (marker == 0xD9 || marker == 0xDA)
                            break;
                        var segmentLength = (bytes[i + 2] << 8) | bytes[i + 3];
                        if (segmentLength < 2)
                            break;
                        i += 2 + segmentLength;
                    }
                }
            }
            catch
            {
                // أبعاد مجهولة: نسبة افتراضية في المستدعي.
            }
            return (0, 0);
        }

        private static int ReadBigEndian32(byte[] bytes, int offset)
            => (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];

        private static int ReadLittleEndian32(byte[] bytes, int offset)
            => bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24);
    }
}
