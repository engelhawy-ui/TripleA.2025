using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// محلّل جداول الرسم الإنشائي (جداول الكمرات/القواعد/الأعمدة/الفتحات).
    /// خدمة نقية بلا واجهة: تأخذ نصوص الرسم (TEXT/MTEXT) بمواضعها وتجمّعها
    /// في جداول، أو تأخذ صفوف TABLE جاهزة، وترجع جداول مصنّفة مع قيم رقمية
    /// مستخرجة (أبعاد ×، تسليح Ø، أعداد) ودرجة ثقة لمراجعة المهندس.
    /// الوحدات في الصفوف المحلّلة: العرض/العمق/السمك/الارتفاع بالسم، الطول بالمتر.
    /// </summary>
    public static class CadScheduleParser
    {
        // ---------- نماذج الإدخال/الإخراج ----------

        public class CadTextItem
        {
            public string Text { get; set; } = "";
            public double X { get; set; }
            public double Y { get; set; }
            public double Height { get; set; } = 1;
            public string Layer { get; set; } = "";
        }

        public enum CadScheduleType { Beams, Columns, Footings, Openings, Unknown }

        public class CadRebar
        {
            public int Count { get; set; }
            public double DiameterMm { get; set; }
            public override string ToString() => $"{Count}Ø{DiameterMm:0.#}";
        }

        public class CadScheduleRow
        {
            public string[] Cells { get; set; } = Array.Empty<string>();
            public string Code { get; set; } = "";          // الرمز/النوع مثل ب1، ق2، عمود ع1
            public double? WidthCm { get; set; }
            public double? DepthCm { get; set; }            // عمق الكمرة/ارتفاع القطاع
            public double? ThicknessCm { get; set; }
            public double? HeightCm { get; set; }           // ارتفاع الفتحة/العمود
            public double? LengthM { get; set; }
            public int? Count { get; set; }
            public List<CadRebar> Rebar { get; set; } = new List<CadRebar>();
            public List<double> Numbers { get; set; } = new List<double>(); // كل الأرقام في الصف
        }

        public class CadSchedule
        {
            public CadScheduleType Type { get; set; } = CadScheduleType.Unknown;
            public string Title { get; set; } = "";
            public string[] Headers { get; set; } = Array.Empty<string>();
            public List<string[]> Rows { get; set; } = new List<string[]>(); // خام، بدون صف العناوين
            public List<CadScheduleRow> ParsedRows { get; set; } = new List<CadScheduleRow>();
            public double Confidence { get; set; } // 0..1
            public double MinX { get; set; } public double MaxX { get; set; }
            public double MinY { get; set; } public double MaxY { get; set; }
        }

        // ---------- كلمات مفتاحية ----------

        private static readonly (string Key, string[] Words)[] HeaderKeywords =
        {
            ("code",      new[] { "النوع", "الرمز", "الكود", "الاسم", "type", "mark", "code", "name", "id" }),
            ("width",     new[] { "العرض", "عرض", "width", "b" }),
            ("length",    new[] { "الطول", "طول", "length", "span", "l" }),
            ("depth",     new[] { "العمق", "عمق", "depth", "d" }),
            ("height",    new[] { "الارتفاع", "ارتفاع", "height", "h" }),
            ("thickness", new[] { "السمك", "سمك", "thickness", "t" }),
            ("count",     new[] { "العدد", "عدد", "الكمية", "count", "qty", "no", "quantity" }),
            ("rebar",     new[] { "التسليح", "تسليح", "الحديد", "rebar", "reinforcement", "steel" }),
            ("section",   new[] { "القطاع", "قطاع", "المقاس", "مقاس", "الأبعاد", "ابعاد", "section", "size", "dim" }),
            ("notes",     new[] { "ملاحظات", "ملحوظة", "notes", "remark" }),
        };

        private static readonly (CadScheduleType Type, string[] Words)[] TitleKeywords =
        {
            (CadScheduleType.Beams,    new[] { "الكمرات", "كمرات", "كمرة", "beams", "beam schedule" }),
            (CadScheduleType.Columns,  new[] { "الأعمدة", "الاعمدة", "أعمدة", "اعمدة", "عمود", "columns", "column schedule" }),
            (CadScheduleType.Footings, new[] { "القواعد", "قواعد", "قاعدة", "footings", "footing schedule", "foundations" }),
            (CadScheduleType.Openings, new[] { "الفتحات", "فتحات", "الأبواب", "الابواب", "الشبابيك", "النوافذ", "openings", "door schedule", "window schedule" }),
        };

        // ---------- نقطة الدخول 1: نصوص الرسم بمواضعها ----------

        public static List<CadSchedule> Parse(IReadOnlyList<CadTextItem> texts)
        {
            var result = new List<CadSchedule>();
            if (texts == null) return result;
            var items = texts.Where(t => t != null && !string.IsNullOrWhiteSpace(t.Text))
                             .Select(t => new CadTextItem
                             {
                                 Text = t.Text.Trim(), X = t.X, Y = t.Y,
                                 Height = t.Height > 0 ? t.Height : 1, Layer = t.Layer ?? ""
                             }).ToList();
            if (items.Count < 4) return result;

            double medH = Median(items.Select(i => i.Height));
            if (medH <= 0) medH = 1;

            // 1) تجميع في صفوف حسب Y (تسامح نسبي لارتفاع النص)
            var rows = ClusterRows(items, medH);
            // 2) فصل الصف عند فجوات X الكبيرة (جدولان جنبًا إلى جنب على نفس الارتفاع)
            rows = SplitRowSegments(rows, medH);

            // 3) تجميع الصفوف المتجاورة رأسيًا والمتداخلة أفقيًا في مناطق جداول
            var groups = new List<List<RowCluster>>();
            foreach (var row in rows.Where(r => r.Cells.Count >= 2))
            {
                double rMin = row.Cells.Min(c => c.X), rMax = row.Cells.Max(c => c.X);
                var group = groups.FirstOrDefault(g =>
                    Math.Abs(g.Min(r => r.Y) - row.Y) <= medH * 4.0 &&
                    rMin <= g.SelectMany(r => r.Cells).Max(c => c.X) + medH * 4 &&
                    rMax >= g.SelectMany(r => r.Cells).Min(c => c.X) - medH * 4);
                if (group == null) { group = new List<RowCluster>(); groups.Add(group); }
                group.Add(row);
            }
            foreach (var g in groups) g.Sort((a, b) => b.Y.CompareTo(a.Y));

            foreach (var group in groups)
            {
                if (group.Count < 2) continue; // صف واحد = تسميات متناثرة، ليس جدولًا
                var schedule = BuildFromGroup(group, rows, medH);
                if (schedule != null) result.Add(schedule);
            }
            return result;
        }

        // ---------- نقطة الدخول 2: صفوف TABLE جاهزة ----------

        public static CadSchedule ParseRows(IReadOnlyList<string[]> rows, string title = "")
        {
            if (rows == null || rows.Count == 0) return null;
            var clean = rows.Where(r => r != null && r.Any(c => !string.IsNullOrWhiteSpace(c)))
                            .Select(r => r.Select(c => (c ?? "").Trim()).ToArray()).ToList();
            if (clean.Count == 0) return null;
            // عنوان محتمل في أول صف مفرد
            if (string.IsNullOrWhiteSpace(title) && clean.Count > 1 &&
                clean[0].Count(c => c.Length > 0) == 1 && IsTitleText(clean[0].First(c => c.Length > 0)))
            {
                title = clean[0].First(c => c.Length > 0);
                clean.RemoveAt(0);
            }
            return BuildSchedule(clean, title, alignmentScore: 1.0);
        }

        // ---------- بناء جدول من منطقة نصية ----------

        private class RowCluster
        {
            public double Y;
            public List<CadTextItem> Cells = new List<CadTextItem>(); // مرتبة X تصاعديًا
        }

        private static List<RowCluster> ClusterRows(List<CadTextItem> items, double medH)
        {
            var rows = new List<RowCluster>();
            foreach (var item in items.OrderByDescending(i => i.Y).ThenBy(i => i.X))
            {
                double tol = Math.Max(medH, item.Height) * 0.7;
                var row = rows.FirstOrDefault(r => Math.Abs(r.Y - item.Y) <= tol);
                if (row == null) { row = new RowCluster { Y = item.Y }; rows.Add(row); }
                row.Cells.Add(item);
                row.Y = row.Cells.Average(c => c.Y);
            }
            foreach (var r in rows) r.Cells = r.Cells.OrderBy(c => c.X).ToList();
            return rows.OrderByDescending(r => r.Y).ToList();
        }

        /// <summary>فصل خلايا الصف عند فجوة X أكبر بكثير من تباعد الأعمدة المعتاد.</summary>
        private static List<RowCluster> SplitRowSegments(List<RowCluster> rows, double medH)
        {
            var gaps = new List<double>();
            foreach (var r in rows)
                for (int i = 1; i < r.Cells.Count; i++)
                    gaps.Add(r.Cells[i].X - r.Cells[i - 1].X);
            double threshold = Math.Max(12 * medH, gaps.Count > 0 ? 4 * Median(gaps) : 0);
            var result = new List<RowCluster>();
            foreach (var r in rows)
            {
                var seg = new RowCluster { Y = r.Y };
                foreach (var cell in r.Cells)
                {
                    if (seg.Cells.Count > 0 && cell.X - seg.Cells[seg.Cells.Count - 1].X > threshold)
                    { result.Add(seg); seg = new RowCluster { Y = r.Y }; }
                    seg.Cells.Add(cell);
                }
                if (seg.Cells.Count > 0) result.Add(seg);
            }
            return result.OrderByDescending(r => r.Y).ThenBy(r => r.Cells[0].X).ToList();
        }

        private static CadSchedule BuildFromGroup(List<RowCluster> group, List<RowCluster> allRows, double medH)
        {
            // أعمدة: تجميع مواضع X عبر الصفوف
            double colTol = medH * 3.0;
            var colCenters = new List<double>();
            foreach (var cell in group.SelectMany(r => r.Cells).OrderBy(c => c.X))
            {
                if (!colCenters.Any(c => Math.Abs(c - cell.X) <= colTol)) colCenters.Add(cell.X);
            }
            if (colCenters.Count < 2) return null;

            // درجة المحاذاة: نسبة الخلايا القريبة من مركز عمود يظهر في صفوف متعددة
            var colRowHits = colCenters.Select(_ => 0).ToArray();
            var grid = new List<string[]>();
            foreach (var row in group)
            {
                var cells = new string[colCenters.Count];
                for (int i = 0; i < cells.Length; i++) cells[i] = "";
                foreach (var cell in row.Cells)
                {
                    int idx = NearestIndex(colCenters, cell.X);
                    cells[idx] = string.IsNullOrEmpty(cells[idx]) ? cell.Text : cells[idx] + " " + cell.Text;
                    colRowHits[idx]++;
                }
                grid.Add(cells);
            }
            double alignment = colRowHits.Count(h => h >= Math.Max(2, group.Count * 0.5))
                               / (double)colCenters.Count;
            if (alignment < 0.5 && group.Count < 3) return null; // غالبًا تسميات متناثرة

            // العنوان: أقرب صف مفرد فوق الجدول يحتوي «جدول» أو كلمة نوع
            string title = "";
            double topY = group.Max(r => r.Y);
            double gMinX = group.SelectMany(r => r.Cells).Min(c => c.X);
            double gMaxX = group.SelectMany(r => r.Cells).Max(c => c.X);
            var titleRow = allRows.Where(r => r.Cells.Count == 1 && r.Y > topY && r.Y - topY <= medH * 5
                                              && r.Cells[0].X >= gMinX - medH * 4
                                              && r.Cells[0].X <= gMaxX + medH * 4)
                                  .OrderBy(r => r.Y).FirstOrDefault(r => IsTitleText(r.Cells[0].Text));
            if (titleRow != null) title = titleRow.Cells[0].Text;

            var schedule = BuildSchedule(grid, title, alignment);
            if (schedule == null) return null;
            schedule.MinX = group.SelectMany(r => r.Cells).Min(c => c.X);
            schedule.MaxX = group.SelectMany(r => r.Cells).Max(c => c.X);
            schedule.MinY = group.Min(r => r.Y);
            schedule.MaxY = group.Max(r => r.Y);
            return schedule;
        }

        private static CadSchedule BuildSchedule(List<string[]> grid, string title, double alignmentScore)
        {
            if (grid.Count == 0) return null;
            // صف العناوين: أول صف فيه خليتا كلمات مفتاحية على الأقل (أو واحدة ونسبتها عالية)
            int headerIdx = -1; string[] headers = Array.Empty<string>();
            for (int i = 0; i < Math.Min(grid.Count, 3); i++)
            {
                int hits = grid[i].Count(c => HeaderKeyOf(c) != null);
                if (hits >= 2 || (hits >= 1 && grid[i].Count(c => c.Length > 0) <= 2))
                { headerIdx = i; headers = grid[i]; break; }
            }
            var dataRows = grid.Where((_, i) => i != headerIdx)
                               .Where(r => r.Any(c => c.Length > 0)).ToList();
            if (dataRows.Count == 0) return null;

            var schedule = new CadSchedule
            {
                Title = title ?? "",
                Headers = headers,
                Rows = dataRows,
                Type = Classify(title, headers, dataRows),
            };
            schedule.ParsedRows = dataRows.Select(r => ParseRow(r, headers)).ToList();

            double conf = 0.35 * alignmentScore
                        + (headerIdx >= 0 ? 0.30 : 0)
                        + (!string.IsNullOrEmpty(title) ? 0.20 : 0)
                        + Math.Min(0.15, dataRows.Count * 0.05);
            schedule.Confidence = Math.Round(Math.Min(1.0, conf), 2);
            return schedule;
        }

        private static CadScheduleType Classify(string title, string[] headers, List<string[]> rows)
        {
            string t = NormalizeText(title ?? "");
            foreach (var (type, words) in TitleKeywords)
                if (words.Any(w => t.Contains(NormalizeText(w)))) return type;

            var keys = headers.Select(HeaderKeyOf).Where(k => k != null).ToHashSet();
            string all = NormalizeText(string.Join(" ", headers.Concat(rows.SelectMany(r => r))));
            if (all.Contains("باب") || all.Contains("شباك") || all.Contains("نافذه") || all.Contains("نافذة"))
                return CadScheduleType.Openings;
            if (keys.Contains("rebar") && (keys.Contains("depth") || keys.Contains("section")))
                return CadScheduleType.Beams;
            if (all.Contains("قاعده") || all.Contains("قاعدة")) return CadScheduleType.Footings;
            if (all.Contains("عمود")) return CadScheduleType.Columns;
            if (all.Contains("كمره") || all.Contains("كمرة")) return CadScheduleType.Beams;
            return CadScheduleType.Unknown;
        }

        // ---------- تحليل صف بيانات ----------

        private static CadScheduleRow ParseRow(string[] cells, string[] headers)
        {
            var row = new CadScheduleRow { Cells = cells };
            for (int i = 0; i < cells.Length; i++)
            {
                string cell = cells[i];
                if (string.IsNullOrWhiteSpace(cell)) continue;
                string key = i < headers.Length ? HeaderKeyOf(headers[i]) : null;

                var rebar = ParseRebar(cell);
                if (rebar.Count > 0) row.Rebar.AddRange(rebar);

                var dim = ParseDimension(cell);
                var nums = ExtractNumbers(cell);
                row.Numbers.AddRange(nums);

                switch (key)
                {
                    case "code": if (row.Code == "") row.Code = cell.Trim(); break;
                    case "width": row.WidthCm ??= ToCm(FirstNumber(cell)); break;
                    case "depth": row.DepthCm ??= ToCm(FirstNumber(cell)); break;
                    case "height": row.HeightCm ??= ToCm(FirstNumber(cell), metersBelow: 10); break;
                    case "thickness": row.ThicknessCm ??= ToCm(FirstNumber(cell)); break;
                    case "length": row.LengthM ??= ToM(FirstNumber(cell)); break;
                    case "count":
                        var n = FirstNumber(cell);
                        if (n.HasValue) row.Count ??= (int)Math.Round(n.Value);
                        break;
                    case "section":
                        if (dim.HasValue) { row.WidthCm ??= ToCm(dim.Value.A); row.DepthCm ??= ToCm(dim.Value.B); }
                        break;
                }
                // بلا عنوان: أبعاد × تملأ العرض/العمق، وأول خلية نصية هي الرمز
                if (key == null)
                {
                    if (dim.HasValue && row.WidthCm == null)
                    { row.WidthCm = ToCm(dim.Value.A); row.DepthCm ??= ToCm(dim.Value.B); }
                    else if (row.Code == "" && nums.Count == 0) row.Code = cell.Trim();
                    else if (row.Code == "" && Regex.IsMatch(NormalizeDigits(cell), @"^[\u0600-\u06FFA-Za-z]{1,4}\s*-?\s*\d+$"))
                        row.Code = cell.Trim();
                }
            }
            return row;
        }

        // ---------- أرقام وأبعاد وتسليح ----------

        /// <summary>توحيد الأرقام العربية المشرقية والمغربية والفواصل العشرية.</summary>
        public static string NormalizeDigits(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var chars = s.Select(ch =>
            {
                if (ch >= '٠' && ch <= '٩') return (char)('0' + (ch - '٠'));
                if (ch >= '۰' && ch <= '۹') return (char)('0' + (ch - '۰'));
                if (ch == '٫') return '.';
                if (ch == '٬') return ',';
                return ch;
            }).ToArray();
            return new string(chars);
        }

        public static List<double> ExtractNumbers(string s)
        {
            var list = new List<double>();
            if (string.IsNullOrWhiteSpace(s)) return list;
            string n = NormalizeDigits(s);
            foreach (Match m in Regex.Matches(n, @"\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:[.,]\d+)?"))
            {
                string v = m.Value;
                // فاصلة آلاف: 1,250 ← 1250 ؛ فاصلة عشرية: 4,5 ← 4.5
                if (Regex.IsMatch(v, @"^\d{1,3}(,\d{3})+(\.\d+)?$")) v = v.Replace(",", "");
                else v = v.Replace(',', '.');
                if (double.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out double d))
                    list.Add(d);
            }
            return list;
        }

        public static double? FirstNumber(string s)
        {
            var nums = ExtractNumbers(s);
            // تجنّب رقم الرمز (ب1) إذا كانت الخلية رمزًا فقط
            if (nums.Count == 1 && Regex.IsMatch(NormalizeDigits(s ?? "").Trim(),
                    @"^[\u0600-\u06FFA-Za-z]{1,4}\s*-?\s*\d+$")) return null;
            return nums.Count > 0 ? nums[0] : (double?)null;
        }

        /// <summary>أبعاد مثل 25×60 أو 25x60 أو 90*220 أو 1.5×2.0×0.6 (أول رقمين).</summary>
        public static (double A, double B)? ParseDimension(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            string n = NormalizeDigits(s);
            var m = Regex.Match(n, @"(\d+(?:[.,]\d+)?)\s*[×xX\*]\s*(\d+(?:[.,]\d+)?)");
            if (!m.Success) return null;
            double a = ParseLoose(m.Groups[1].Value), b = ParseLoose(m.Groups[2].Value);
            return (a, b);
        }

        /// <summary>تسليح: 4Ø16 / 4فاي16 / 5#16 / Ø16×4 / 4 قطر 16.
        /// صيغ رسومات SHX القديمة: 7 %%c 8 = 7Ø8 (عدد %%c قطر)،
        /// و16è8 = 8Ø16 (قطر è عدد — الترتيب معكوس بصرياً).</summary>
        public static List<CadRebar> ParseRebar(string s)
        {
            var list = new List<CadRebar>();
            if (string.IsNullOrWhiteSpace(s)) return list;
            string n = NormalizeDigits(s);
            foreach (Match m in Regex.Matches(n,
                @"(\d+)\s*(?:Ø|ø|Φ|φ|فاي|فاى|#|قطر|%%[cC])\s*(\d+(?:[.,]\d+)?)"))
                list.Add(new CadRebar { Count = int.Parse(m.Groups[1].Value), DiameterMm = ParseLoose(m.Groups[2].Value) });
            // SHX: القطر أولاً ثم è ثم العدد (16è8 ← 8 أسياخ قطر 16)
            foreach (Match m in Regex.Matches(n,
                @"(\d+(?:[.,]\d+)?)\s*[èé]\s*(\d+)"))
                list.Add(new CadRebar { Count = int.Parse(m.Groups[2].Value), DiameterMm = ParseLoose(m.Groups[1].Value) });
            if (list.Count == 0)
                foreach (Match m in Regex.Matches(n,
                    @"(?:Ø|ø|Φ|φ|فاي|فاى|#)\s*(\d+(?:[.,]\d+)?)\s*[×xX\*]\s*(\d+)"))
                    list.Add(new CadRebar { Count = int.Parse(m.Groups[2].Value), DiameterMm = ParseLoose(m.Groups[1].Value) });
            return list;
        }

        /// <summary>تحويل قيمة قطاع إلى سم: أقل من metersBelow = متر، أكبر من 300 = مم.
        /// الارتفاع يستخدم عتبة 10 (عمود 3.2م) وباقي القطاعات 3 (سمك 5سم لا يتحول).</summary>
        public static double? ToCm(double? v, double metersBelow = 3)
        {
            if (!v.HasValue) return null;
            double x = v.Value;
            if (x <= 0) return null;
            if (x < metersBelow) return x * 100;
            if (x > 300) return x / 10;
            return x;
        }

        /// <summary>تحويل طول إلى متر: أكبر من 50 = سم.</summary>
        public static double? ToM(double? v)
        {
            if (!v.HasValue) return null;
            double x = v.Value;
            if (x <= 0) return null;
            return x > 50 ? x / 100 : x;
        }

        // ---------- أدوات داخلية ----------

        private static double ParseLoose(string v) =>
            double.TryParse(v.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out double d) ? d : 0;

        private static string NormalizeText(string s) =>
            NormalizeDigits(s ?? "").Trim().ToLowerInvariant()
                .Replace("إ", "ا").Replace("أ", "ا").Replace("آ", "ا").Replace("ة", "ه").Replace("ى", "ي");

        private static string HeaderKeyOf(string cell)
        {
            if (string.IsNullOrWhiteSpace(cell)) return null;
            string n = NormalizeText(cell);
            foreach (var (key, words) in HeaderKeywords)
                foreach (var w in words)
                {
                    string nw = NormalizeText(w);
                    if (nw.Length <= 2 ? n == nw : n.Contains(nw)) return key;
                }
            return null;
        }

        private static bool IsTitleText(string s)
        {
            string n = NormalizeText(s);
            if (n.Contains("جدول") || n.Contains("schedule")) return true;
            return TitleKeywords.Any(tk => tk.Words.Any(w => n.Contains(NormalizeText(w))));
        }

        private static int NearestIndex(List<double> centers, double x)
        {
            int best = 0; double bd = double.MaxValue;
            for (int i = 0; i < centers.Count; i++)
            {
                double d = Math.Abs(centers[i] - x);
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        private static double Median(IEnumerable<double> values)
        {
            var sorted = values.OrderBy(v => v).ToList();
            if (sorted.Count == 0) return 0;
            return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2]
                                         : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
        }
    }
}
