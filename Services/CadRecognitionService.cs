using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using netDxf;
using netDxf.Blocks;
using netDxf.Entities;
using netDxf.Header;
using netDxf.Units;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// محرك التعرف على الرسم (DXF) — خدمة نقية بلا واجهة، قابلة للاختبار Headless.
    /// يقرأ الطبقات والكيانات (خطوط/بوليلاين/بلوكات/نصوص/هاتش/أبعاد) ويتعرف على:
    /// أعمدة، كمرات، قواعد، فتحات (أبواب/شبابيك)، حوائط بسمكها (نص طوبة/طوبة)،
    /// وجداول الجدولة (جدول الكمرات/القواعد/الفتحات) من شبكات النصوص.
    /// كل عنصر مكتشف له درجة ثقة ومصدر، ويُعرض للمراجعة والتعديل قبل أي حساب —
    /// لا يُعتمد التعرف صامتاً أبداً.
    /// ملحوظة: netDxf لا يدعم كيان ACAD_TABLE، لذا تُقرأ الجداول من النصوص المرسومة
    /// (وهي الصورة الشائعة في لوحات المكاتب المصرية). ملفات DWG تحتاج تصدير DXF
    /// من AutoCAD (Save As → DXF) للتعرف العميق.
    /// </summary>
    public static class CadRecognitionService
    {
        public enum CadCategory
        {
            Unknown, Column, Beam, Footing, Wall, Door, Window,
            Grid, Dimension, Text, Rebar, Hatch, Slab, Stair, Furniture,
            TieBeam, Electrical, Plumbing, Border, Other
        }

        public static string CategoryName(CadCategory c) => c switch
        {
            CadCategory.Column => "أعمدة",
            CadCategory.Beam => "كمرات",
            CadCategory.Footing => "قواعد",
            CadCategory.Wall => "حوائط",
            CadCategory.Door => "أبواب",
            CadCategory.Window => "شبابيك",
            CadCategory.Grid => "محاور",
            CadCategory.Dimension => "أبعاد",
            CadCategory.Text => "نصوص",
            CadCategory.Rebar => "تسليح",
            CadCategory.Hatch => "هاتش",
            CadCategory.Slab => "بلاطات",
            CadCategory.Stair => "سلالم",
            CadCategory.Furniture => "فرش",
            CadCategory.TieBeam => "سملات/ميدات",
            CadCategory.Electrical => "كهرباء",
            CadCategory.Plumbing => "سباكة/صحي",
            CadCategory.Border => "حدود/إطار",
            CadCategory.Other => "أخرى",
            _ => "غير مصنفة"
        };

        public static CadCategory CategoryFromName(string name) =>
            Enum.GetValues(typeof(CadCategory)).Cast<CadCategory>()
                .FirstOrDefault(c => CategoryName(c) == (name ?? "").Trim());

        public class LayerInfo
        {
            public string Name { get; set; } = "";
            public int EntityCount { get; set; }
            public string EntityTypes { get; set; } = "";
            public CadCategory Category { get; set; }
            public string CategoryArabic
            {
                get => CategoryName(Category);
                set => Category = CategoryFromName(value);
            }
            public int Confidence { get; set; }
        }

        /// <summary>عنصر إنشائي مكتشف — صف قابل للتحرير في جدول المراجعة. كل الأبعاد بالمتر.</summary>
        public class DetectedElement
        {
            public bool Include { get; set; } = true;
            public string Name { get; set; } = "";        // C1 / B1 / F1 / D1 / W1...
            public double Width { get; set; }              // عرض المقطع / عرض الفتحة / طول القاعدة
            public double Depth { get; set; }              // عمق الكمرة / ارتفاع الفتحة / عرض القاعدة / سمك القاعدة في Thickness
            public double Length { get; set; }             // طول الكمرة / طول الحائط
            public double Thickness { get; set; }          // سمك الحائط / سمك القاعدة
            public int Count { get; set; } = 1;
            public double RebarKgPerM3 { get; set; }       // 0 = استخدم الافتراضي
            public string RebarText { get; set; } = "";    // تسليح الجدول كما هو (4Ø16)
            public double RebarKgPerMeter { get; set; }    // Σ أسياخ×قطر²/162 من الجدول؛ 0 = لا يوجد
            public string Source { get; set; } = "";       // طبقة/بلوك/جدول/هندسة
            public int Confidence { get; set; }
            public string Notes { get; set; } = "";
            public string SizeText => Width > 0 && Depth > 0
                ? $"{Width * 100:F0}×{Depth * 100:F0} سم" : "";
        }

        public class WallGroup
        {
            public bool Include { get; set; } = true;
            public double ThicknessCm { get; set; }
            public string Classification { get; set; } = ""; // نص طوبة / طوبة / طوبة ونص / يدوي
            public int Wythes { get; set; } = 1;
            public double TotalLength { get; set; }
            public int Segments { get; set; }
            public string Source { get; set; } = "";
            public int Confidence { get; set; }
        }

        public class ScheduleTable
        {
            public string Title { get; set; } = "";
            public string Kind { get; set; } = ""; // كمرات/قواعد/فتحات/أعمدة/عام
            public List<string> Headers { get; set; } = new List<string>();
            public List<List<string>> Rows { get; set; } = new List<List<string>>();
            public int Confidence { get; set; }            // 0-100 من محلل الجداول
            public List<CadScheduleParser.CadScheduleRow> ParsedRows { get; set; }
                = new List<CadScheduleParser.CadScheduleRow>();
        }

        public class RecognitionResult
        {
            public string FileName { get; set; } = "";
            public string UnitsName { get; set; } = "";
            public double ScaleToMeters { get; set; } = 1.0;
            public bool ScaleGuessed { get; set; }
            public double BoundsWidthM { get; set; }
            public double BoundsHeightM { get; set; }
            public int TotalEntities { get; set; }
            public List<LayerInfo> Layers { get; set; } = new List<LayerInfo>();
            public List<DetectedElement> Columns { get; set; } = new List<DetectedElement>();
            public List<DetectedElement> Beams { get; set; } = new List<DetectedElement>();
            public List<DetectedElement> Footings { get; set; } = new List<DetectedElement>();
            public List<DetectedElement> Openings { get; set; } = new List<DetectedElement>();
            public List<WallGroup> Walls { get; set; } = new List<WallGroup>();
            public List<ScheduleTable> Schedules { get; set; } = new List<ScheduleTable>();
            public List<string> Warnings { get; set; } = new List<string>();
            public double SuggestedFloorHeight { get; set; } // من مناسيب النصوص، 0 = لا يوجد
            public double OpeningsArea => Openings.Where(o => o.Include)
                .Sum(o => o.Width * o.Depth * Math.Max(1, o.Count));
        }

        // ============================================================
        // تصنيف الطبقات بالكلمات المفتاحية (عربي + إنجليزي)
        // ============================================================
        // كلمات مدمجة من بحث اتفاقيات ليرز المكاتب المصرية
        // (QUANTITY-TAKEOFF-RESEARCH.md قسم 4) + ما كان موجوداً.
        // الترتيب مهم: السملات قبل الكمرات (GRADE BEAM)، والحدود قبل النصوص.
        private static readonly (CadCategory Cat, string[] Keys)[] LayerKeywords =
        {
            (CadCategory.TieBeam,   new[] { "سمل", "ميدات", "ميدة", "GRADE BEAM", "STRAP", "TIE BEAM", "TIE" }),
            (CadCategory.Column,    new[] { "عمود", "أعمدة", "اعمدة", "اعمده", "COLUMN", "COL", "PILLAR" }),
            (CadCategory.Beam,      new[] { "كمرة", "كمرات", "كمره", "كمر", "BEAM", "BM", "GIRDER" }),
            (CadCategory.Footing,   new[] { "قاعدة", "قواعد", "قاعده", "أساس", "اساس", "لبشة", "لبشه", "خوازيق", "FOOTING", "FOUNDATION", "FOOT", "FOUND", "RAFT", "PILE" }),
            (CadCategory.Wall,      new[] { "حائط", "حوائط", "مباني", "طوب", "قاطوع", "WALL", "BRICK", "BLOCK", "MASONRY", "PARTITION" }),
            (CadCategory.Door,      new[] { "باب", "أبواب", "ابواب", "DOOR" }),
            (CadCategory.Window,    new[] { "شباك", "شبابيك", "نافذة", "نوافذ", "نافذه", "WINDOW", "WIN" }),
            (CadCategory.Slab,      new[] { "بلاطة", "بلاطات", "بلاطه", "سقف", "اسقف", "SLAB", "CEILING", "ROOF" }),
            (CadCategory.Stair,     new[] { "سلم", "سلالم", "STAIR" }),
            (CadCategory.Grid,      new[] { "محور", "محاور", "سنتر", "GRID", "AXIS", "AXES", "CENTER" }),
            (CadCategory.Dimension, new[] { "أبعاد", "ابعاد", "بعد", "مقاس", "قياس", "DIMENSION", "DIM" }),
            (CadCategory.Rebar,     new[] { "تسليح", "حديد", "كانة", "كانه", "REBAR", "REINF", "STIRRUP", "STEEL" }),
            (CadCategory.Hatch,     new[] { "هاتش", "تظليل", "قطع", "HATCH", "SECTION" }),
            (CadCategory.Electrical,new[] { "كهرباء", "ELEC" }),
            (CadCategory.Plumbing,  new[] { "سباكة", "سباكه", "صحي", "PLUMB", "SANITARY" }),
            (CadCategory.Furniture, new[] { "فرش", "أثاث", "اثاث", "مطبخ", "FURN", "KITCHEN" }),
            (CadCategory.Border,    new[] { "إطار", "اطار", "حدود", "BORDER", "FRAME", "DEFPOINTS" }),
            (CadCategory.Text,      new[] { "نص", "كتابة", "جدول", "عنوان", "ملاحظات", "TEXT", "TXT", "SCHEDULE", "TITLE", "NOTES", "ANNOT", "LABEL", "TAG" }),
        };

        /// <summary>تطبيع عربي للمقارنة: إ/أ/آ→ا، ة→ه، ى→ي، وتكبير لاتيني (تنفيذ موحد؛ التشكيل لا يُحذف هنا تاريخيًا).</summary>
        private static string NormalizeAr(string s) =>
            ArabicTextNormalizer.Normalize(s,
                ArabicNormalizeOptions.HamzaAlef
                | ArabicNormalizeOptions.TehMarbouta
                | ArabicNormalizeOptions.AlefMaksura
                | ArabicNormalizeOptions.UpperInvariant);

        /// <summary>تطبيع اسم لير للمطابقة والدمج: حذف النقط/المسافات/الشرطات
        /// (R.Footing = R Footing = R_Footing) وتصغير الحروف.</summary>
        public static string NormalizeLayerName(string s) =>
            Regex.Replace(NormalizeAr(s), @"[\.\s_\-]+", "");

        public static (CadCategory Cat, int Confidence) ClassifyLayerName(string layerName)
        {
            string raw = (layerName ?? "").Trim();
            string n = NormalizeAr(raw);
            string compact = NormalizeLayerName(raw);
            if (n == "0" || n == "DEFPOINTS") return (CadCategory.Other, 50);
            // أسماء حقيقية من رسومات المكاتب (أخطاء إملائية واختصارات)
            if (compact.StartsWith("REINF")) return (CadCategory.Rebar, 85); // reinfrocment
            if (compact.Contains("FOOT")) return (CadCategory.Footing, 85);  // R.Footing/P.C footing
            if (compact == "COL" || compact.StartsWith("COL")) return (CadCategory.Column, 85);
            if (compact.Contains("GUIDELINE")) return (CadCategory.Grid, 70);
            if (compact.Contains("INTERIOR")) return (CadCategory.Other, 60);
            if (compact.Contains("DIM")) return (CadCategory.Dimension, 80); // dim out / m-dim-ext
            // بادئات أكواد شائعة: D- أبواب، W- شبابيك، E- كهرباء، P- صحي
            if (Regex.IsMatch(n, @"^D[-_]")) return (CadCategory.Door, 80);
            if (Regex.IsMatch(n, @"^W[-_]")) return (CadCategory.Window, 80);
            if (Regex.IsMatch(n, @"^E[-_]")) return (CadCategory.Electrical, 80);
            if (Regex.IsMatch(n, @"^P[-_]")) return (CadCategory.Plumbing, 80);
            foreach (var (cat, keys) in LayerKeywords)
                foreach (var k in keys)
                {
                    string nk = NormalizeAr(k);
                    // اختصارات لاتينية قصيرة (COL/BM/WIN/DIM/TIE): حدود كلمة حتى لا
                    // تلتقط COLOR أو TIMBER؛ باقي الكلمات بحث جزئي.
                    string ck = NormalizeLayerName(k);
                    bool hit = nk.Length <= 3 && nk.All(c => c < 128)
                        ? Regex.IsMatch(n, $@"(^|[-_ .]){Regex.Escape(nk)}($|[-_ .0-9])")
                        : n.Contains(nk) || (ck.Length >= 4 && compact.Contains(ck));
                    if (hit) return (cat, n == nk ? 95 : 85);
                }
            return (CadCategory.Unknown, 0);
        }

        private static CadCategory ClassifyBlockName(string blockName)
        {
            string n = (blockName ?? "").ToUpperInvariant();
            if (Regex.IsMatch(n, @"(^|[-_ ])(COL|COLUMN)")) return CadCategory.Column;
            if (Regex.IsMatch(n, @"(^|[-_ ])(DOOR|باب)")) return CadCategory.Door;
            if (Regex.IsMatch(n, @"(^|[-_ ])(WIN|WINDOW|شباك)")) return CadCategory.Window;
            if (n.Contains("BEAM") || n.Contains("كمرة")) return CadCategory.Beam;
            if (n.Contains("FOOT") || n.Contains("قاعدة")) return CadCategory.Footing;
            return CadCategory.Unknown;
        }

        // ============================================================
        // أدوات هندسية
        // ============================================================
        private struct Pt { public double X, Y; public Pt(double x, double y) { X = x; Y = y; } }

        private static double Dist(Pt a, Pt b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        private static double PolygonArea(List<Pt> pts)
        {
            double a = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                var p = pts[i]; var q = pts[(i + 1) % pts.Count];
                a += p.X * q.Y - q.X * p.Y;
            }
            return Math.Abs(a) / 2.0;
        }

        private static (double MinX, double MinY, double MaxX, double MaxY) BBox(IEnumerable<Pt> pts)
        {
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var p in pts)
            {
                minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
            }
            return (minX, minY, maxX, maxY);
        }

        /// <summary>أبعاد مستطيل من نقاطه: الضلع الأصغر والأكبر (يعمل مع الدوران).</summary>
        private static (double Small, double Large, bool IsRect) RectDims(List<Pt> pts)
        {
            var clean = new List<Pt>();
            foreach (var p in pts)
                if (clean.Count == 0 || Dist(clean[clean.Count - 1], p) > 1e-9) clean.Add(p);
            if (clean.Count > 1 && Dist(clean[0], clean[clean.Count - 1]) < 1e-9)
                clean.RemoveAt(clean.Count - 1);
            if (clean.Count < 3) return (0, 0, false);

            var (minX, minY, maxX, maxY) = BBox(clean);
            double bw = maxX - minX, bh = maxY - minY;
            double area = PolygonArea(clean);
            double fill = bw * bh > 0 ? area / (bw * bh) : 0;

            if (clean.Count == 4)
            {
                double s1 = Dist(clean[0], clean[1]), s2 = Dist(clean[1], clean[2]);
                // تحقق من التعامد تقريبياً
                double dot = (clean[1].X - clean[0].X) * (clean[2].X - clean[1].X)
                           + (clean[1].Y - clean[0].Y) * (clean[2].Y - clean[1].Y);
                bool right = s1 > 0 && s2 > 0 && Math.Abs(dot) / (s1 * s2) < 0.05;
                return (Math.Min(s1, s2), Math.Max(s1, s2), right);
            }
            return (Math.Min(bw, bh), Math.Max(bw, bh), fill > 0.92);
        }

        private static List<Pt> PolylinePoints(Polyline2D pl) =>
            pl.Vertexes.Select(v => new Pt(v.Position.X, v.Position.Y)).ToList();

        /// <summary>تحويل قيمة من جدول: لو أكبر من 10 فهي سم غالباً (25×60) فتُقسم على 100.</summary>
        private static double NormalizeDim(double v) => v > 10 ? v / 100.0 : v;

        public static bool TryParseNumber(string s, out double v)
        {
            v = 0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = new string(s.Trim().Select(c =>
                c >= '٠' && c <= '٩' ? (char)('0' + (c - '٠')) :
                c >= '۰' && c <= '۹' ? (char)('0' + (c - '۰')) : c).ToArray());
            s = s.Replace('٫', '.').Replace(',', '.');
            var m = Regex.Match(s, @"-?\d+(\.\d+)?");
            if (!m.Success) return false;
            return double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        // ============================================================
        // التحليل الرئيسي
        // ============================================================
        public class TextEnt { public string Value = ""; public double X, Y, H; public string Layer = ""; }
        private class SegEnt { public Pt A, B; public string Layer = ""; public CadCategory Cat; public bool Used; public double Length => Dist(A, B); }

        public static RecognitionResult Analyze(string dxfPath,
            Dictionary<string, CadCategory>? layerOverrides = null,
            double? scaleOverride = null)
        {
            var result = new RecognitionResult { FileName = Path.GetFileName(dxfPath) };
            var version = DxfDocument.CheckDxfFileVersion(dxfPath);
            if (version < DxfVersion.AutoCad2000)
                throw new Exception("إصدار DXF قبل AutoCAD 2000 غير مدعوم — احفظ الملف بصيغة DXF أحدث من AutoCAD.");
            var doc = DxfDocument.Load(dxfPath);

            var model = doc.Blocks[Block.DefaultModelSpaceName].Entities.ToList();
            var paperTexts = new List<EntityObject>();
            try
            {
                foreach (var blk in doc.Blocks)
                    if (blk.Name != null && blk.Name.StartsWith("*Paper", StringComparison.OrdinalIgnoreCase))
                        paperTexts.AddRange(blk.Entities);
            }
            catch { /* لا توجد مساحة ورق */ }
            result.TotalEntities = model.Count;

            // ---- الوحدات والمقياس ----
            var insUnits = doc.DrawingVariables.InsUnits;
            result.UnitsName = insUnits.ToString();
            double scale = insUnits switch
            {
                DrawingUnits.Millimeters => 0.001,
                DrawingUnits.Centimeters => 0.01,
                DrawingUnits.Meters => 1.0,
                DrawingUnits.Inches => 0.0254,
                DrawingUnits.Feet => 0.3048,
                DrawingUnits.Decimeters => 0.1,
                _ => 0
            };
            // حدود الرسم بوحدات الرسم
            var allPts = new List<Pt>();
            foreach (var e in model) CollectPoints(e, allPts);
            // حدود متينة ضد كيانات شاذة بعيدة (نسب مئوية 0.5–99.5)
            double Pct(List<double> v, double q) => v.Count == 0 ? 0
                : v[Math.Min(v.Count - 1, Math.Max(0, (int)(q * v.Count)))];
            var xs = allPts.Select(p => p.X).OrderBy(v => v).ToList();
            var ys = allPts.Select(p => p.Y).OrderBy(v => v).ToList();
            double rawW = Pct(xs, 0.995) - Pct(xs, 0.005);
            double rawH = Pct(ys, 0.995) - Pct(ys, 0.005);
            if (scaleOverride.HasValue && scaleOverride.Value > 0)
            {
                scale = scaleOverride.Value;
            }
            else if (scale != 0)
            {
                // لا تثق في INSUNITS وحده: رسمة حقيقية INSUNITS=مم وهي بالمتر فعلياً،
                // وامتدادها فيه كيانات شاذة. الحكم من مقاسات العناصر النموذجية:
                // أضلاع المستطيلات المغلقة الصغيرة (أعمدة/سماكات) يجب أن تقع 0.08–1.5م.
                var smallSides = new List<double>();
                foreach (var e in model.OfType<Polyline2D>())
                {
                    if (!e.IsClosed) continue;
                    var (small, large, isRect) = RectDims(PolylinePoints(e));
                    if (isRect && small > 0 && large / small < 8) smallSides.Add(small);
                }
                if (smallSides.Count >= 5)
                {
                    double Score(double c) => smallSides.Count(v => v * c >= 0.08 && v * c <= 1.5)
                                              / (double)smallSides.Count;
                    double declaredScore = Score(scale);
                    var best = new[] { 1.0, 0.01, 0.001 }
                        .OrderByDescending(Score).First();
                    if (Math.Abs(best - scale) > 1e-12 && Score(best) > declaredScore + 0.25)
                    {
                        result.Warnings.Add(
                            $"تعارض مقياس: INSUNITS={insUnits} لكن مقاسات العناصر " +
                            $"({smallSides.Count} مستطيل مغلق) تبدو " +
                            $"{(best == 1 ? "بالمتر" : best == 0.01 ? "بالسم" : "بالمم")} " +
                            $"— استُخدم المقياس المكتشف ×{best}، أكّده قبل الحساب.");
                        scale = best;
                        result.ScaleGuessed = true;
                    }
                }
            }
            else if (scale == 0)
            {
                double m = Math.Max(rawW, rawH);
                scale = m > 2000 ? 0.001 : m > 200 ? 0.01 : 1.0;
                result.ScaleGuessed = true;
                result.Warnings.Add($"وحدات الرسم غير محددة (INSUNITS={insUnits}) — خُمّن المقياس ×{scale} من أبعاد اللوحة ({rawW:F0}×{rawH:F0}). أكّد المقياس قبل الحساب.");
            }
            result.ScaleToMeters = scale;
            result.BoundsWidthM = rawW * scale;
            result.BoundsHeightM = rawH * scale;
            if (result.BoundsWidthM > 500 || (result.BoundsWidthM > 0 && result.BoundsWidthM < 1))
                result.Warnings.Add($"أبعاد اللوحة بعد التحويل {result.BoundsWidthM:F1}×{result.BoundsHeightM:F1} م — تبدو غير معتادة، راجع المقياس.");

            double S(double v) => v * scale; // تحويل طول للمتر

            // ---- الطبقات ----
            var layerMap = new Dictionary<string, CadCategory>();
            foreach (var g in model.GroupBy(e => e.Layer?.Name ?? "0").OrderByDescending(g => g.Count()))
            {
                var (cat, conf) = ClassifyLayerName(g.Key);
                if (layerOverrides != null && layerOverrides.TryGetValue(g.Key, out var ov))
                { cat = ov; conf = 100; }
                layerMap[g.Key] = cat;
                result.Layers.Add(new LayerInfo
                {
                    Name = g.Key,
                    EntityCount = g.Count(),
                    EntityTypes = string.Join("، ", g.GroupBy(e => e.Type.ToString())
                        .OrderByDescending(t => t.Count()).Take(4).Select(t => $"{t.Key}×{t.Count()}")),
                    Category = cat,
                    Confidence = conf
                });
            }
            // دمج الليرز المتكافئة بعد التطبيع في العرض (R.Footing + R Footing)
            result.Layers = result.Layers
                .GroupBy(l => NormalizeLayerName(l.Name))
                .Select(g => g.Count() == 1 ? g.First() : new LayerInfo
                {
                    Name = string.Join(" + ", g.Select(l => l.Name)),
                    EntityCount = g.Sum(l => l.EntityCount),
                    EntityTypes = string.Join("، ", g.Select(l => l.EntityTypes).Distinct()),
                    Category = g.First().Category,
                    Confidence = g.Max(l => l.Confidence)
                })
                .OrderByDescending(l => l.EntityCount).ToList();
            CadCategory CatOf(EntityObject e) =>
                layerMap.TryGetValue(e.Layer?.Name ?? "0", out var c) ? c : CadCategory.Unknown;

            // ---- جمع النصوص (نموذج + ورق) للجداول والتاجات ----
            var texts = new List<TextEnt>();
            foreach (var e in model.Concat(paperTexts))
            {
                if (e is Text t && !string.IsNullOrWhiteSpace(t.Value))
                    texts.Add(new TextEnt { Value = CleanText(t.Value), X = t.Position.X, Y = t.Position.Y, H = Math.Abs(t.Height), Layer = t.Layer?.Name ?? "" });
                else if (e is MText mt && !string.IsNullOrWhiteSpace(mt.Value))
                    texts.Add(new TextEnt { Value = CleanText(mt.PlainText()), X = mt.Position.X, Y = mt.Position.Y, H = Math.Abs(mt.Height), Layer = mt.Layer?.Name ?? "" });
            }

            result.SuggestedFloorHeight = DetectFloorHeight(texts.Select(t => t.Value));
            if (result.SuggestedFloorHeight > 0)
                result.Warnings.Add($"ارتفاع دور مقترح من المناسيب: {result.SuggestedFloorHeight:F2} م — راجعه في خانات الارتفاع.");

            // ---- الجداول أولاً (أعلى ثقة): محلل الجداول المتخصص، والقديم احتياطي ----
            result.Schedules = SchedulesViaParser(texts);
            if (result.Schedules.Count == 0)
                result.Schedules = ParseScheduleTables(texts, scale);
            var scheduleElements = ElementsFromSchedules(result.Schedules);
            result.Columns.AddRange(scheduleElements.Where(e => e.Source.StartsWith("جدول أعمدة")));
            result.Beams.AddRange(scheduleElements.Where(e => e.Source.StartsWith("جدول كمرات")));
            result.Footings.AddRange(scheduleElements.Where(e => e.Source.StartsWith("جدول قواعد")));
            var scheduleOpenings = scheduleElements.Where(e => e.Source.StartsWith("جدول فتحات")).ToList();

            // ---- هندسة: بوليلاين مغلقة و Solids ----
            var columnRects = new List<(double W, double D, Pt Center, string Layer)>();
            var footingRects = new List<(double W, double D, Pt Center, string Layer)>();
            var beamRects = new List<(double W, double L, string Layer)>();
            var wallSegments = new List<(double Length, double Thickness, string Source, int Conf)>();
            var segments = new List<SegEnt>();
            var arcs = new List<(Pt Center, double Radius, string Layer, CadCategory Cat)>();
            var inserts = new List<Insert>();

            foreach (var e in model)
            {
                var cat = CatOf(e);
                switch (e)
                {
                    case Polyline2D pl:
                    {
                        var pts = PolylinePoints(pl);
                        if (pl.IsClosed && pts.Count >= 3)
                        {
                            var (small, large, isRect) = RectDims(pts);
                            var bb = BBox(pts);
                            var center = new Pt((bb.MinX + bb.MaxX) / 2, (bb.MinY + bb.MaxY) / 2);
                            double wM = S(small), lM = S(large);
                            if (cat == CadCategory.Column && isRect && wM >= 0.1 && lM <= 3)
                                columnRects.Add((wM, lM, center, e.Layer.Name));
                            else if (cat == CadCategory.Footing && isRect && wM >= 0.4)
                                footingRects.Add((lM, wM, center, e.Layer.Name));
                            else if (cat == CadCategory.Beam && isRect && wM >= 0.1 && wM <= 0.8 && lM >= 0.8)
                                beamRects.Add((wM, lM, e.Layer.Name));
                            else if (cat == CadCategory.Wall && isRect && wM >= 0.06 && wM <= 0.40 && lM >= 1.0)
                                wallSegments.Add((lM, wM, $"بوليلاين مغلقة ({e.Layer.Name})", 85));
                            else if (cat == CadCategory.Unknown && isRect && wM >= 0.15 && wM <= 1.2 && lM >= 0.15 && lM <= 1.2)
                                columnRects.Add((wM, lM, center, e.Layer.Name + "؟"));
                            else if (cat == CadCategory.Unknown && isRect && wM >= 1.0 && lM <= 4.5)
                                footingRects.Add((lM, wM, center, e.Layer.Name + "؟"));
                            else if (cat == CadCategory.Unknown && isRect && wM >= 0.12 && wM <= 0.6 && lM >= 1.5)
                                beamRects.Add((wM, lM, e.Layer.Name + "؟"));
                        }
                        else
                        {
                            for (int i = 0; i + 1 < pts.Count; i++)
                                segments.Add(new SegEnt { A = pts[i], B = pts[i + 1], Layer = e.Layer.Name, Cat = cat });
                            if (pl.IsClosed && pts.Count > 2)
                                segments.Add(new SegEnt { A = pts[pts.Count - 1], B = pts[0], Layer = e.Layer.Name, Cat = cat });
                        }
                        break;
                    }
                    case Line ln:
                        segments.Add(new SegEnt
                        {
                            A = new Pt(ln.StartPoint.X, ln.StartPoint.Y),
                            B = new Pt(ln.EndPoint.X, ln.EndPoint.Y),
                            Layer = e.Layer.Name, Cat = cat
                        });
                        break;
                    case Solid so:
                    {
                        var pts = new List<Pt> {
                            new Pt(so.FirstVertex.X, so.FirstVertex.Y), new Pt(so.SecondVertex.X, so.SecondVertex.Y),
                            new Pt(so.FourthVertex.X, so.FourthVertex.Y), new Pt(so.ThirdVertex.X, so.ThirdVertex.Y) };
                        var (small, large, isRect) = RectDims(pts);
                        var bb = BBox(pts);
                        var center = new Pt((bb.MinX + bb.MaxX) / 2, (bb.MinY + bb.MaxY) / 2);
                        if (cat == CadCategory.Column && isRect)
                            columnRects.Add((S(small), S(large), center, e.Layer.Name));
                        else if (cat == CadCategory.Footing && isRect)
                            footingRects.Add((S(large), S(small), center, e.Layer.Name));
                        break;
                    }
                    case Circle cir:
                    {
                        double dM = S(cir.Radius) * 2;
                        if (cat == CadCategory.Column && dM >= 0.15 && dM <= 1.5)
                            columnRects.Add((dM, dM, new Pt(cir.Center.X, cir.Center.Y), e.Layer.Name + " (دائري)"));
                        break;
                    }
                    case Arc arc:
                        arcs.Add((new Pt(arc.Center.X, arc.Center.Y), S(arc.Radius), e.Layer.Name, cat));
                        break;
                    case Insert ins:
                        inserts.Add(ins);
                        break;
                    case MLine ml:
                    {
                        double len = 0;
                        for (int i = 0; i + 1 < ml.Vertexes.Count; i++)
                            len += Dist(new Pt(ml.Vertexes[i].Position.X, ml.Vertexes[i].Position.Y),
                                        new Pt(ml.Vertexes[i + 1].Position.X, ml.Vertexes[i + 1].Position.Y));
                        if (cat == CadCategory.Wall || cat == CadCategory.Unknown)
                            wallSegments.Add((S(len), S(Math.Abs(ml.Scale)), $"MLine ({e.Layer.Name})", 80));
                        break;
                    }
                }
            }

            // أعمدة من الهاتش (مقطع عمود مظلل) إن لم توجد بوليلاين
            if (columnRects.Count == 0)
            {
                foreach (var e in model.OfType<Hatch>())
                {
                    if (CatOf(e) != CadCategory.Column && CatOf(e) != CadCategory.Hatch) continue;
                    foreach (var path in e.BoundaryPaths)
                    {
                        var pts = new List<Pt>();
                        foreach (var edge in path.Edges)
                        {
                            if (edge is HatchBoundaryPath.Line hl) { pts.Add(new Pt(hl.Start.X, hl.Start.Y)); pts.Add(new Pt(hl.End.X, hl.End.Y)); }
                            else if (edge is HatchBoundaryPath.Polyline hp)
                                pts.AddRange(hp.Vertexes.Select(v => new Pt(v.X, v.Y)));
                        }
                        if (pts.Count < 3) continue;
                        var (small, large, isRect) = RectDims(pts);
                        if (isRect && S(small) >= 0.15 && S(large) <= 1.5)
                        {
                            var bb = BBox(pts);
                            columnRects.Add((S(small), S(large),
                                new Pt((bb.MinX + bb.MaxX) / 2, (bb.MinY + bb.MaxY) / 2), e.Layer.Name + " (هاتش)"));
                        }
                    }
                }
            }

            // تجميع الأعمدة/القواعد حسب المقاس + تحذير التكرار
            GroupRects(columnRects, result.Columns, "C", scale, result.Warnings, "عمود");
            GroupRects(footingRects, result.Footings, "F", scale, result.Warnings, "قاعدة");

            // كمرات من مستطيلات + أزواج خطوط متوازية على طبقة الكمرات
            foreach (var g in beamRects.GroupBy(b => $"{Math.Round(b.W * 100)}"))
                result.Beams.Add(new DetectedElement
                {
                    Name = $"B{result.Beams.Count + 1}", Width = g.Average(b => b.W),
                    Depth = 0, Length = g.Sum(b => b.L), Count = g.Count(),
                    Source = $"هندسة ({g.First().Layer})", Confidence = 80,
                    Notes = "العمق غير معروف من المسقط — أدخله قبل الحساب"
                });
            var beamSegs = segments.Where(s => s.Cat == CadCategory.Beam).ToList();
            var beamPairs = PairParallelLines(beamSegs, scale, 0.12, 0.8);
            foreach (var g in beamPairs.GroupBy(p => $"{Math.Round(p.Thickness * 100)}"))
                result.Beams.Add(new DetectedElement
                {
                    Name = $"B{result.Beams.Count + 1}", Width = g.Average(p => p.Thickness),
                    Depth = 0, Length = g.Sum(p => p.Length), Count = g.Count(),
                    Source = "زوج خطوط متوازية (طبقة كمرات)", Confidence = 75,
                    Notes = "العمق غير معروف من المسقط — أدخله قبل الحساب"
                });

            // ---- الحوائط: أزواج خطوط متوازية على طبقة الحوائط ----
            var wallSegs = segments.Where(s => s.Cat == CadCategory.Wall).ToList();
            var wallPairs = PairParallelLines(wallSegs, scale, 0.06, 0.55);
            foreach (var p in wallPairs)
                wallSegments.Add((p.Length, p.Thickness, "زوج خطوط متوازية (طبقة حوائط)", 85));
            // حوائط هندسية من لير 0/غير مصنفة: أزواج متوازية بسمك حائط وتداخل طويل
            var unknownSegs = segments.Where(sg => sg.Cat == CadCategory.Unknown || sg.Cat == CadCategory.Other).ToList();
            if (unknownSegs.Count > 0 && unknownSegs.Count < 6000)
                foreach (var pr in PairParallelLines(unknownSegs, scale, 0.08, 0.42)
                             .Where(pr => pr.Length >= 1.0))
                    wallSegments.Add((pr.Length, pr.Thickness, "هندسة (لير غير مصنف)", 45));
            double unpairedWallLen = wallSegs.Where(s => !s.Used).Sum(s => S(s.Length));
            if (unpairedWallLen > 0.5)
                wallSegments.Add((unpairedWallLen, 0, "خطوط مفردة (طبقة حوائط)", 40));

            result.Walls = GroupWalls(wallSegments);
            if (result.Walls.Any(w => w.ThicknessCm == 0))
                result.Warnings.Add("توجد خطوط حوائط مفردة بلا سمك مقاس — حدّد سمكها/تصنيفها يدوياً في جدول الحوائط.");

            // ---- البلوكات: أعمدة/أبواب/شبابيك ----
            var openingInserts = new List<DetectedElement>();
            foreach (var ins in inserts)
            {
                var blockCat = ClassifyBlockName(ins.Block.Name);
                var layerCat = CatOf(ins);
                var cat = blockCat != CadCategory.Unknown ? blockCat : layerCat;
                var (bw, bh) = BlockSize(ins, scale);
                var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (ins.Attributes != null)
                    foreach (var a in ins.Attributes)
                        if (!string.IsNullOrEmpty(a.Tag)) attrs[a.Tag] = a.Value ?? "";

                if (cat == CadCategory.Column && bw > 0)
                {
                    double w = AttrDim(attrs, "WIDTH", "W", "العرض", "B") ?? Math.Min(bw, bh);
                    double d = AttrDim(attrs, "DEPTH", "D", "العمق", "H") ?? Math.Max(bw, bh);
                    AddOrMerge(result.Columns, new DetectedElement
                    {
                        Name = AttrText(attrs, "NAME", "TAG", "الاسم") ?? "",
                        Width = w, Depth = d, Count = 1,
                        Source = $"بلوك {ins.Block.Name}", Confidence = 80
                    });
                }
                else if (cat == CadCategory.Wall && (bw >= 0.4 || ins.Block.Name.StartsWith("A$C")))
                {
                    // بلوك مجهول A$C... على لير الحوائط: فتحة محتملة بالحجم والتكرار
                    // (حجم البلوك قد يكون شاذاً لإحداثيات مطلقة — يُحصر في مدى فتحة معقول)
                    openingInserts.Add(new DetectedElement
                    {
                        Name = "", Width = bw >= 0.4 && bw <= 2.5 ? bw : 1.2, Depth = 1.5, Count = 1,
                        Include = false,
                        Source = $"بلوك على لير حوائط ({ins.Block.Name})", Confidence = 45,
                        Notes = "فتحة محتملة — راجع وفعّل"
                    });
                }
                else if (cat == CadCategory.Door || cat == CadCategory.Window)
                {
                    bool door = cat == CadCategory.Door;
                    double w = AttrDim(attrs, "WIDTH", "W", "العرض")
                               ?? (bw >= 0.4 && bw <= 2.5 ? bw : door ? 0.9 : 1.2);
                    double h = AttrDim(attrs, "HEIGHT", "H", "الارتفاع") ?? (door ? 2.1 : 1.5);
                    string tag = AttrText(attrs, "TAG", "NAME", "CODE", "الرمز", "النوع")
                                 ?? NearestTag(texts, ins.Position.X, ins.Position.Y, 2.0 / Math.Max(scale, 1e-9) * scale)
                                 ?? "";
                    openingInserts.Add(new DetectedElement
                    {
                        Name = tag, Width = w, Depth = h, Count = 1,
                        Source = $"بلوك {ins.Block.Name}", Confidence = 80,
                        Notes = door ? "باب" : "شباك"
                    });
                }
            }

            // أقواس فتح الباب (swing) كدليل إضافي إن لم توجد بلوكات أبواب
            if (!openingInserts.Any(o => o.Notes == "باب"))
            {
                var doorArcs = arcs.Where(a => a.Radius >= 0.6 && a.Radius <= 1.4 &&
                    (a.Cat == CadCategory.Door || a.Cat == CadCategory.Unknown)).ToList();
                foreach (var g in doorArcs.GroupBy(a => Math.Round(a.Radius * 20) / 20.0))
                    openingInserts.Add(new DetectedElement
                    {
                        Name = "", Width = g.Key, Depth = 2.1, Count = g.Count(),
                        Source = "قوس فتح باب (هندسة)", Confidence = 60, Notes = "باب"
                    });
                if (doorArcs.Count > 0)
                    result.Warnings.Add("الأبواب استُنتجت من أقواس الفتح فقط — راجع العدد والعرض.");
            }

            result.Openings = MergeOpenings(scheduleOpenings, openingInserts);

            // قواعد من التسمية + أبعاد مجاورة (بوليلاين مفتوحة في الرسومات الحقيقية)
            if (result.Footings.Count == 0)
            {
                var labels = texts.Where(t => Regex.IsMatch(t.Value.Trim(), @"^[Rr]\s*\d{1,2}$")).ToList();
                foreach (var g in labels.GroupBy(t => Regex.Replace(t.Value.Trim().ToUpperInvariant(), @"\s+", "")))
                {
                    var dims = new List<double>();
                    foreach (var lab in g)
                        foreach (var t in texts)
                        {
                            double distM = Math.Sqrt(Math.Pow(t.X - lab.X, 2) + Math.Pow(t.Y - lab.Y, 2)) * scale;
                            if (distM > 3.5) continue;
                            if (TryParseNumber(t.Value, out double v))
                            {
                                double vm = v > 10 ? v / 100.0 : v;
                                if (vm >= 1.0 && vm <= 4.5) dims.Add(Math.Round(vm, 2));
                            }
                        }
                    var top = dims.GroupBy(d => d).OrderByDescending(x => x.Count())
                                  .Select(x => x.Key).Take(2).OrderByDescending(x => x).ToList();
                    result.Footings.Add(new DetectedElement
                    {
                        Name = g.Key, Count = g.Count(), Include = false,
                        Width = top.Count > 0 ? top[0] : 0,
                        Depth = top.Count > 1 ? top[1] : (top.Count > 0 ? top[0] : 0),
                        Source = "تسمية + أبعاد مجاورة", Confidence = 40,
                        Notes = "قاعدة محتملة — راجع المقاس والعدد وفعّل"
                    });
                }
                if (labels.Count > 0)
                    result.Warnings.Add("القواعد استُنتجت من التسميات (R1..) والأبعاد المجاورة بثقة منخفضة — راجعها وفعّل الصحيح منها.");
            }

            if (result.Columns.Count == 0 && result.Beams.Count == 0 && result.Footings.Count == 0
                && result.Openings.Count == 0 && result.Walls.Count == 0)
                result.Warnings.Add("لم يُتعرف على عناصر — راجع تصنيف الطبقات في الجدول الأول ثم أعد التحليل، أو تأكد أن الرسم مسقط أفقي بطبقات مسماة.");

            return result;
        }

        private static string CleanText(string s)
        {
            s = Regex.Replace(s ?? "", @"\\[A-Za-z][^;]*;", ""); // أكواد تنسيق MTEXT
            s = s.Replace("{", "").Replace("}", "").Replace("\\P", " ");
            return s.Trim();
        }

        private static void CollectPoints(EntityObject e, List<Pt> pts)
        {
            switch (e)
            {
                case Line ln: pts.Add(new Pt(ln.StartPoint.X, ln.StartPoint.Y)); pts.Add(new Pt(ln.EndPoint.X, ln.EndPoint.Y)); break;
                case Polyline2D pl: pts.AddRange(PolylinePoints(pl)); break;
                case Circle c: pts.Add(new Pt(c.Center.X - c.Radius, c.Center.Y - c.Radius)); pts.Add(new Pt(c.Center.X + c.Radius, c.Center.Y + c.Radius)); break;
                case Arc a: pts.Add(new Pt(a.Center.X - a.Radius, a.Center.Y - a.Radius)); pts.Add(new Pt(a.Center.X + a.Radius, a.Center.Y + a.Radius)); break;
                case Insert ins: pts.Add(new Pt(ins.Position.X, ins.Position.Y)); break;
                case Text t: pts.Add(new Pt(t.Position.X, t.Position.Y)); break;
                case MText mt: pts.Add(new Pt(mt.Position.X, mt.Position.Y)); break;
            }
        }

        private static void GroupRects(List<(double W, double D, Pt Center, string Layer)> rects,
            List<DetectedElement> target, string prefix, double scale,
            List<string> warnings, string label)
        {
            // تحذير تكرار: نفس المركز تقريباً
            int dups = 0;
            var seen = new List<Pt>();
            foreach (var r in rects)
            {
                if (seen.Any(p => Dist(p, r.Center) * scale < 0.02)) dups++;
                else seen.Add(r.Center);
            }
            if (dups > 0)
                warnings.Add($"يوجد {dups} {label} مكرر في نفس المكان تقريباً — راجع العدد قبل الحساب.");

            foreach (var g in rects.GroupBy(r => $"{Math.Round(r.W * 100)}x{Math.Round(r.D * 100)}"))
            {
                bool guessedLayer = g.First().Layer.EndsWith("؟");
                AddOrMerge(target, new DetectedElement
                {
                    Name = $"{prefix}{target.Count + 1}",
                    Width = g.Average(r => r.W), Depth = g.Average(r => r.D),
                    Count = g.Count(),
                    Source = $"هندسة ({g.First().Layer.TrimEnd('؟')})",
                    Confidence = guessedLayer ? 55 : 85,
                    Notes = guessedLayer ? "طبقة غير مصنفة — تأكد أنه عنصر إنشائي" : ""
                });
            }
        }

        private static void AddOrMerge(List<DetectedElement> list, DetectedElement el)
        {
            var existing = list.FirstOrDefault(x =>
                Math.Abs(x.Width - el.Width) < 0.015 && Math.Abs(x.Depth - el.Depth) < 0.015
                && (string.IsNullOrEmpty(el.Name) || x.Name == el.Name)
                && x.Source == el.Source);
            if (existing != null) existing.Count += el.Count;
            else
            {
                if (string.IsNullOrEmpty(el.Name))
                    el.Name = $"E{list.Count + 1}";
                list.Add(el);
            }
        }

        /// <summary>
        /// إقران الخطوط المتوازية المتقابلة: خطان متوازيان بمسافة ضمن النطاق
        /// وتداخل طولي كافٍ = حائط/كمرة بطول التداخل وسمك = المسافة.
        /// </summary>
        private static List<(double Length, double Thickness)> PairParallelLines(
            List<SegEnt> segs, double scale, double minThickM, double maxThickM)
        {
            var pairs = new List<(double, double)>();
            var usable = segs.Where(s => s.Length * scale >= 0.4).OrderByDescending(s => s.Length).ToList();
            foreach (var a in usable)
            {
                if (a.Used) continue;
                double angA = Math.Atan2(a.B.Y - a.A.Y, a.B.X - a.A.X);
                SegEnt? best = null; double bestOverlap = 0, bestDist = 0;
                foreach (var b in usable)
                {
                    if (b == a || b.Used) continue;
                    double angB = Math.Atan2(b.B.Y - b.A.Y, b.B.X - b.A.X);
                    double dAng = Math.Abs(Math.Sin(angA - angB));
                    if (dAng > 0.035) continue; // ~2 درجة
                    // المسافة العمودية من B.A إلى خط A
                    double dist = Math.Abs((b.A.X - a.A.X) * Math.Sin(angA) - (b.A.Y - a.A.Y) * Math.Cos(angA)) * scale;
                    if (dist < minThickM || dist > maxThickM) continue;
                    // التداخل على محور A
                    double ux = Math.Cos(angA), uy = Math.Sin(angA);
                    double Proj(Pt p) => (p.X - a.A.X) * ux + (p.Y - a.A.Y) * uy;
                    double a0 = 0, a1 = a.Length;
                    double b0 = Proj(b.A), b1 = Proj(b.B);
                    if (b0 > b1) (b0, b1) = (b1, b0);
                    double overlap = Math.Min(a1, b1) - Math.Max(a0, b0);
                    if (overlap * scale < 0.4) continue;
                    if (overlap > bestOverlap) { bestOverlap = overlap; best = b; bestDist = dist; }
                }
                if (best != null)
                {
                    a.Used = true; best.Used = true;
                    pairs.Add((bestOverlap * scale, bestDist));
                }
            }
            return pairs;
        }

        private static List<WallGroup> GroupWalls(List<(double Length, double Thickness, string Source, int Conf)> segs)
        {
            var groups = new List<WallGroup>();
            foreach (var g in segs.GroupBy(s => Math.Round(s.Thickness * 100)))
            {
                double thickCm = g.Key;
                var (cls, wythes) = ClassifyWallThickness(thickCm / 100.0);
                groups.Add(new WallGroup
                {
                    ThicknessCm = thickCm,
                    Classification = cls,
                    Wythes = wythes,
                    TotalLength = Math.Round(g.Sum(s => s.Length), 2),
                    Segments = g.Count(),
                    Source = string.Join(" + ", g.Select(s => s.Source).Distinct()),
                    Confidence = (int)g.Average(s => s.Conf)
                });
            }
            return groups.OrderByDescending(g => g.TotalLength).ToList();
        }

        public static (string Classification, int Wythes) ClassifyWallThickness(double thicknessM)
        {
            if (thicknessM <= 0) return ("غير معروف — حدّده يدوياً", 1);
            if (thicknessM <= 0.17) return ("نص طوبة", 1);
            if (thicknessM <= 0.33) return ("طوبة", 2);
            return ("طوبة ونص", 3);
        }

        private static (double W, double H) BlockSize(Insert ins, double scale)
        {
            try
            {
                var pts = new List<Pt>();
                // استبعد الأقواس والدوائر: قوس فتح الباب يضاعف العرض الظاهري
                foreach (var e in ins.Block.Entities)
                    if (!(e is Arc) && !(e is Circle)) CollectPoints(e, pts);
                if (pts.Count == 0)
                    foreach (var e in ins.Block.Entities) CollectPoints(e, pts);
                if (pts.Count == 0) return (0, 0);
                var (minX, minY, maxX, maxY) = BBox(pts);
                double w = (maxX - minX) * Math.Abs(ins.Scale.X) * scale;
                double h = (maxY - minY) * Math.Abs(ins.Scale.Y) * scale;
                // تجاهل أقواس الفتح الضخمة في مقاس الباب: العرض الأصغر غالباً هو عرض الضلفة
                return (w, h);
            }
            catch { return (0, 0); }
        }

        private static double? AttrDim(Dictionary<string, string> attrs, params string[] keys)
        {
            foreach (var k in keys)
                if (attrs.TryGetValue(k, out var v) && TryParseNumber(v, out double d) && d > 0)
                    return NormalizeDim(d);
            return null;
        }

        private static string? AttrText(Dictionary<string, string> attrs, params string[] keys)
        {
            foreach (var k in keys)
                if (attrs.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v))
                    return v.Trim();
            return null;
        }

        private static string? NearestTag(List<TextEnt> texts, double x, double y, double maxDistRaw)
        {
            // maxDistRaw بوحدات الرسم تقريباً (متران)
            return texts
                .Where(t => Regex.IsMatch(t.Value.Trim(), @"^[A-Za-z]{1,2}\d{1,2}$"))
                .Select(t => (t, d: Math.Sqrt((t.X - x) * (t.X - x) + (t.Y - y) * (t.Y - y))))
                .Where(z => z.d <= Math.Max(maxDistRaw, 2))
                .OrderBy(z => z.d)
                .Select(z => z.t.Value.Trim())
                .FirstOrDefault();
        }

        private static List<DetectedElement> MergeOpenings(
            List<DetectedElement> schedule, List<DetectedElement> inserts)
        {
            var result = new List<DetectedElement>();
            // تجميع البلوكات حسب التاج/المقاس/النوع
            var grouped = new List<DetectedElement>();
            foreach (var o in inserts)
            {
                var ex = grouped.FirstOrDefault(g => g.Notes == o.Notes
                    && g.Name == o.Name
                    && Math.Abs(g.Width - o.Width) < 0.03);
                if (ex != null) ex.Count += o.Count;
                else grouped.Add(o);
            }
            foreach (var s in schedule)
            {
                var match = grouped.FirstOrDefault(g => g.Name.Length > 0
                    && string.Equals(g.Name, s.Name, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    // الجدول يعطي المقاس، والبلوكات تعطي العدد الفعلي
                    s.Count = match.Count;
                    s.Source += " + عدّ البلوكات";
                    s.Confidence = 92;
                    grouped.Remove(match);
                }
                result.Add(s);
            }
            result.AddRange(grouped);
            int di = 1, wi = 1;
            foreach (var o in result)
                if (string.IsNullOrEmpty(o.Name))
                    o.Name = o.Notes == "باب" ? $"D{di++}" : $"W{wi++}";
            return result;
        }

        // ============================================================
        // جداول الجدولة من شبكات النصوص
        // ============================================================
        private static readonly string[] HeaderKeywords =
        {
            "العدد", "الكمية", "العرض", "الطول", "الارتفاع", "العمق", "السمك", "النوع",
            "الرمز", "الموديل", "الكود", "الاسم", "التسليح", "الحديد", "الجلسة", "المقاس",
            "COUNT", "QTY", "WIDTH", "LENGTH", "HEIGHT", "DEPTH", "THICK", "TYPE",
            "MARK", "CODE", "MODEL", "REBAR", "SIZE", "SILL"
        };

        private static bool IsHeaderText(string s)
        {
            string u = (s ?? "").ToUpperInvariant();
            return HeaderKeywords.Any(k => u.Contains(k.ToUpperInvariant()));
        }

        /// <summary>
        /// تجميع النصوص في صفوف (حسب Y) ثم جداول: صف عناوين فيه كلمتان مفتاحيتان
        /// على الأقل، وصفوف بيانات أسفله متقاربة. الأعمدة من مراكز X للعناوين.
        /// </summary>
        /// <summary>جداول عبر CadScheduleParser (تجميع نصوص + تسليح Ø/%%c/è + أرقام عربية).</summary>
        public static List<ScheduleTable> SchedulesViaParser(List<TextEnt> texts)
        {
            var items = texts.Select(t => new CadScheduleParser.CadTextItem
            {
                Text = t.Value, X = t.X, Y = t.Y, Height = t.H, Layer = t.Layer
            }).ToList();
            return CadScheduleParser.Parse(items).Select(cs => new ScheduleTable
            {
                Title = string.IsNullOrWhiteSpace(cs.Title) ? "جدول" : cs.Title,
                Kind = cs.Type switch
                {
                    CadScheduleParser.CadScheduleType.Beams => "كمرات",
                    CadScheduleParser.CadScheduleType.Columns => "أعمدة",
                    CadScheduleParser.CadScheduleType.Footings => "قواعد",
                    CadScheduleParser.CadScheduleType.Openings => "فتحات",
                    _ => "عام"
                },
                Headers = cs.Headers.ToList(),
                Rows = cs.Rows.Select(r => r.ToList()).ToList(),
                Confidence = (int)Math.Round(cs.Confidence * 100),
                ParsedRows = cs.ParsedRows
            }).ToList();
        }

        /// <summary>ارتفاع دور مقترح من نصوص المناسيب (1.00+ / 4.20+ / 7.40+ ← 3.20م).</summary>
        public static double DetectFloorHeight(IEnumerable<string> texts)
        {
            var levels = new SortedSet<double>();
            foreach (var t in texts)
            {
                var m = Regex.Match((t ?? "").Trim(), @"^(\d+(?:\.\d+)?)\s*\+$");
                if (m.Success && double.TryParse(m.Groups[1].Value,
                        NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                    levels.Add(Math.Round(v, 2));
            }
            var diffs = levels.Zip(levels.Skip(1), (a, b) => Math.Round(b - a, 2))
                              .Where(d => d >= 2.2 && d <= 5.0).ToList();
            if (diffs.Count == 0) return 0;
            return diffs.GroupBy(d => d).OrderByDescending(g => g.Count()).First().Key;
        }

        public static List<ScheduleTable> ParseScheduleTables(List<TextEnt> texts, double scale)
        {
            var tables = new List<ScheduleTable>();
            if (texts.Count < 4) return tables;
            double medH = texts.Select(t => t.H).Where(h => h > 0).OrderBy(h => h)
                               .ElementAtOrDefault(texts.Count / 2);
            if (medH <= 0) medH = 0.25 / Math.Max(scale, 1e-9) * scale; // احتياطي
            double rowTol = Math.Max(medH * 0.7, 1e-6);

            // صفوف: تجميع حسب Y تنازلياً
            var rows = new List<List<TextEnt>>();
            foreach (var t in texts.OrderByDescending(t => t.Y))
            {
                var row = rows.FirstOrDefault(r => Math.Abs(r[0].Y - t.Y) <= rowTol);
                if (row == null) { row = new List<TextEnt>(); rows.Add(row); }
                row.Add(t);
            }
            foreach (var r in rows) r.Sort((a, b) => a.X.CompareTo(b.X));
            rows = rows.OrderByDescending(r => r[0].Y).ToList();

            var usedRows = new HashSet<int>();
            for (int i = 0; i < rows.Count; i++)
            {
                if (usedRows.Contains(i)) continue;
                var headerRow = rows[i];
                int headerHits = headerRow.Count(t => IsHeaderText(t.Value));
                bool titleAbove = i > 0 && rows[i - 1].Any(t => t.Value.Contains("جدول"));
                if (headerHits < 2 || headerRow.Count < 2) continue;

                var table = new ScheduleTable
                {
                    Title = titleAbove
                        ? string.Join(" ", rows[i - 1].Select(t => t.Value))
                        : "جدول",
                    Headers = headerRow.Select(t => t.Value.Trim()).ToList()
                };
                var colX = headerRow.Select(t => t.X).ToList();
                double headerY = headerRow[0].Y;
                double maxGap = medH * 4;

                for (int j = i + 1; j < rows.Count; j++)
                {
                    var row = rows[j];
                    double gap = (j == i + 1 ? headerY : rows[j - 1][0].Y) - row[0].Y;
                    if (gap > maxGap || gap < 0) break;
                    if (row.Count(t => IsHeaderText(t.Value)) >= 2) break; // جدول جديد
                    // خلايا الصف: أقرب عمود
                    var cells = Enumerable.Repeat("", colX.Count).ToList();
                    bool any = false;
                    foreach (var t in row)
                    {
                        int col = 0; double best = double.MaxValue;
                        for (int c = 0; c < colX.Count; c++)
                        {
                            double d = Math.Abs(t.X - colX[c]);
                            if (d < best) { best = d; col = c; }
                        }
                        cells[col] = string.IsNullOrEmpty(cells[col]) ? t.Value.Trim() : cells[col] + " " + t.Value.Trim();
                        any = true;
                    }
                    if (!any || cells.All(c => string.IsNullOrWhiteSpace(c))) break;
                    table.Rows.Add(cells);
                    usedRows.Add(j);
                }
                if (table.Rows.Count == 0) continue;
                usedRows.Add(i);
                table.Kind = ClassifySchedule(table);
                tables.Add(table);
            }
            return tables;
        }

        private static string ClassifySchedule(ScheduleTable t)
        {
            string all = (t.Title + " " + string.Join(" ", t.Headers)).ToUpperInvariant();
            if (all.Contains("كمر") || all.Contains("BEAM")) return "كمرات";
            if (all.Contains("قواعد") || all.Contains("قاعدة") || all.Contains("FOOTING")) return "قواعد";
            if (all.Contains("فتحات") || all.Contains("باب") || all.Contains("شباك") || all.Contains("DOOR") || all.Contains("WINDOW")) return "فتحات";
            if (all.Contains("أعمدة") || all.Contains("اعمدة") || all.Contains("عمود") || all.Contains("COLUMN")) return "أعمدة";
            return "عام";
        }

        private static int FindColumn(ScheduleTable t, params string[] keys)
        {
            for (int i = 0; i < t.Headers.Count; i++)
            {
                string h = t.Headers[i].ToUpperInvariant();
                if (keys.Any(k => h.Contains(k.ToUpperInvariant()))) return i;
            }
            return -1;
        }

        private static double CellDim(List<string> row, int col)
        {
            if (col < 0 || col >= row.Count) return 0;
            return TryParseNumber(row[col], out double v) ? NormalizeDim(v) : 0;
        }

        private static int CellCount(List<string> row, int col)
        {
            if (col < 0 || col >= row.Count) return 1;
            return TryParseNumber(row[col], out double v) && v > 0 ? (int)Math.Round(v) : 1;
        }

        /// <summary>تحويل صفوف الجداول المصنفة إلى عناصر قابلة للمراجعة.</summary>
        public static List<DetectedElement> ElementsFromSchedules(List<ScheduleTable> tables)
        {
            var result = new List<DetectedElement>();
            foreach (var t in tables)
            {
                if (t.Kind == "عام") continue;
                // مسار المحلل المتخصص: قيم رقمية وتسليح جاهزة
                if (t.ParsedRows != null && t.ParsedRows.Count > 0)
                {
                    foreach (var pr in t.ParsedRows)
                    {
                        var el = new DetectedElement
                        {
                            Name = pr.Code ?? "",
                            Count = pr.Count ?? 1,
                            Source = $"جدول {t.Kind}",
                            Confidence = t.Confidence > 0 ? t.Confidence : 85,
                            RebarText = string.Join(" + ", pr.Rebar.Select(r => r.ToString())),
                            // وزن المتر الطولي: Σ عدد×قطر²/162 (كجم/م)
                            RebarKgPerMeter = pr.Rebar.Sum(r => r.Count * r.DiameterMm * r.DiameterMm / 162.0)
                        };
                        double w = (pr.WidthCm ?? 0) / 100.0;
                        double d = (pr.DepthCm ?? 0) / 100.0;
                        switch (t.Kind)
                        {
                            case "أعمدة":
                                el.Width = w; el.Depth = d;
                                break;
                            case "كمرات":
                                el.Width = w; el.Depth = d; el.Length = pr.LengthM ?? 0;
                                if (el.Length == 0) el.Notes = "الطول غير مذكور — أدخله";
                                break;
                            case "قواعد":
                                el.Width = pr.LengthM ?? w;
                                el.Depth = pr.LengthM.HasValue ? w : d;
                                el.Thickness = (pr.ThicknessCm ?? pr.HeightCm ?? 0) / 100.0;
                                break;
                            case "فتحات":
                                el.Width = w;
                                // الارتفاع: HeightCm أو ثاني رقم في المقاس المركب (DepthCm)
                                el.Depth = (pr.HeightCm ?? pr.DepthCm ?? 0) / 100.0;
                                bool door = el.Name.StartsWith("D", StringComparison.OrdinalIgnoreCase)
                                            || t.Title.Contains("باب") || el.Depth >= 2.0;
                                el.Notes = door ? "باب" : "شباك";
                                break;
                        }
                        if (el.Width > 0 || el.Length > 0) result.Add(el);
                    }
                    continue;
                }
                int cName = FindColumn(t, "النوع", "الرمز", "الموديل", "الكود", "الاسم", "MARK", "CODE", "MODEL", "TYPE");
                int cW = FindColumn(t, "العرض", "WIDTH");
                int cL = FindColumn(t, "الطول", "LENGTH");
                int cD = FindColumn(t, "العمق", "DEPTH");
                int cH = FindColumn(t, "الارتفاع", "HEIGHT");
                int cTh = FindColumn(t, "السمك", "THICK");
                int cCount = FindColumn(t, "العدد", "الكمية", "COUNT", "QTY");
                int cSize = FindColumn(t, "المقاس", "SIZE");
                int cRebar = FindColumn(t, "التسليح", "الحديد", "REBAR");

                foreach (var row in t.Rows)
                {
                    string name = cName >= 0 && cName < row.Count ? row[cName].Trim() : "";
                    double w = CellDim(row, cW), l = CellDim(row, cL);
                    double d = CellDim(row, cD), h = CellDim(row, cH), th = CellDim(row, cTh);
                    // مقاس مركب مثل 25×60 أو 100x210
                    if ((w == 0 || (d == 0 && h == 0)) && cSize >= 0 && cSize < row.Count)
                    {
                        var parts = Regex.Split(row[cSize], @"[×xX\*]").Where(p => p.Trim().Length > 0).ToList();
                        if (parts.Count >= 2 && TryParseNumber(parts[0], out double p0) && TryParseNumber(parts[1], out double p1))
                        {
                            w = NormalizeDim(p0);
                            if (t.Kind == "فتحات") h = NormalizeDim(p1); else d = NormalizeDim(p1);
                        }
                    }
                    string rebarCell = cRebar >= 0 && cRebar < row.Count ? row[cRebar].Trim() : "";
                    var rebarParsed = CadScheduleParser.ParseRebar(rebarCell);
                    string rebarNote = rebarCell.Length > 0 ? $"تسليح: {rebarCell}" : "";
                    var el = new DetectedElement
                    {
                        Name = name,
                        Count = CellCount(row, cCount),
                        Source = $"جدول {t.Kind}",
                        Confidence = 90,
                        Notes = rebarNote,
                        RebarText = string.Join(" + ", rebarParsed.Select(r => r.ToString())),
                        RebarKgPerMeter = rebarParsed.Sum(r => r.Count * r.DiameterMm * r.DiameterMm / 162.0)
                    };
                    switch (t.Kind)
                    {
                        case "أعمدة":
                            el.Width = w; el.Depth = d > 0 ? d : l;
                            break;
                        case "كمرات":
                            el.Width = w; el.Depth = d > 0 ? d : h; el.Length = l;
                            if (el.Length == 0) el.Notes = (el.Notes + " الطول غير مذكور — أدخله").Trim();
                            break;
                        case "قواعد":
                            el.Width = l > 0 ? l : w; el.Depth = w > 0 && l > 0 ? w : d;
                            el.Thickness = th > 0 ? th : h;
                            break;
                        case "فتحات":
                            el.Width = w; el.Depth = h;
                            bool door = name.StartsWith("D", StringComparison.OrdinalIgnoreCase)
                                        || t.Title.Contains("باب") || el.Depth >= 2.0;
                            el.Notes = (door ? "باب " : "شباك ") + el.Notes;
                            el.Notes = el.Notes.Trim();
                            break;
                    }
                    if (el.Width > 0 || el.Length > 0)
                        result.Add(el);
                }
            }
            return result;
        }

        // ============================================================
        // حساب الكميات من العناصر المراجَعة
        // ============================================================
        public class ComputeInputs
        {
            public double ColumnHeight = 3.0;
            public double WallHeight = 3.0;
            public double FootingThickness = 0.6;
            public double PlainConcreteThickness = 0.1;
            public double ExcavationDepth = 1.5;
            public double ExcavationMargin = 0.3;   // زيادة حول القاعدة من كل جهة
            public double ColumnRebarKgPerM3 = 120;
            public double BeamRebarKgPerM3 = 110;
            public double FootingRebarKgPerM3 = 80;
            public bool IncludeBrick = true;
            public bool IncludePlaster = false;
            public bool IncludePaint = false;
            public Func<string, double> Price = _ => 0;
        }

        public static QuantityCalculatorService.CalcResult ComputeQuantities(
            RecognitionResult r, ComputeInputs inp)
        {
            var res = new QuantityCalculatorService.CalcResult();
            void Line(string desc, string unit, double qty, string priceKey)
            {
                if (qty <= 0.0001) return;
                res.Lines.Add(new QuantityCalculatorService.EstimateLine
                {
                    Description = desc, Unit = unit,
                    Quantity = Math.Round(qty, 2), UnitPrice = inp.Price(priceKey)
                });
            }

            // حديد: تسليح الجدول الفعلي (كجم/م × طول العنصر) يتقدم على نسبة كجم/م³
            (double Used, double Sched, double Est) Steel(
                IEnumerable<DetectedElement> els, Func<DetectedElement, double> vol,
                Func<DetectedElement, double> len, double kgPerM3)
            {
                double sched = 0, est = 0, used = 0;
                foreach (var e in els)
                {
                    double eEst = vol(e) * (e.RebarKgPerM3 > 0 ? e.RebarKgPerM3 : kgPerM3);
                    est += eEst;
                    if (e.RebarKgPerMeter > 0 && len(e) > 0)
                    {
                        double eSched = e.RebarKgPerMeter * len(e) * Math.Max(1, e.Count);
                        sched += eSched; used += eSched;
                    }
                    else used += eEst;
                }
                return (used, sched, est);
            }
            string SteelNote((double Used, double Sched, double Est) st) => st.Sched > 0
                ? $"حديد من الجدول {st.Sched:F0} كجم (التقديري بنسبة كجم/م³ كان {st.Est:F0})"
                : $"حديد تقديري {st.Est:F0} كجم";

            // أعمدة
            var cols = r.Columns.Where(c => c.Include && c.Width > 0 && c.Depth > 0).ToList();
            if (cols.Count > 0)
            {
                double vol = cols.Sum(c => c.Width * c.Depth * inp.ColumnHeight * c.Count);
                double form = cols.Sum(c => 2 * (c.Width + c.Depth) * inp.ColumnHeight * c.Count);
                var steel = Steel(cols, c => c.Width * c.Depth * inp.ColumnHeight * c.Count,
                    _ => inp.ColumnHeight, inp.ColumnRebarKgPerM3);
                res.Breakdown.Add($"أعمدة: {cols.Sum(c => c.Count)} عمود × ارتفاع {inp.ColumnHeight:F2} م = خرسانة {vol:F2} م³، شدات {form:F1} م²، {SteelNote(steel)}");
                Line("خرسانة مسلحة أعمدة", "م³", vol, "concrete_m3");
                Line("شدات أعمدة", "م²", form, "formwork_m2");
                Line(steel.Sched > 0 ? "حديد تسليح أعمدة (من الجدول)" : "حديد تسليح أعمدة (تقديري)", "كجم", steel.Used, "steel_kg");
            }

            // كمرات
            var beams = r.Beams.Where(b => b.Include && b.Width > 0 && b.Length > 0).ToList();
            var beamsNoDepth = beams.Where(b => b.Depth <= 0).ToList();
            if (beamsNoDepth.Count > 0)
                res.Breakdown.Add($"⚠ {beamsNoDepth.Count} كمرة بلا عمق — استُبعدت من الحساب حتى يُدخل عمقها.");
            beams = beams.Where(b => b.Depth > 0).ToList();
            if (beams.Count > 0)
            {
                double vol = beams.Sum(b => b.Width * b.Depth * b.Length * Math.Max(1, b.Count));
                double form = beams.Sum(b => (2 * b.Depth + b.Width) * b.Length * Math.Max(1, b.Count));
                var steel = Steel(beams, b => b.Width * b.Depth * b.Length * Math.Max(1, b.Count),
                    b => b.Length, inp.BeamRebarKgPerM3);
                res.Breakdown.Add($"كمرات: خرسانة {vol:F2} م³، شدات {form:F1} م²، {SteelNote(steel)}");
                Line("خرسانة مسلحة كمرات", "م³", vol, "concrete_m3");
                Line("شدات كمرات", "م²", form, "formwork_m2");
                Line(steel.Sched > 0 ? "حديد تسليح كمرات (من الجدول)" : "حديد تسليح كمرات (تقديري)", "كجم", steel.Used, "steel_kg");
            }

            // قواعد
            var foots = r.Footings.Where(f => f.Include && f.Width > 0 && f.Depth > 0).ToList();
            if (foots.Count > 0)
            {
                double vol = foots.Sum(f => f.Width * f.Depth
                    * (f.Thickness > 0 ? f.Thickness : inp.FootingThickness) * f.Count);
                double plain = foots.Sum(f => (f.Width + 0.2) * (f.Depth + 0.2)
                    * inp.PlainConcreteThickness * f.Count);
                double exc = foots.Sum(f => (f.Width + 2 * inp.ExcavationMargin)
                    * (f.Depth + 2 * inp.ExcavationMargin) * inp.ExcavationDepth * f.Count);
                double steel = foots.Sum(f => f.Width * f.Depth
                    * (f.Thickness > 0 ? f.Thickness : inp.FootingThickness) * f.Count
                    * (f.RebarKgPerM3 > 0 ? f.RebarKgPerM3 : inp.FootingRebarKgPerM3));
                res.Breakdown.Add($"قواعد: {foots.Sum(f => f.Count)} قاعدة — حفر {exc:F1} م³، عادية {plain:F2} م³، مسلحة {vol:F2} م³، حديد تقديري {steel:F0} كجم" +
                    (foots.Any(f => f.RebarText.Length > 0)
                        ? $" (تسليح الجدول: {string.Join("، ", foots.Where(f => f.RebarText.Length > 0).Select(f => f.Name + " " + f.RebarText))} — طول الشبكة غير محسوب، بقي التقديري)"
                        : ""));
                Line("حفر قواعد", "م³", exc, "excavation_m3");
                Line("خرسانة عادية قواعد", "م³", plain, "plain_concrete_m3");
                Line("خرسانة مسلحة قواعد", "م³", vol, "concrete_m3");
                Line("حديد تسليح قواعد (تقديري)", "كجم", steel, "steel_kg");
            }

            // حوائط → طوب (+ محارة/دهانات اختيارية)
            var walls = r.Walls.Where(w => w.Include && w.TotalLength > 0).ToList();
            double openingsArea = r.OpeningsArea;
            double totalWallArea = walls.Sum(w => w.TotalLength) * inp.WallHeight;
            foreach (var w in walls)
            {
                double area = w.TotalLength * inp.WallHeight;
                double share = totalWallArea > 0 ? openingsArea * area / totalWallArea : 0;
                res.Breakdown.Add($"حوائط {w.Classification} (سمك {w.ThicknessCm:F0} سم): طول {w.TotalLength:F1} م × ارتفاع {inp.WallHeight:F2} = {area:F1} م²، خصم فتحات {share:F1} م²");
                if (inp.IncludeBrick)
                {
                    var brick = QuantityCalculatorService.Brick(
                        w.TotalLength, inp.WallHeight, 1, share, Math.Max(1, w.Wythes),
                        25, 12, 6, 1, 5, 4, 1.30,
                        inp.Price(PriceBookService.Keys.BrickUnit), inp.Price("cement_bag"), inp.Price("sand_m3"));
                    foreach (var line in brick.Lines)
                    {
                        line.Description += $" — {w.Classification}";
                        res.Lines.Add(line);
                    }
                }
                double netArea = Math.Max(0, area - share);
                if (inp.IncludePlaster)
                    Line($"محارة حوائط {w.Classification} (وجهين)", "م²", netArea * 2, "plaster_m2");
                if (inp.IncludePaint)
                    Line($"دهانات حوائط {w.Classification} (وجهين)", "م²", netArea * 2, "paint_m2");
            }
            if (openingsArea > 0)
                res.Breakdown.Add($"إجمالي مساحة الفتحات المخصومة: {openingsArea:F2} م² ({r.Openings.Where(o => o.Include).Sum(o => o.Count)} فتحة)");
            res.Breakdown.Add("⚠ الحديد تقديري بنسبة كجم/م³ — راجع جداول التسليح قبل الاعتماد.");
            return res;
        }

        // ============================================================
        // حفظ تصنيف الطبقات وجلسة التعرف
        // ============================================================
        private static string DataDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppProfile.LocalRootName);

        public static Dictionary<string, CadCategory> LoadLayerMapping(string? path = null)
        {
            try
            {
                path ??= Path.Combine(DataDir, "cad-layer-mapping.json");
                if (!File.Exists(path)) return new Dictionary<string, CadCategory>();
                var raw = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
                var map = new Dictionary<string, CadCategory>();
                if (raw != null)
                    foreach (var kv in raw)
                        if (Enum.TryParse(kv.Value, out CadCategory cat)) map[kv.Key] = cat;
                return map;
            }
            catch { return new Dictionary<string, CadCategory>(); }
        }

        public static void SaveLayerMapping(IEnumerable<LayerInfo> layers, string? path = null)
        {
            try
            {
                path ??= Path.Combine(DataDir, "cad-layer-mapping.json");
                var map = LoadLayerMapping(path);
                foreach (var l in layers)
                    foreach (var name in l.Name.Split(new[] { " + " }, StringSplitOptions.RemoveEmptyEntries))
                        map[name.Trim()] = l.Category;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, JsonSerializer.Serialize(
                    map.ToDictionary(kv => kv.Key, kv => kv.Value.ToString()),
                    new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { /* اختياري */ }
        }

        public static string SaveSession(RecognitionResult result, string? dir = null)
        {
            dir ??= Path.Combine(DataDir, "cad-sessions");
            Directory.CreateDirectory(dir);
            string safe = string.Join("_", (result.FileName ?? "drawing")
                .Split(Path.GetInvalidFileNameChars()));
            string path = Path.Combine(dir, safe + ".json");
            File.WriteAllText(path, JsonSerializer.Serialize(result,
                new JsonSerializerOptions { WriteIndented = true }));
            return path;
        }

        public static RecognitionResult? LoadSession(string drawingFileName, string? dir = null)
        {
            try
            {
                dir ??= Path.Combine(DataDir, "cad-sessions");
                string safe = string.Join("_", (drawingFileName ?? "")
                    .Split(Path.GetInvalidFileNameChars()));
                string path = Path.Combine(dir, safe + ".json");
                if (!File.Exists(path)) return null;
                return JsonSerializer.Deserialize<RecognitionResult>(File.ReadAllText(path));
            }
            catch { return null; }
        }
    }
}
