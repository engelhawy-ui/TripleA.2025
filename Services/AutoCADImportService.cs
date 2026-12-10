using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;

namespace SimpleAccountingAppNew.Services
{
    public class AutoCADImportService
    {
        public class QuantityItem
        {
            public string Layer { get; set; }
            public string BlockName { get; set; }
            public string Handle { get; set; }
            public double X { get; set; }
            public double Y { get; set; }
            public double Z { get; set; }
            public string Description { get; set; }
            public int Count { get; set; }
            public Dictionary<string, string> Attributes { get; set; } = new Dictionary<string, string>();
        }

        public class TableData
        {
            public string TableName { get; set; }
            public List<TableCell> Cells { get; set; } = new List<TableCell>();
        }

        public class TableCell
        {
            public int Row { get; set; }
            public int Column { get; set; }
            public string Text { get; set; }
        }

        public class GeometryData
        {
            public double WallArea { get; set; }
            public double FloorArea { get; set; }
            public double CeilingArea { get; set; }
            public double WallHeight { get; set; }
            public List<OpeningGeometry> Openings { get; set; } = new List<OpeningGeometry>();
        }

        public class OpeningGeometry
        {
            public string Type { get; set; }
            public double Width { get; set; }
            public double Height { get; set; }
            public double X { get; set; }
            public double Y { get; set; }
        }

        public class OpeningSchedule
        {
            public string Model { get; set; }
            public double Width { get; set; }
            public double Height { get; set; }
            public double SillHeight { get; set; }
        }

        public double LastUnitConversionFactor { get; private set; } = 1.0; // معامل التحويل من آخر استيراد

        // AutoCAD مشغول/لسه بيحمّل: RPC_E_CALL_REJECTED وأخواتها.
        // نعيد المحاولة بفواصل قصيرة، وبعدها نعرض إرشاداً واضحاً بدل خطأ COM الخام.
        private const int RpcCallRejected = unchecked((int)0x80010001);
        private const int RpcServerCallRetryLater = unchecked((int)0x8001010A);
        private const int CoServerExecFailure = unchecked((int)0x80080005);

        public const string AutoCADBusyGuidance =
            "AutoCAD مشغول أو لسه بيحمّل. افتح AutoCAD الأول وانتظر تحميله بالكامل ثم حاول مرة أخرى، " +
            "أو احفظ الرسم بصيغة DXF (Save As → DXF) واستخدم ملف DXF — أسرع ولا يحتاج AutoCAD.";

        private static bool IsAutoCADBusy(COMException ex) =>
            ex.ErrorCode == RpcCallRejected ||
            ex.ErrorCode == RpcServerCallRetryLater ||
            ex.ErrorCode == CoServerExecFailure;

