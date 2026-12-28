// TimelinePng.Drawing.cs
// جزء من TimelinePng: حروف الرسم النقطي وترميز PNG — نُقل حرفيًا من ClientProjectReportBuilder.cs بلا تغيير سلوك.
using System.IO;
using System.IO.Compression;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public static partial class TimelinePng
    {
        // خط نقطي 3×5 للأرقام والشرطة فقط — محور التواريخ وأرقام
        // الصفوف لاتينية، والنص العربي في تعليق الصورة لا داخلها.
        private static readonly Dictionary<char, string[]> Glyphs = new()
        {
            ['0'] = new[] { "111", "101", "101", "101", "111" },
            ['1'] = new[] { "010", "110", "010", "010", "111" },
            ['2'] = new[] { "111", "001", "111", "100", "111" },
            ['3'] = new[] { "111", "001", "111", "001", "111" },
            ['4'] = new[] { "101", "101", "111", "001", "001" },
            ['5'] = new[] { "111", "100", "111", "001", "111" },
            ['6'] = new[] { "111", "100", "111", "101", "111" },
            ['7'] = new[] { "111", "001", "010", "010", "010" },
            ['8'] = new[] { "111", "101", "111", "101", "111" },
            ['9'] = new[] { "111", "101", "111", "001", "111" },
            ['-'] = new[] { "000", "000", "111", "000", "000" }
        };

        private static void DrawText(byte[] pixels, int width, string text,
            int x, int y, int scale, byte r, byte g, byte b)
        {
            var cursor = x;
            foreach (var ch in text)
            {
                if (Glyphs.TryGetValue(ch, out var glyph))
                {
                    for (var row = 0; row < glyph.Length; row++)
                    for (var col = 0; col < glyph[row].Length; col++)
                    {
                        if (glyph[row][col] != '1') continue;
                        Fill(pixels, width,
                            cursor + col * scale, y + row * scale,
                            cursor + (col + 1) * scale, y + (row + 1) * scale,
                            r, g, b);
                    }
                }
                cursor += 4 * scale;
            }
        }

        private static void Fill(byte[] pixels, int width,
            int x1, int y1, int x2, int y2, byte r, byte g, byte b)
        {
            x1 = Math.Max(0, x1); y1 = Math.Max(0, y1);
            x2 = Math.Min(width, x2);
            var height = pixels.Length / (width * 3);
            y2 = Math.Min(height, y2);
            for (var y = y1; y < y2; y++)
            for (var x = x1; x < x2; x++)
            {
                var offset = (y * width + x) * 3;
                pixels[offset] = r;
                pixels[offset + 1] = g;
                pixels[offset + 2] = b;
            }
        }

        internal static byte[] EncodePng(int width, int height, byte[] rgb)
        {
            using var output = new MemoryStream();
            output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            var ihdr = new byte[13];
            WriteBigEndian(ihdr, 0, width);
            WriteBigEndian(ihdr, 4, height);
            ihdr[8] = 8;  // bit depth
            ihdr[9] = 2;  // truecolor
            WriteChunk(output, "IHDR", ihdr);

            using var raw = new MemoryStream();
            for (var y = 0; y < height; y++)
            {
                raw.WriteByte(0);
                raw.Write(rgb, y * width * 3, width * 3);
            }
            using var compressed = new MemoryStream();
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            {
                var bytes = raw.ToArray();
                zlib.Write(bytes, 0, bytes.Length);
            }
            WriteChunk(output, "IDAT", compressed.ToArray());
            WriteChunk(output, "IEND", Array.Empty<byte>());
            return output.ToArray();
        }

        private static void WriteChunk(Stream output, string type, byte[] data)
        {
            var length = new byte[4];
            WriteBigEndian(length, 0, data.Length);
            output.Write(length);
            var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
            output.Write(typeBytes);
            output.Write(data);
            var crcData = typeBytes.Concat(data).ToArray();
            var crc = new byte[4];
            WriteBigEndian(crc, 0, (int)Crc32(crcData));
            output.Write(crc);
        }

        private static void WriteBigEndian(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)(value >> 24);
            buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8);
            buffer[offset + 3] = (byte)value;
        }

        private static uint Crc32(byte[] data)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var b in data)
            {
                crc ^= b;
                for (var i = 0; i < 8; i++)
                    crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
            }
            return crc ^ 0xFFFFFFFFu;
        }
    }
}
