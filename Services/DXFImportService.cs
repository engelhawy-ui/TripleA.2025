using netDxf;
using netDxf.Entities;
using netDxf.Tables;
using netDxf.Blocks;
using netDxf.Header;
using System.Collections.Generic;
using System.Linq;

namespace SimpleAccountingAppNew.Services
{
    public class DXFImportService
    {
        public List<AutoCADImportService.QuantityItem> ImportQuantitiesFromDXF(string dxfFilePath)
        {
            var quantities = new List<AutoCADImportService.QuantityItem>();

            try
            {
                // Check DXF file version before loading
                var dxfVersion = DxfDocument.CheckDxfFileVersion(dxfFilePath);
                if (dxfVersion < DxfVersion.AutoCad2000)
                {
                    throw new System.Exception($"إصدار DXF غير مدعوم (قبل AutoCAD 2000). يرجى استخدام DWG بدلاً من DXF.");
                }

                // Load DXF file
                var dxfDocument = DxfDocument.Load(dxfFilePath);

                // Get all entities from ModelSpace
                var entities = dxfDocument.Blocks[netDxf.Blocks.Block.DefaultModelSpaceName].Entities;

                foreach (var entity in entities)
                {
                    try
                    {
                        var item = new AutoCADImportService.QuantityItem
                        {
                            Layer = entity.Layer.Name ?? "",
                            Handle = entity.Handle.ToString() ?? ""
                        };

                        // Extract Blocks (Insert)
                        if (entity is Insert insert)
                        {
                            item.BlockName = insert.Block.Name ?? "";
                            item.Count = 1;

                            // Extract Position
                            item.X = insert.Position.X;
                            item.Y = insert.Position.Y;
                            item.Z = insert.Position.Z;

                            // Extract Attributes
                            if (insert.Attributes != null)
                            {
                                foreach (var attr in insert.Attributes)
                                {
                                    if (!string.IsNullOrEmpty(attr.Tag) && attr.Value != null)
                                    {
                                        item.Attributes[attr.Tag] = attr.Value.ToString();
                                    }
                                }
                            }

                            quantities.Add(item);
                        }
                        // Extract Lines
                        else if (entity is Line line)
                        {
                            item.Description = "Line";
                            item.Count = 1;

                            double length = System.Math.Sqrt(System.Math.Pow(line.EndPoint.X - line.StartPoint.X, 2) + 
                                                   System.Math.Pow(line.EndPoint.Y - line.StartPoint.Y, 2));
                            item.Description += $" - الطول: {length:F2}";

                            quantities.Add(item);
                        }
                        // Extract Polylines (if accessible)
                        // Polyline support may be limited in netDxf, skipping for now
                        // Extract Text
                        else if (entity is Text text)
                        {
                            item.Description = "Text";
                            item.Count = 1;
                            item.BlockName = text.Value ?? "";
                            item.X = text.Position.X;
                            item.Y = text.Position.Y;
                            item.Z = text.Position.Z;

                            quantities.Add(item);
                        }
                        // Extract MText
                        else if (entity is MText mtext)
                        {
                            item.Description = "MText";
                            item.Count = 1;
                            item.BlockName = mtext.Value ?? "";
                            item.X = mtext.Position.X;
                            item.Y = mtext.Position.Y;
                            item.Z = mtext.Position.Z;

                            quantities.Add(item);
                        }
                    }
                    catch
                    {
                        // Skip entities that cannot be read
                        continue;
                    }
                }
            }
            catch (System.Exception ex)
            {
                throw new System.Exception($"خطأ في استيراد DXF: {ex.Message}");
            }

            return quantities;
        }

        // Use the same RTL-aware parser for DXF
        public (List<AutoCADImportService.OpeningSchedule> schedule, double tableX) ParseScheduleRtl(List<AutoCADImportService.QuantityItem> items, double unitConversionFactor = 1.0)
        {
            var texts = items.Where(t => t.Description == "Text" && !string.IsNullOrWhiteSpace(t.BlockName)).ToList();
            var models = texts.Where(t => System.Text.RegularExpressions.Regex.IsMatch(t.BlockName.Trim(), @"^[A-Za-z]{1,2}\d{1,2}$")).ToList();
            
            if (models.Count == 0) 
                return (new List<AutoCADImportService.OpeningSchedule>(), 0);

            // عمود الجدول = أكبر مجموعة موديلات واقفة على نفس الـ X
            double tableX = models.GroupBy(m => System.Math.Round(m.X / 0.5) * 0.5)
                                  .OrderByDescending(g => g.Count()).First().Average(m => m.X);
            
            var rows = models.Where(m => System.Math.Abs(m.X - tableX) < 0.5).ToList();

            var result = new List<AutoCADImportService.OpeningSchedule>();
            foreach (var r in rows)
            {
                var nums = new List<double>();
                foreach (var t in texts.Where(t => t.X < r.X - 0.2 && t.X > r.X - 4 && System.Math.Abs(t.Y - r.Y) <= 0.3)
                                   .OrderByDescending(t => t.X))  // من اليمين لليسار
                {
                    if (TryParseNumber(t.BlockName, out var v)) 
                        nums.Add(v);
                }

                if (nums.Count >= 2)
                {
                    // تطبيق معامل التحويل للوحدات
                    double width = nums[0] * unitConversionFactor;
                    double height = nums[1] * unitConversionFactor;
                    double sillHeight = nums.Count > 2 ? nums[2] * unitConversionFactor : 0;

                    result.Add(new AutoCADImportService.OpeningSchedule 
                    { 
                        Model = r.BlockName.Trim(), 
                        Width = width, 
                        Height = height,
                        SillHeight = sillHeight
                    });
                }
            }
            return (result, tableX);
        }

        public string FindNearestTag(AutoCADImportService.QuantityItem block, List<AutoCADImportService.QuantityItem> items, double tableX, double maxDist = 1.0)
        {
            return items.Where(t => t.Description == "Text" && System.Text.RegularExpressions.Regex.IsMatch((t.BlockName ?? "").Trim(), @"^[A-Za-z]{1,2}\d{1,2}$")
                            && System.Math.Abs(t.X - tableX) > 1.0)  // استبعد نصوص الجدول
                .Select(t => (t, d: System.Math.Sqrt(System.Math.Pow(t.X - block.X, 2) + System.Math.Pow(t.Y - block.Y, 2))))
                .Where(x => x.d <= maxDist).OrderBy(x => x.d)
                .Select(x => x.t.BlockName.Trim()).FirstOrDefault();
        }

        private static bool TryParseNumber(string s, out double v)
        {
            if (string.IsNullOrWhiteSpace(s))
            {
                v = 0;
                return false;
            }

            // تحويل الأرقام العربية إلى إنجليزية
            s = new string(s.Trim().Select(c => c >= '٠' && c <= '٩' ? (char)('0' + (c - '٠')) : c).ToArray());
            
            // توحيد الفاصلة العشرية
            s = s.Replace('٫', '.').Replace(',', '.');
            
            return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v);
        }
    }
}