        private static T RetryCom<T>(Func<T> operation, int maxAttempts = 6, int delayMs = 2000)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return operation();
                }
                catch (COMException ex) when (IsAutoCADBusy(ex))
                {
                    if (attempt >= maxAttempts)
                        throw new Exception(AutoCADBusyGuidance, ex);
                    Thread.Sleep(delayMs);
                }
            }
        }

        private static dynamic CreateAutoCADApplication(Type acadType) =>
            RetryCom<dynamic>(() =>
            {
                dynamic acad = Activator.CreateInstance(acadType);
                acad.Visible = false;
                return acad;
            });

        private static dynamic OpenAutoCADDocument(dynamic acad, string filePath) =>
            RetryCom<dynamic>(() => acad.Documents.Open(filePath));

        private static void SafeComCleanup(Action cleanup)
        {
            try { cleanup(); }
            catch (COMException) { /* AutoCAD مشغول أثناء الإغلاق — لا نخفي النتيجة الأصلية */ }
            catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }
        }

        public List<QuantityItem> ImportQuantitiesFromDWG(string dwgFilePath)
        {
            var quantities = new List<QuantityItem>();

            try
            {
                // ديناميكي COM Interop لـ AutoCAD
                var acadType = Type.GetTypeFromProgID("AutoCAD.Application");
                if (acadType == null)
                {
                    throw new Exception("AutoCAD غير مثبت على الجهاز");
                }

                dynamic acad = CreateAutoCADApplication(acadType);

                try
                {
                    dynamic activeDoc = OpenAutoCADDocument(acad, dwgFilePath);

                    // تأخير إضافي للتأكد من أن المستند جاهز
                    System.Threading.Thread.Sleep(1000);

                    // قراءة وحدات المستند (INSUNITS)
                    double unitConversionFactor = 1.0; // الافتراضي: متر
                    try
                    {
                        dynamic insUnits = activeDoc.GetVariable("INSUNITS");
                        if (insUnits != null)
                        {
                            // AutoCAD INSUNITS: 0=Unspecified, 1=Inches, 2=Feet, 3=Miles, 4=Millimeters, 5=Centimeters, 6=Meters, 7=Kilometers
                            int insUnitsValue = (int)insUnits;
                            switch (insUnitsValue)
                            {
                                case 0: // Unspecified
                                    unitConversionFactor = 1.0;
                                    break;
                                case 1: // Inches
                                    unitConversionFactor = 0.0254; // 1 inch = 0.0254 m
                                    break;
                                case 2: // Feet
                                    unitConversionFactor = 0.3048; // 1 ft = 0.3048 m
                                    break;
                                case 3: // Miles
                                    unitConversionFactor = 1609.34; // 1 mile = 1609.34 m
                                    break;
                                case 4: // Millimeters
                                    unitConversionFactor = 0.001; // 1 mm = 0.001 m
                                    break;
                                case 5: // Centimeters
                                    unitConversionFactor = 0.01; // 1 cm = 0.0.1 m
                                    break;
                                case 6: // Meters
                                    unitConversionFactor = 1.0; // 1 m = 1 m
                                    break;
                                case 7: // Kilometers
                                    unitConversionFactor = 1000.0; // 1 km = 1000 m
                                    break;
                                default:
                                    unitConversionFactor = 1.0;
                                    break;
                            }
                        }
                    }
                    catch
                    {
                        // إذا فشل قراءة INSUNITS، افترض متر
                        unitConversionFactor = 1.0;
                    }

                    // حفظ معامل التحويل للاستخدام لاحقاً
                    LastUnitConversionFactor = unitConversionFactor;

                    // حساب حدود المبنى من خطوط طبقة WALL
                    double minX = double.MaxValue, maxX = double.MinValue;
                    double minY = double.MaxValue, maxY = double.MinValue;
                    
                    try
                    {
                        dynamic wallLines = activeDoc.ModelSpace;
                        foreach (dynamic entity in wallLines)
                        {
                            try
                            {
                                if (entity.ObjectName != null && 
                                    (entity.ObjectName.ToString().Contains("Line") || 
                                     entity.ObjectName.ToString().Contains("Polyline")) &&
                                    entity.Layer != null && entity.Layer.ToString().ToUpper() == "WALL")
                                {
                                    // للحصول على الحدود، نستخدم نقاط الطول
                                    if (entity.Length != null)
                                    {
                                        try
                                        {
                                            dynamic startPoint = entity.StartPoint;
                                            dynamic endPoint = entity.EndPoint;
                                            
                                            if (startPoint != null && startPoint.Length >= 2)
                                            {
                                                minX = Math.Min(minX, startPoint[0]);
                                                maxX = Math.Max(maxX, startPoint[0]);
                                                minY = Math.Min(minY, startPoint[1]);
                                                maxY = Math.Max(maxY, startPoint[1]);
                                            }
                                            
                                            if (endPoint != null && endPoint.Length >= 2)
                                            {
                                                minX = Math.Min(minX, endPoint[0]);
                                                maxX = Math.Max(maxX, endPoint[0]);
                                                minY = Math.Min(minY, endPoint[1]);
                                                maxY = Math.Max(maxY, endPoint[1]);
                                            }
                                        }
                                        catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }
                                    }
                                }
                            }
                            catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }
                        }
                    }
                    catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }

                    // حساب هامش خارج المبنى (5 أمتار)
                    double margin = 5.0 * unitConversionFactor;
                    double buildingMinX = minX - margin;
                    double buildingMaxX = maxX + margin;
                    double buildingMinY = minY - margin;
                    double buildingMaxY = maxY + margin;

                    dynamic modelSpace = activeDoc.ModelSpace;
                    int entityCount = 0;
                    int maxEntities = 10000; // حد أقصى لعدد الكيانات المستخرجة

                    // استخدام foreach مع معالجة خطأ COM
                    foreach (dynamic entity in modelSpace)
                    {
                        entityCount++;
                        if (entityCount > maxEntities)
                        {
                            // تجاوز الحد الأقصى، إيقاف القراءة
                            break;
                        }

                        try
                        {
                            var item = new QuantityItem
                            {
                                Layer = entity.Layer ?? "",
                                Handle = entity.Handle ?? ""
                            };

                            // استخراج Blocks
                            if (entity.ObjectName != null && entity.ObjectName.ToString().Contains("BlockReference"))
                            {
                                item.BlockName = entity.Name ?? "";
                                item.Count = 1;

                                // استخراج Position
                                try
                                {
                                    dynamic insertionPoint = entity.InsertionPoint;
                                    item.X = insertionPoint[0];
                                    item.Y = insertionPoint[1];
                                    item.Z = insertionPoint.Length > 2 ? insertionPoint[2] : 0;

                                    // استبعاد Blocks البعيدة عن المبنى (أكثر من 5 أمتار)
                                    if (item.X < buildingMinX || item.X > buildingMaxX ||
                                        item.Y < buildingMinY || item.Y > buildingMaxY)
                                    {
                                        // Block بعيد جداً، تخطي
                                        continue;
                                    }
                                }
                                catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }

                                // استخراج Attributes
                                try
                                {
                                    var attributes = entity.GetAttributes();
                                    foreach (dynamic attr in attributes)
                                    {
                                        if (attr.TagString != null && attr.TextString != null)
                                        {
                                            item.Attributes[attr.TagString.ToString()] = attr.TextString.ToString();
                                        }
                                    }
                                }
                                catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }

                                // استخراج Dynamic Block Properties
                                try
                                {
                                    if (entity.IsDynamicBlock)
                                    {
                                        var properties = entity.DynamicBlockReferencePropertyCollection;
                                        foreach (dynamic prop in properties)
                                        {
                                            if (prop.PropertyName != null && prop.Value != null)
                                            {
                                                item.Attributes[$"Dynamic_{prop.PropertyName}"] = prop.Value.ToString();
                                            }
                                        }
                                    }
                                }
                                catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }

                                quantities.Add(item);
                            }
                            // استخراج Lines والـ Polylines (لحساب الطول)
                            else if (entity.ObjectName != null && 
                                    (entity.ObjectName.ToString().Contains("Line") || 
                                     entity.ObjectName.ToString().Contains("Polyline")))
                            {
                                item.Description = entity.ObjectName.ToString();
                                item.Count = 1;

                                try
                                {
                                    // استخدام entity.Length للـ Line و Polyline معاً
                                    dynamic length = entity.Length;
                                    if (length != null)
                                    {
                                        double convertedLength = length * unitConversionFactor;
                                        item.Description += $" - الطول: {convertedLength:F2}";
                                    }
                                }
                                catch 
                                {
                                    // Fallback للـ Line فقط إذا فشل entity.Length
                                    try
                                    {
                                        if (entity.ObjectName.ToString().Contains("Line"))
                                        {
                                            dynamic startPoint = entity.StartPoint;
                                            dynamic endPoint = entity.EndPoint;
                                            double dx = endPoint[0] - startPoint[0];
                                            double dy = endPoint[1] - startPoint[1];
                                            double dz = endPoint.Length > 2 ? endPoint[2] - startPoint[2] : 0;
                                            double rawLength = Math.Sqrt(dx*dx + dy*dy + dz*dz);
                                            double convertedLength = rawLength * unitConversionFactor;
                                            item.Description += $" - الطول: {convertedLength:F2}";
                                        }
                                    }
                                    catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }
                                }

                                quantities.Add(item);
                            }
                            // استخراج Text (للجداول)
                            else if (entity.ObjectName != null && entity.ObjectName.ToString().Contains("Text"))
                            {
                                item.Description = "Text";
                                item.Count = 1;

                                try
                                {
                                    item.BlockName = entity.TextString ?? "";
                                    dynamic insertionPoint = entity.InsertionPoint;
                                    item.X = insertionPoint[0];
                                    item.Y = insertionPoint[1];
                                }
                                catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }

                                quantities.Add(item);
                            }
                            // استخراج Tables حقيقية من AutoCAD
                            else if (entity.ObjectName != null && entity.ObjectName.ToString().Contains("Table"))
                            {
                                item.Description = "Table";
                                item.Count = 1;

                                try
                                {
                                    // قراءة اسم الجدول
                                    item.BlockName = entity.Name ?? "UnknownTable";

                                    // قراءة بيانات الجدول
                                    int rows = entity.Rows;
                                    int columns = entity.Columns;

                                    for (int r = 0; r < rows; r++)
                                    {
                                        for (int c = 0; c < columns; c++)
                                        {
                                            try
                                            {
                                                string cellText = entity.GetTextString(r, c) ?? "";
                                                if (!string.IsNullOrWhiteSpace(cellText))
                                                {
                                                    item.Attributes[$"Row{r}_Col{c}"] = cellText;
                                                }
                                            }
                                            catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }
                                        }
                                    }
                                }
                                catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }

                                quantities.Add(item);
                            }
                        }
                        catch (Exception ex)
                        {
                            // تجاهل العناصر التي لا يمكن قراءتها
                            continue;
                        }
                    }

                    SafeComCleanup(() => activeDoc.Close(false));
                }
                finally
                {
                    SafeComCleanup(() => acad.Quit());
                }
            }
            catch (COMException ex) when (IsAutoCADBusy(ex))
            {
                throw new Exception(AutoCADBusyGuidance, ex);
            }
            catch (COMException ex)
            {
                throw new Exception($"خطأ في الاتصال بـ AutoCAD: {ex.Message}", ex);
            }
            catch (Exception ex) when (ex.Message == AutoCADBusyGuidance)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new Exception($"خطأ في استيراد DWG: {ex.Message}", ex);
            }

            return quantities;
        }

        public List<TableData> ImportTablesFromDWG(string dwgFilePath)
        {
            var tables = new List<TableData>();

            try
            {
                var acadType = Type.GetTypeFromProgID("AutoCAD.Application");
                if (acadType == null)
                {
                    throw new Exception("AutoCAD غير مثبت على الجهاز");
                }

                dynamic acad = CreateAutoCADApplication(acadType);

                try
                {
                    dynamic activeDoc = OpenAutoCADDocument(acad, dwgFilePath);

                    System.Threading.Thread.Sleep(3000);

                    dynamic tableCollection = activeDoc.Tables;

                    if (tableCollection != null)
                    {
                        foreach (dynamic table in tableCollection)
                        {
                            try
                            {
                                var tableData = new TableData
                                {
                                    TableName = table.Name ?? "Table"
                                };

                                // استخراج خلايا الجدول
                                for (int row = 0; row < table.Rows; row++)
                                {
                                    for (int col = 0; col < table.Columns; col++)
                                    {
                                        try
                                        {
                                            dynamic cell = table.Cell(row, col);
                                            tableData.Cells.Add(new TableCell
                                            {
                                                Row = row,
                                                Column = col,
                                                Text = cell.TextString ?? ""
                                            });
                                        }
                                        catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }
                                    }
                                }

                                tables.Add(tableData);
                            }
                            catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }
                        }
                    }

                    SafeComCleanup(() => activeDoc.Close(false));
                }
                finally
                {
                    SafeComCleanup(() => acad.Quit());
                }
            }
            catch (COMException ex) when (IsAutoCADBusy(ex))
            {
                throw new Exception(AutoCADBusyGuidance, ex);
            }
            catch (Exception ex) when (ex.Message == AutoCADBusyGuidance)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new Exception($"خطأ في استيراد الجداول: {ex.Message}", ex);
            }

            return tables;
        }

        public bool IsAutoCADInstalled()
        {
            try
            {
                var acadType = Type.GetTypeFromProgID("AutoCAD.Application");
                return acadType != null;
            }
            catch
            {
                return false;
            }
        }

        public List<OpeningSchedule> ParseOpeningScheduleFromText(List<QuantityItem> textItems, double unitConversionFactor = 1.0)
        {
            var schedule = new List<OpeningSchedule>();

            try
            {
                // استخراج النصوص من جميع الطبقات
                var tableTexts = textItems
                    .Where(t => t.Description == "Text" && !string.IsNullOrWhiteSpace(t.BlockName))
                    .OrderBy(t => t.Y)
                    .ThenBy(t => t.X)
                    .ToList();

                // تجميع النصوص حسب الـ Y (للصفوف) - زيادة التسامح إلى 2.0
                var textByY = tableTexts
                    .GroupBy(t => Math.Round(t.Y / 2.0) * 2.0)
                    .OrderBy(g => g.Key)
                    .ToList();

                // تحليل كل صف
                foreach (var row in textByY)
                {
                    var textsInRow = row.OrderBy(q => q.X).ToList();

                    // البحث عن نمط النموذج (ب، ش، D، W)
                    string model = textsInRow.FirstOrDefault(q =>
                        q.BlockName.Contains("ب") || q.BlockName.Contains("ش") ||
                        q.BlockName.Contains("D") || q.BlockName.Contains("W"))?.BlockName ?? "";

                    if (!string.IsNullOrWhiteSpace(model))
                    {
                        // البحث عن الأرقام المجاورة للعرض والارتفاع
                        double width = 0;
                        double height = 0;

                        foreach (var text in textsInRow)
                        {
                            // محاولة قراءة الأرقام من النص
                            string textStr = text.BlockName.Trim();
                            
                            // إزالة أي مسافات أو رموز إضافية
                            textStr = textStr.Replace(" ", "").Replace(",", ".");
                            
                            if (double.TryParse(textStr, out double value))
                            {
                                // تطبيق معامل التحويل للوحدات
                                double convertedValue = value * unitConversionFactor;
                                
                                // أبعاد معقولة (بعد التحويل للمتر)
                                if (convertedValue > 0.1 && convertedValue < 5.0)
                                {
                                    if (width == 0)
                                        width = convertedValue;
                                    else if (height == 0)
                                        height = convertedValue;
                                }
                            }
                        }

                        if (width > 0 && height > 0)
                        {
                            schedule.Add(new OpeningSchedule
                            {
                                Model = model,
                                Width = width,
                                Height = height,
                                SillHeight = 0
                            });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // في حالة الخطأ، نرجع قائمة فارغة
            }

            return schedule;
        }

        // Regex للمطابقة مع أكواد الموديلات (مثل F1, F2, A1, A2)
        private static readonly System.Text.RegularExpressions.Regex ModelRx = new System.Text.RegularExpressions.Regex(@"^[A-Za-z]{1,2}\d{1,2}$");

        // دالة لتحويل الأرقام العربية إلى إنجليزية وتوحيد الفاصلة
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

        // دالة لقراءة الجدول RTL والعودة بالجدول + مكان عمود الموديلات
        public (List<OpeningSchedule> schedule, double tableX) ParseScheduleRtl(List<QuantityItem> items, double unitConversionFactor = 1.0)
        {
            var texts = items.Where(t => t.Description == "Text" && !string.IsNullOrWhiteSpace(t.BlockName)).ToList();
            var models = texts.Where(t => ModelRx.IsMatch(t.BlockName.Trim())).ToList();
            
            if (models.Count == 0) 
                return (new List<OpeningSchedule>(), 0);

            // عمود الجدول = أكبر مجموعة موديلات واقفة على نفس الـ X
            double tableX = models.GroupBy(m => Math.Round(m.X / 0.5) * 0.5)
                                  .OrderByDescending(g => g.Count()).First().Average(m => m.X);
            
            var rows = models.Where(m => Math.Abs(m.X - tableX) < 0.5).ToList();

            var result = new List<OpeningSchedule>();
            foreach (var r in rows)
            {
                var nums = new List<double>();
                foreach (var t in texts.Where(t => t.X < r.X - 0.2 && t.X > r.X - 4 && Math.Abs(t.Y - r.Y) <= 0.3)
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

                    result.Add(new OpeningSchedule 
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

        // الموديل بتاع الباب/الشباك = أقرب تاج نصي في المسقط
        public string FindNearestTag(QuantityItem block, List<QuantityItem> items, double tableX, double maxDist = 1.0)
        {
            return items.Where(t => t.Description == "Text" && ModelRx.IsMatch((t.BlockName ?? "").Trim())
                            && Math.Abs(t.X - tableX) > 1.0)  // استبعد نصوص الجدول
                .Select(t => (t, d: Math.Sqrt(Math.Pow(t.X - block.X, 2) + Math.Pow(t.Y - block.Y, 2))))
                .Where(x => x.d <= maxDist).OrderBy(x => x.d)
                .Select(x => x.t.BlockName.Trim()).FirstOrDefault();
        }

        public List<OpeningSchedule> ParseOpeningScheduleFromTable(List<QuantityItem> quantities, double unitConversionFactor = 1.0)
        {
            var schedule = new List<OpeningSchedule>();

            try
            {
                // البحث عن Tables في الكميات
                var tables = quantities.Where(q => q.Description == "Table").ToList();

                System.Diagnostics.Debug.WriteLine($"عدد الجداول المستخرجة: {tables.Count}");

                foreach (var table in tables)
                {
                    System.Diagnostics.Debug.WriteLine($"جدول: {table.BlockName}");
                    System.Diagnostics.Debug.WriteLine($"عدد الخلايا: {table.Attributes.Count}");

                    try
                    {
                        // تحليل الجدول لاستخراج بيانات الأبواب والشبابيك
                        var tableData = table.Attributes;

                        // جمع أرقام الصفوف الموجودة
                        var rows = tableData.Keys
                            .Where(k => k.StartsWith("Row") && k.Contains("_Col"))
                            .Select(k => int.Parse(k.Replace("Row", "").Split('_')[0]))
                            .Distinct()
                            .OrderBy(r => r)
                            .ToList();

                        // البحث عن عمود النموذج (يحتوي على "نموذج" أو "كود" أو "نوع" أو "model" أو "code" أو "type")
                        int modelCol = -1;
                        int widthCol = -1;
                        int heightCol = -1;

                        foreach (var row in rows)
                        {
                            foreach (var col in Enumerable.Range(0, 15)) // زيادة عدد الأعمدة المفحوصة
                            {
                                string key = $"Row{row}_Col{col}";
                                if (tableData.ContainsKey(key))
                                {
                                    string cellText = tableData[key].ToLower();
                                    if (modelCol == -1 && (cellText.Contains("نموذج") || cellText.Contains("كود") || cellText.Contains("نوع") || 
                                                          cellText.Contains("model") || cellText.Contains("code") || cellText.Contains("type")))
                                        modelCol = col;
                                    if (widthCol == -1 && (cellText.Contains("عرض") || cellText.Contains("width") || cellText.Contains("w")))
                                        widthCol = col;
                                    if (heightCol == -1 && (cellText.Contains("ارتفاع") || cellText.Contains("height") || cellText.Contains("h")))
                                        heightCol = col;
                                }
                            }
                        }

                        // إذا تم تحديد الأعمدة، استخرج البيانات
                        if (modelCol >= 0 && widthCol >= 0 && heightCol >= 0)
                        {
                            System.Diagnostics.Debug.WriteLine($"الأعمدة المحددة: نموذج={modelCol}, عرض={widthCol}, ارتفاع={heightCol}");

                            foreach (var row in rows)
                            {
                                try
                                {
                                    string modelKey = $"Row{row}_Col{modelCol}";
                                    string widthKey = $"Row{row}_Col{widthCol}";
                                    string heightKey = $"Row{row}_Col{heightCol}";

                                    if (tableData.ContainsKey(modelKey) && tableData.ContainsKey(widthKey) && tableData.ContainsKey(heightKey))
                                    {
                                        string model = tableData[modelKey];
                                        string widthStr = tableData[widthKey];
                                        string heightStr = tableData[heightKey];

                                        System.Diagnostics.Debug.WriteLine($"الصف {row}: نموذج={model}, عرض={widthStr}, ارتفاع={heightStr}");

                                        // تخطي الصفوف الفارغة أو الـ Header
                                        if (string.IsNullOrWhiteSpace(model) || 
                                            model.ToLower().Contains("نموذج") || model.ToLower().Contains("كود") || 
                                            model.ToLower().Contains("نوع") || model.ToLower().Contains("model") || 
                                            model.ToLower().Contains("code") || model.ToLower().Contains("type"))
                                            continue;

                                        // تحويل الأبعاد باستخدام TryParseNumber (يدعم الأرقام العربية)
                                        if (TryParseNumber(widthStr, out double width) && TryParseNumber(heightStr, out double height))
                                        {
                                            // تطبيق معامل التحويل للوحدات
                                            width *= unitConversionFactor;
                                            height *= unitConversionFactor;

                                            schedule.Add(new OpeningSchedule
                                            {
                                                Model = model,
                                                Width = width,
                                                Height = height,
                                                SillHeight = 0
                                            });
                                        }
                                    }
                                }
                                catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }
                            }
                        }
                        else
                        {
                            System.Diagnostics.Debug.WriteLine($"لم يتم تحديد الأعمدة: نموذج={modelCol}, عرض={widthCol}, ارتفاع={heightCol}");
                            System.Diagnostics.Debug.WriteLine($"الخلايا الموجودة: {string.Join(", ", tableData.Keys.Take(10))}");
                        }
                    }
                    catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }
                }
            }
            catch (Exception ex)
            {
                // في حالة الخطأ، نرجع الجدول الافتراضي
            }

            return schedule;
        }

        public List<OpeningSchedule> ParseOpeningScheduleFromDrawnTable(List<QuantityItem> quantities, double unitConversionFactor = 1.0)
        {
            var schedule = new List<OpeningSchedule>();

            try
            {
                // تجميع النصوص حسب الـ Y (للصفوف)
                var textByY = quantities
                    .Where(q => q.Description == "Text" && !string.IsNullOrWhiteSpace(q.BlockName))
                    .GroupBy(q => Math.Round(q.Y, 1))
                    .OrderBy(g => g.Key)
                    .ToList();

                // تحليل كل صف
                foreach (var row in textByY)
                {
                    var textsInRow = row.OrderBy(q => q.X).ToList();

                    // البحث عن نمط النموذج (ب، ش، D، W)
                    string model = textsInRow.FirstOrDefault(q =>
                        q.BlockName.Contains("ب") || q.BlockName.Contains("ش") ||
                        q.BlockName.Contains("D") || q.BlockName.Contains("W"))?.BlockName ?? "";

                    if (!string.IsNullOrWhiteSpace(model))
                    {
                        // البحث عن الأرقام المجاورة للعرض والارتفاع
                        double width = 0;
                        double height = 0;

                        foreach (var text in textsInRow)
                        {
                            if (double.TryParse(text.BlockName, out double value))
                            {
                                // تطبيق معامل التحويل للوحدات
                                double convertedValue = value * unitConversionFactor;
                                
                                // أبعاد معقولة (بعد التحويل للمتر)
                                if (convertedValue > 0.1 && convertedValue < 5.0)
                                {
                                    if (width == 0)
                                        width = convertedValue;
                                    else if (height == 0)
                                        height = convertedValue;
                                }
                            }
                        }

                        if (width > 0 && height > 0)
                        {
                            schedule.Add(new OpeningSchedule
                            {
                                Model = model,
                                Width = width,
                                Height = height,
                                SillHeight = 0
                            });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // في حالة الخطأ، نرجع الجدول الافتراضي
            }

            return schedule;
        }

        /// <summary>
        /// استخراج سمك الحائط من AutoCAD
        /// </summary>
        public double ExtractWallThickness(List<QuantityItem> quantities)
        {
            // محاولة استخراج سمك الحائط من Layer name
            var wallLayers = quantities
                .Where(q => q.Layer.Contains("WALL") || q.Layer.Contains("CLO"))
                .Select(q => q.Layer)
                .Distinct()
                .ToList();

            foreach (var layer in wallLayers)
            {
                // البحث عن سمك في اسم الـ Layer
                if (layer.Contains("12") || layer.Contains("0.12"))
                    return 0.12;
                if (layer.Contains("25") || layer.Contains("0.25"))
                    return 0.25;
                if (layer.Contains("10") || layer.Contains("0.10"))
                    return 0.10;
            }

            // إذا لم يتم العثور على سمك في الـ Layer
            // محاولة حسابه من المسافة بين الخطين المتوازيين
            var wallLines = quantities
                .Where(q => q.Layer == "WALL" && q.Description.Contains("الطول:"))
                .ToList();

            if (wallLines.Count >= 2)
            {
                // حساب المسافة بين أول خطين
                var line1 = wallLines[0];
                var line2 = wallLines[1];
                double distance = Math.Sqrt(Math.Pow(line2.X - line1.X, 2) + Math.Pow(line2.Y - line1.Y, 2));
                
                // إذا كانت المسافة بين 0.1 و 0.3، فهي سمك الحائط
                if (distance >= 0.10 && distance <= 0.30)
                    return distance;
            }

            // القيمة الافتراضية
            return 0.25;
        }

        public GeometryData ImportGeometryFromDWG(string dwgFilePath)
        {
            var geometry = new GeometryData();

            try
            {
                var acadType = Type.GetTypeFromProgID("AutoCAD.Application");
                if (acadType == null)
                {
                    throw new Exception("AutoCAD غير مثبت على الجهاز");
                }

                dynamic acad = CreateAutoCADApplication(acadType);

                try
                {
                    dynamic activeDoc = OpenAutoCADDocument(acad, dwgFilePath);

                    System.Threading.Thread.Sleep(3000);

                    dynamic modelSpace = activeDoc.ModelSpace;

                    foreach (dynamic entity in modelSpace)
                    {
                        try
                        {
                            // استخراج مساحات من Hatch
                            if (entity.ObjectName != null && entity.ObjectName.ToString().Contains("Hatch"))
                            {
                                try
                                {
                                    double area = entity.Area;
                                    string layer = entity.Layer?.ToString().ToLower() ?? "";

                                    if (layer.Contains("wall") || layer.Contains("جدار"))
                                    {
                                        geometry.WallArea += area;
                                    }
                                    else if (layer.Contains("floor") || layer.Contains("أرضية"))
                                    {
                                        geometry.FloorArea += area;
                                    }
                                    else if (layer.Contains("ceiling") || layer.Contains("سقف"))
                                    {
                                        geometry.CeilingArea += area;
                                    }
                                }
                                catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }
                            }
                            // استخراج مساحات من Polyline المغلقة
                            else if (entity.ObjectName != null && entity.ObjectName.ToString().Contains("Polyline"))
                            {
                                try
                                {
                                    bool isClosed = entity.Closed;
                                    if (isClosed)
                                    {
                                        double area = entity.Area;
                                        string layer = entity.Layer?.ToString().ToLower() ?? "";

                                        if (layer.Contains("wall") || layer.Contains("جدار"))
                                        {
                                            geometry.WallArea += area;
                                        }
                                        else if (layer.Contains("floor") || layer.Contains("أرضية"))
                                        {
                                            geometry.FloorArea += area;
                                        }
                                        else if (layer.Contains("ceiling") || layer.Contains("سقف"))
                                        {
                                            geometry.CeilingArea += area;
                                        }
                                    }
                                }
                                catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }
                            }
                            // استخراج الفتحات من Blocks
                            else if (entity.ObjectName != null && entity.ObjectName.ToString().Contains("BlockReference"))
                            {
                                try
                                {
                                    string blockName = entity.Name?.ToString().ToLower() ?? "";
                                    string layer = entity.Layer?.ToString().ToLower() ?? "";

                                    dynamic insertionPoint = entity.InsertionPoint;
                                    double x = insertionPoint[0];
                                    double y = insertionPoint[1];

                                    // محاولة استخراج الأبعاد من Attributes
                                    double width = 0;
                                    double height = 0;

                                    try
                                    {
                                        var attributes = entity.GetAttributes();
                                        foreach (dynamic attr in attributes)
                                        {
                                            string tag = attr.TagString?.ToString().ToLower() ?? "";
                                            string value = attr.TextString?.ToString() ?? "";

                                            if (tag.Contains("width") || tag.Contains("عرض"))
                                            {
                                                double.TryParse(value, out width);
                                            }
                                            else if (tag.Contains("height") || tag.Contains("ارتفاع"))
                                            {
                                                double.TryParse(value, out height);
                                            }
                                        }
                                    }
                                    catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }

                                    // تحديد نوع الفتحة من الاسم أو الطبقة
                                    string openingType = "";
                                    if (blockName.Contains("door") || blockName.Contains("باب") || layer.Contains("door") || layer.Contains("باب"))
                                    {
                                        openingType = "باب";
                                    }
                                    else if (blockName.Contains("window") || blockName.Contains("شباك") || layer.Contains("window") || layer.Contains("شباك"))
                                    {
                                        openingType = "شباك";
                                    }
                                    else if (blockName.Contains("column") || blockName.Contains("عمود") || layer.Contains("column") || layer.Contains("عمود"))
                                    {
                                        openingType = "عمود";
                                    }

                                    if (!string.IsNullOrEmpty(openingType))
                                    {
                                        geometry.Openings.Add(new OpeningGeometry
                                        {
                                            Type = openingType,
                                            Width = width,
                                            Height = height,
                                            X = x,
                                            Y = y
                                        });
                                    }
                                }
                                catch (Exception ex) { App.LogException(ex, "AutoCADParseError"); }
                            }
                        }
                        catch (Exception ex)
                        {
                            continue;
                        }
                    }

                    // حساب ارتفاع الجدار التقريبي من Block أو Line
                    if (geometry.WallArea > 0 && geometry.Openings.Count > 0)
                    {
                        // يمكن حساب الارتفاع من الفتحات إذا كانت معروفة
                        var openingsWithHeight = geometry.Openings.FindAll(o => o.Height > 0);
                        if (openingsWithHeight.Count > 0)
                        {
                            geometry.WallHeight = openingsWithHeight[0].Height;
                        }
                    }

                    SafeComCleanup(() => activeDoc.Close(false));
                }
                finally
                {
                    SafeComCleanup(() => acad.Quit());
                }
            }
            catch (COMException ex) when (IsAutoCADBusy(ex))
            {
                throw new Exception(AutoCADBusyGuidance, ex);
            }
            catch (COMException ex)
            {
                throw new Exception($"خطأ في الاتصال بـ AutoCAD: {ex.Message}", ex);
            }
            catch (Exception ex) when (ex.Message == AutoCADBusyGuidance)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new Exception($"خطأ في استيراد البيانات الهندسية: {ex.Message}", ex);
            }

            return geometry;
        }
    }
}
