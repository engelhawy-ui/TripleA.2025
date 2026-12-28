using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// جدول أسعار دائم (Price Book) لبنود حصر الكميات والمقايسات.
    /// كل بند يحتفظ بآخر سعر تم إدخاله وتاريخ تحديثه وسجل آخر 10 أسعار،
    /// فإذا لم يُحدَّث السعر يظل آخر سعر معروف مستخدماً تلقائياً.
    /// يُحفظ في LocalAppData\TripleA_UserData\price-book.json (المسار قابل للحقن للاختبار).
    /// خدمة نقية بلا واجهة — آمنة للاستخدام من أي Thread، والحفظ ذرّي (ملف مؤقت + إعادة تسمية).
    /// </summary>
    public class PriceBookService
    {
        /// <summary>مفاتيح ثابتة للبنود — استخدمها بدل النصوص الحرة حتى لا تتكسر الروابط.</summary>
        public static class Keys
        {
            public const string BrickUnit = "brick_unit";
            public const string CementBag = "cement_bag";
            public const string SandM3 = "sand_m3";
            public const string GravelM3 = "gravel_m3";
            public const string SteelKg = "steel_kg";
            public const string TileM2 = "tile_m2";
            public const string CeramicCarton = "ceramic_carton";
            public const string PaintLiter = "paint_liter";
            public const string PrimerLiter = "primer_liter";
            public const string PuttyBag = "putty_bag";
            public const string AdhesiveBag = "adhesive_bag";
            public const string GroutKg = "grout_kg";
            public const string ConcreteM3 = "concrete_m3";
            public const string PlainConcreteM3 = "plain_concrete_m3";
            public const string FormworkM2 = "formwork_m2";
            public const string ExcavationM3 = "excavation_m3";
            public const string BackfillM3 = "backfill_m3";
            public const string PlasterM2 = "plaster_m2";
            public const string PaintM2 = "paint_m2";
            public const string BrickworkM2Half = "brickwork_m2_half";
            public const string BrickworkM2Full = "brickwork_m2_full";
            public const string WhiteCementBag = "white_cement_bag";
            public const string GypsumBag = "gypsum_bag";
            public const string CementBrickUnit = "cement_brick_unit";
            public const string HollowBlockUnit = "hollow_block_unit";
            public const string MarbleM2 = "marble_m2";
            public const string GraniteM2 = "granite_m2";
            public const string TimberM3 = "timber_m3";
        }

        public class PriceHistoryEntry
        {
            public double Price { get; set; }
            public DateTime At { get; set; }
            /// <summary>مصدر هذا السعر كما كتبه المستخدم (اختياري).</summary>
            public string Source { get; set; } = "";
        }

        public class PriceBookItem
        {
            public string Key { get; set; } = "";
            public string NameAr { get; set; } = "";
            public string UnitAr { get; set; } = "";
            public double LastPrice { get; set; }
            /// <summary>مصدر السعر الحالي كما كتبه المستخدم (مورد/فاتورة/عرض…) — اختياري، لا يُخترع أبدًا.</summary>
            public string Source { get; set; } = "";
            /// <summary>تاريخ آخر تحديث فعلي من المستخدم (default = لم يُحدَّث بعد، السعر بذرة).</summary>
            public DateTime UpdatedAt { get; set; }
            /// <summary>true ما دام السعر قيمة ابتدائية/مبذورة لم يؤكدها المستخدم بعد.</summary>
            public bool IsSeed { get; set; } = true;
            /// <summary>آخر 10 أسعار (الأحدث أخيراً).</summary>
            public List<PriceHistoryEntry> History { get; set; } = new List<PriceHistoryEntry>();

            /// <summary>حالة السعر للعرض: بذرة ابتدائية أم آخر سعر مؤكد بتاريخه.</summary>
            public string StatusText => LastPrice <= 0
                ? "لم يُدخل سعر بعد"
                : IsSeed
                    ? "سعر غير مؤكد (من إعدادات سابقة)"
                    : $"آخر سعر بتاريخ {UpdatedAt:yyyy/MM/dd}";

            [JsonIgnore]
            public string UpdatedText => UpdatedAt == default
                ? "—" : UpdatedAt.ToString("yyyy/MM/dd");

            [JsonIgnore]
            public bool IsCustom =>
                Key.StartsWith("custom_", StringComparison.Ordinal);

            public PriceBookItem Clone() => new PriceBookItem
            {
                Key = Key,
                NameAr = NameAr,
                UnitAr = UnitAr,
                LastPrice = LastPrice,
                Source = Source ?? "",
                UpdatedAt = UpdatedAt,
                IsSeed = IsSeed,
                History = History.Select(h => new PriceHistoryEntry
                    { Price = h.Price, At = h.At, Source = h.Source ?? "" }).ToList()
            };
        }

        private class PriceBookFile
        {
            public int Version { get; set; } = 1;
            public List<PriceBookItem> Items { get; set; } = new List<PriceBookItem>();
        }

        private const int MaxHistory = 10;
        private const double Epsilon = 0.0001;

        private readonly object _lock = new object();
        private readonly string _path;
        private List<PriceBookItem> _items = new List<PriceBookItem>();

        public string FilePath => _path;

        /// <summary>المسار الافتراضي الوحيد لملف دفتر الأسعار.</summary>
        public static string DefaultFilePath => AppProfile.LocalPath("price-book.json");

        /// <param name="path">مسار price-book.json — null يعني المسار الافتراضي في LocalAppData.</param>
        /// <param name="seedFromQuantitySettings">
        /// عند غياب الملف أو تلفه: بذر الأسعار من quantity-settings.json المجاور إن وجد.
        /// </param>
        public PriceBookService(string? path = null, bool seedFromQuantitySettings = true)
        {
            _path = string.IsNullOrWhiteSpace(path) ? DefaultFilePath : path;
            Load(seedFromQuantitySettings);
        }

        // ============================================================
        // التحميل والحفظ
        // ============================================================

        /// <summary>إعادة قراءة الملف من القرص. ملف مفقود/تالف → قيم افتراضية بلا انهيار.</summary>
        public void Load(bool seedFromQuantitySettings = true)
        {
            lock (_lock)
            {
                List<PriceBookItem>? loaded = null;
                try
                {
                    if (File.Exists(_path))
                    {
                        string json = File.ReadAllText(_path);
                        // الصيغة الحالية {Version, Items} — ونقبل قائمة عارية احتياطاً
                        try
                        {
                            loaded = JsonSerializer.Deserialize<PriceBookFile>(json)?.Items;
                        }
                        catch
                        {
                            loaded = JsonSerializer.Deserialize<List<PriceBookItem>>(json);
                        }
                    }
                }
                catch
                {
                    loaded = null; // ملف تالف → ابدأ من الافتراضي
                }

                bool fresh = loaded == null || loaded.Count == 0;
                _items = fresh ? Defaults() : loaded!;

                // أكمل أي بنود افتراضية جديدة غير موجودة في ملف قديم، ونظّف السجل
                bool merged = false;
                foreach (var d in Defaults())
                {
                    if (!_items.Any(i => i.Key == d.Key))
                    {
                        _items.Add(d);
                        merged = true;
                    }
                }
                foreach (var item in _items)
                {
                    item.Key ??= "";
                    item.NameAr ??= item.Key;
                    item.UnitAr ??= "";
                    item.Source ??= "";
                    item.History ??= new List<PriceHistoryEntry>();
                    foreach (var h in item.History) h.Source ??= "";
                    if (item.History.Count > MaxHistory)
                        item.History = item.History.Skip(item.History.Count - MaxHistory).ToList();
                    // هجرة آمنة: البذور التقريبية القديمة التي لم يؤكدها
                    // المستخدم قط (بلا تاريخ ولا سجل وبنفس قيمة البذرة
                    // القديمة) تُصفَّر — لا سعر سوق مخترع يبقى معروضًا.
                    // أي سعر عدّله/أكّده المستخدم أو جاء من إعداداته
                    // بقيمة مختلفة لا يُمس.
                    if (item.IsSeed && item.UpdatedAt == default &&
                        item.History.Count == 0 &&
                        LegacySeedPrices.TryGetValue(item.Key, out double legacy) &&
                        Math.Abs(item.LastPrice - legacy) <= Epsilon)
                    {
                        item.LastPrice = 0;
                        item.Source = "";
                        merged = true;
                    }
                }

                bool seeded = false;
                if (fresh && seedFromQuantitySettings)
                {
                    seeded = SeedDefaultsLocked(null);
                    // ترحيل جدول الأسعار القديم price-list.json إن وجد (مفاتيح brick/aggregate_m3)
                    seeded |= SeedFromLegacyPriceListLocked();
                }

                if (fresh || merged || seeded)
                    SaveLocked();
            }
        }

        /// <summary>حفظ ذرّي: كتابة ملف مؤقت بجوار الهدف ثم إعادة تسمية فوقه.</summary>
        public bool Save()
        {
            lock (_lock) return SaveLocked();
        }

        private bool SaveLocked()
        {
            string? tempPath = null;
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(_path))!;
                Directory.CreateDirectory(dir);
                tempPath = Path.Combine(dir,
                    "." + Path.GetFileName(_path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
                var file = new PriceBookFile { Version = 1, Items = _items };
                File.WriteAllText(tempPath, JsonSerializer.Serialize(file,
                    new JsonSerializerOptions { WriteIndented = true }));
                File.Move(tempPath, _path, overwrite: true);
                tempPath = null;
                return true;
            }
            catch
            {
                return false; // الحفظ لا يعطّل العمل أبداً
            }
            finally
            {
                try { if (tempPath != null && File.Exists(tempPath)) File.Delete(tempPath); }
                catch { /* تجاهل */ }
            }
        }

        // ============================================================
        // القراءة والتحديث
        // ============================================================

        /// <summary>كل البنود (نسخ — تعديلها لا يؤثر على الخدمة).</summary>
        public IReadOnlyList<PriceBookItem> GetAll()
        {
            lock (_lock) return _items.Select(i => i.Clone()).ToList();
        }

        public PriceBookItem? GetItem(string key)
        {
            lock (_lock)
                return _items.FirstOrDefault(i => i.Key == key)?.Clone();
        }

        /// <summary>آخر سعر معروف للبند، أو fallback إن لم يوجد البند.</summary>
        public double GetPrice(string key, double fallback = 0)
        {
            lock (_lock)
                return _items.FirstOrDefault(i => i.Key == key)?.LastPrice ?? fallback;
        }

        /// <summary>
        /// تحديث سعر بند: يصبح «آخر سعر» مع التاريخ ويُضاف للسجل ويُحفظ فوراً.
        /// لا شيء يتغير (لا تاريخ ولا سجل) إن كان السعر نفسه. يرجع true إن تغيّر فعلاً.
        /// بند غير موجود يُنشأ بالاسم/الوحدة الممررة.
        /// </summary>
        public bool SetPrice(string key, double price, string? nameAr = null, string? unitAr = null,
            string? source = null)
        {
            // تحديث الدفتر تعديل بيانات: مستخدم مسجل بلا صلاحية
            // تعديل (العارض) لا يغيّره من أي شاشة؛ غياب الجلسة
            // (تهيئة/اختبارات) يمر كنمط PermissionService الخدمي.
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Edit)
                || !RecordGateAllows(RecordAction.Edit, key))
                return false;
            if (string.IsNullOrWhiteSpace(key) || double.IsNaN(price) ||
                double.IsInfinity(price) || price < 0)
                return false;

            lock (_lock)
            {
                var item = _items.FirstOrDefault(i => i.Key == key);
                if (item == null)
                {
                    item = new PriceBookItem
                    {
                        Key = key,
                        NameAr = nameAr ?? key,
                        UnitAr = unitAr ?? "",
                        LastPrice = price,
                        Source = (source ?? "").Trim(),
                        UpdatedAt = DateTime.Now,
                        IsSeed = false
                    };
                    item.History.Add(new PriceHistoryEntry
                        { Price = price, At = item.UpdatedAt, Source = item.Source });
                    _items.Add(item);
                    SaveLocked();
                    return true;
                }

                bool metadataChanged = false;
                if (!string.IsNullOrWhiteSpace(nameAr) && item.NameAr != nameAr.Trim())
                { item.NameAr = nameAr.Trim(); metadataChanged = true; }
                if (!string.IsNullOrWhiteSpace(unitAr) && item.UnitAr != unitAr.Trim())
                { item.UnitAr = unitAr.Trim(); metadataChanged = true; }
                if (source != null && item.Source != source.Trim())
                { item.Source = source.Trim(); metadataChanged = true; }

                if (Math.Abs(item.LastPrice - price) <= Epsilon && !item.IsSeed)
                {
                    // نفس السعر — لا تاريخ جديد ولا سجل، لكن تعديل
                    // الاسم/الوحدة/المصدر وحده يُحفظ.
                    if (metadataChanged) SaveLocked();
                    return metadataChanged;
                }

                item.LastPrice = price;
                item.UpdatedAt = DateTime.Now;
                item.IsSeed = false;
                item.History.Add(new PriceHistoryEntry
                    { Price = price, At = item.UpdatedAt, Source = item.Source });
                if (item.History.Count > MaxHistory)
                    item.History = item.History.Skip(item.History.Count - MaxHistory).ToList();
                SaveLocked();
                return true;
            }
        }

        /// <summary>
        /// تعديل كامل لبند من صفحة أسعار الخامات: الاسم والوحدة والسعر
        /// والمصدر الاختياري وتاريخ التحديث (null = الآن عند وجود سعر).
        /// سعر صفر يعني «لا سعر مدخل بعد»: يُصفَّر التاريخ ويبقى السجل
        /// التاريخي كما هو. تاريخ مستقبلي أو اسم/وحدة فارغان = رفض بلا تغيير.
        /// </summary>
        public bool UpdateItem(string key, string nameAr, string unitAr,
            double price, string? source, DateTime? updatedAt = null)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Edit)
                || !RecordGateAllows(RecordAction.Edit, key))
                return false;
            if (string.IsNullOrWhiteSpace(key) ||
                string.IsNullOrWhiteSpace(nameAr) ||
                string.IsNullOrWhiteSpace(unitAr) ||
                double.IsNaN(price) || double.IsInfinity(price) || price < 0)
                return false;
            DateTime when = updatedAt ?? DateTime.Now;
            if (price > 0 && when.Date > DateTime.Today) return false;

            lock (_lock)
            {
                var item = _items.FirstOrDefault(i => i.Key == key);
                if (item == null) return false;
                bool priceChanged = Math.Abs(item.LastPrice - price) > Epsilon
                    || (price > 0 && item.IsSeed);
                item.NameAr = nameAr.Trim();
                item.UnitAr = unitAr.Trim();
                item.Source = (source ?? "").Trim();
                item.LastPrice = price;
                if (price <= 0)
                {
                    item.IsSeed = true;
                    item.UpdatedAt = default;
                }
                else
                {
                    item.IsSeed = false;
                    item.UpdatedAt = when;
                    if (priceChanged)
                    {
                        item.History.Add(new PriceHistoryEntry
                            { Price = price, At = when, Source = item.Source });
                        if (item.History.Count > MaxHistory)
                            item.History = item.History
                                .Skip(item.History.Count - MaxHistory).ToList();
                    }
                }
                return SaveLocked();
            }
        }

        /// <summary>
        /// إضافة خامة مخصصة بمفتاح custom_ ثابت. يرجع البند المنشأ أو
        /// null عند الرفض (صلاحية/بيانات ناقصة/اسم ووحدة مكرران).
        /// </summary>
        public PriceBookItem? AddCustomItem(string nameAr, string unitAr,
            double price, string? source, DateTime? updatedAt = null)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Edit)
                || !RecordGateAllows(RecordAction.Create, nameAr))
                return null;
            if (string.IsNullOrWhiteSpace(nameAr) ||
                string.IsNullOrWhiteSpace(unitAr) ||
                double.IsNaN(price) || double.IsInfinity(price) || price < 0)
                return null;
            DateTime when = updatedAt ?? DateTime.Now;
            if (price > 0 && when.Date > DateTime.Today) return null;
            lock (_lock)
            {
                string name = nameAr.Trim(), unit = unitAr.Trim();
                if (_items.Any(i => string.Equals(i.NameAr.Trim(), name,
                        StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(i.UnitAr.Trim(), unit,
                        StringComparison.OrdinalIgnoreCase)))
                    return null;
                var item = new PriceBookItem
                {
                    Key = "custom_" + Guid.NewGuid().ToString("N"),
                    NameAr = name,
                    UnitAr = unit,
                    LastPrice = price,
                    Source = (source ?? "").Trim(),
                    IsSeed = price <= 0,
                    UpdatedAt = price > 0 ? when : default
                };
                if (price > 0)
                    item.History.Add(new PriceHistoryEntry
                        { Price = price, At = when, Source = item.Source });
                _items.Add(item);
                if (!SaveLocked()) { _items.Remove(item); return null; }
                return item.Clone();
            }
        }

        /// <summary>
        /// حذف خامة مخصصة فقط؛ البنود الأساسية لا تُحذف (تُصفَّر أسعارها
        /// إن لم تُستخدم) حتى لا تعود عند الدمج مع الافتراضيات.
        /// </summary>
        public bool DeleteCustomItem(string key)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Edit)
                || !RecordGateAllows(RecordAction.Delete, key,
                    AppPermission.Edit))
                return false;
            lock (_lock)
            {
                var item = _items.FirstOrDefault(i => i.Key == key);
                if (item == null || !item.IsCustom) return false;
                _items.Remove(item);
                if (!SaveLocked()) { _items.Add(item); return false; }
                return true;
            }
        }

        // ============================================================
        // البذر من إعدادات الحاسبات القديمة
        // ============================================================

        /// <summary>
        /// بذر الأسعار من quantity-settings.json (قاموس اسم خانة → نص) إن وجد،
        /// فقط للبنود التي ما زالت بذرة (لم يحدّثها المستخدم) حتى لا نكتب فوق سعر أحدث.
        /// المسار null يعني quantity-settings.json بجوار ملف جدول الأسعار.
        /// يرجع true إن تغيّر أي سعر.
        /// </summary>
        // خطة 4 مهمة 39: بند السعر سجل مديول الإعدادات
        // (أسعار الخامات) بسياسة السجل؛ عقد الرفض القائم
        // false/null يبقى كما هو بلا استثناء جديد.
        private static bool RecordGateAllows(
            RecordAction action, string? recordId,
            AppPermission permission = AppPermission.Edit)
        {
            try
            {
                RecordAccessGate.RequireForRoute(
                    null, ShellRoutes.MaterialPrices, "price-book",
                    recordId ?? string.Empty, action, permission);
                return true;
            }
            catch (RecordAccessDeniedException)
            {
                return false;
            }
        }

        private bool SeedDefaultsLocked(string? quantitySettingsPath)
        {
            try
            {
                string path = quantitySettingsPath ?? Path.Combine(
                    Path.GetDirectoryName(Path.GetFullPath(_path))!, "quantity-settings.json");
                if (!File.Exists(path)) return false;

                var values = JsonSerializer.Deserialize<Dictionary<string, string>>(
                    File.ReadAllText(path));
                if (values == null) return false;

                // أسماء خانات الأسعار في صفحة الحاسبات → مفاتيح جدول الأسعار
                var map = new Dictionary<string, string>
                {
                    ["txtPriceBrick"] = Keys.BrickUnit,
                    ["txtPriceBrickCement"] = Keys.CementBag,
                    ["txtPricePlasterCement"] = Keys.CementBag,
                    ["txtPriceConcreteCement"] = Keys.CementBag,
                    ["txtPriceBrickSand"] = Keys.SandM3,
                    ["txtPricePlasterSand"] = Keys.SandM3,
                    ["txtPriceConcreteSand"] = Keys.SandM3,
                    ["txtPriceConcreteAggregate"] = Keys.GravelM3,
                    ["txtPriceConcreteSteel"] = Keys.SteelKg,
                    ["txtPriceCeramicCarton"] = Keys.CeramicCarton,
                    ["txtPriceCeramicAdhesive"] = Keys.AdhesiveBag,
                    ["txtPriceCeramicGrout"] = Keys.GroutKg,
                    ["txtPricePaintPutty"] = Keys.PuttyBag,
                    ["txtPricePaintPrimer"] = Keys.PrimerLiter,
                    ["txtPricePaintPaint"] = Keys.PaintLiter,
                };

                bool changed = false;
                foreach (var kv in map)
                {
                    if (!values.TryGetValue(kv.Key, out var text)) continue;
                    if (!double.TryParse((text ?? "").Trim().Replace(',', '.'),
                            NumberStyles.Any, CultureInfo.InvariantCulture, out double price)
                        || price <= 0) continue;
                    var item = _items.FirstOrDefault(i => i.Key == kv.Value);
                    if (item != null && item.IsSeed &&
                        Math.Abs(item.LastPrice - price) > Epsilon)
                    {
                        item.LastPrice = price; // يظل بذرة — لم يؤكده المستخدم في الجدول بعد
                        if (string.IsNullOrWhiteSpace(item.Source))
                            item.Source = "من إعدادات الحاسبات السابقة (غير مؤكد)";
                        changed = true;
                    }
                }
                return changed;
            }
            catch
            {
                return false; // البذر اختياري
            }
        }

        /// <summary>
        /// ترحيل price-list.json القديم (PriceListService المحذوفة) إلى جدول الأسعار:
        /// brick→brick_unit وaggregate_m3→gravel_m3 وباقي المفاتيح كما هي.
        /// سعر له تاريخ تحديث يُرحَّل كآخر سعر مؤكد مع سجل، وبلا تاريخ يبقى بذرة.
        /// لا يكتب فوق سعر أكّده المستخدم في الجدول الجديد.
        /// </summary>
        private bool SeedFromLegacyPriceListLocked()
        {
            try
            {
                string path = Path.Combine(
                    Path.GetDirectoryName(Path.GetFullPath(_path))!, "price-list.json");
                if (!File.Exists(path)) return false;
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return false;
                var keyMap = new Dictionary<string, string>
                {
                    ["brick"] = Keys.BrickUnit,
                    ["aggregate_m3"] = Keys.GravelM3,
                };
                bool changed = false;
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    if (!el.TryGetProperty("Key", out var kEl) ||
                        !el.TryGetProperty("Price", out var pEl) ||
                        !pEl.TryGetDouble(out double price) || price <= 0) continue;
                    string key = kEl.GetString() ?? "";
                    if (keyMap.TryGetValue(key, out var mapped)) key = mapped;
                    var item = _items.FirstOrDefault(i => i.Key == key);
                    if (item == null || !item.IsSeed) continue;
                    DateTime updated = default;
                    if (el.TryGetProperty("Updated", out var uEl) &&
                        uEl.TryGetDateTime(out var dt)) updated = dt;
                    if (Math.Abs(item.LastPrice - price) > Epsilon)
                    { item.LastPrice = price; changed = true; }
                    if (updated != default)
                    {
                        item.UpdatedAt = updated;
                        item.IsSeed = false;
                        if (string.IsNullOrWhiteSpace(item.Source))
                            item.Source = "من جدول الأسعار القديم";
                        item.History.Add(new PriceHistoryEntry
                            { Price = price, At = updated, Source = item.Source });
                        changed = true;
                    }
                }
                return changed;
            }
            catch { return false; }
        }

        // ============================================================
        // القيم الابتدائية: أسماء ووحدات بلا أسعار مخترعة
        // ============================================================

        public static List<PriceBookItem> Defaults() => new List<PriceBookItem>
        {
            // أسماء ووحدات فقط — السعر صفر/فارغ حتى يدخله المستخدم
            // بمصدره وتاريخه؛ لا أسعار سوق مخترعة في البذور.
            Seed(Keys.SteelKg,          "حديد تسليح",                  "كجم"),
            Seed(Keys.CementBag,        "أسمنت",                       "شيكارة"),
            Seed(Keys.SandM3,           "رمل",                         "م³"),
            Seed(Keys.GravelM3,         "زلط/سن",                      "م³"),
            Seed(Keys.BrickUnit,        "طوب أحمر",                    "طوبة"),
            Seed(Keys.CementBrickUnit,  "طوب أسمنتي",                  "طوبة"),
            Seed(Keys.HollowBlockUnit,  "بلوك أسمنتي مفرغ",            "بلوكة"),
            Seed(Keys.WhiteCementBag,   "أسمنت أبيض",                  "شيكارة"),
            Seed(Keys.GypsumBag,        "جبس",                         "شيكارة"),
            Seed(Keys.ConcreteM3,       "خرسانة مسلحة (مواد)",         "م³"),
            Seed(Keys.PlainConcreteM3,  "خرسانة عادية (مواد)",         "م³"),
            Seed(Keys.FormworkM2,       "شدات خشبية",                  "م²"),
            Seed(Keys.TimberM3,         "خشب",                         "م³"),
            Seed(Keys.TileM2,           "سيراميك/بورسلين (توريد)",     "م²"),
            Seed(Keys.CeramicCarton,    "سيراميك/بورسلين",             "كرتونة"),
            Seed(Keys.MarbleM2,         "رخام (توريد)",                "م²"),
            Seed(Keys.GraniteM2,        "جرانيت (توريد)",              "م²"),
            Seed(Keys.PaintLiter,       "دهان تشطيب",                  "لتر"),
            Seed(Keys.PrimerLiter,      "برايمر/سيلر",                 "لتر"),
            Seed(Keys.PuttyBag,         "معجون حوائط",                 "شيكارة"),
            Seed(Keys.AdhesiveBag,      "لاصق سيراميك",                "شيكارة"),
            Seed(Keys.GroutKg,          "فواصل (جروت)",                "كجم"),
            Seed(Keys.ExcavationM3,     "حفر",                         "م³"),
            Seed(Keys.BackfillM3,       "ردم",                         "م³"),
            Seed(Keys.PlasterM2,        "محارة (مواد ومصنعية)",        "م²"),
            Seed(Keys.PaintM2,          "دهانات (مواد ومصنعية)",       "م²"),
            Seed(Keys.BrickworkM2Half,  "مباني نصف طوبة (مواد ومصنعية)", "م²"),
            Seed(Keys.BrickworkM2Full,  "مباني طوبة (مواد ومصنعية)",   "م²"),
        };

        /// <summary>
        /// قيم البذور التقريبية القديمة — للتعرف عليها وتصفيرها فقط إن
        /// لم يؤكدها المستخدم قط؛ لا تُعرض ولا تُستخدم سعرًا أبدًا.
        /// </summary>
        private static readonly Dictionary<string, double> LegacySeedPrices =
            new Dictionary<string, double>
            {
                [Keys.BrickUnit] = 3, [Keys.CementBag] = 220,
                [Keys.SandM3] = 300, [Keys.GravelM3] = 450,
                [Keys.SteelKg] = 45, [Keys.TileM2] = 300,
                [Keys.CeramicCarton] = 450, [Keys.PaintLiter] = 140,
                [Keys.PrimerLiter] = 90, [Keys.PuttyBag] = 160,
                [Keys.AdhesiveBag] = 180, [Keys.GroutKg] = 25,
                [Keys.ConcreteM3] = 4500, [Keys.PlainConcreteM3] = 2800,
                [Keys.FormworkM2] = 350, [Keys.ExcavationM3] = 120,
                [Keys.BackfillM3] = 80, [Keys.PlasterM2] = 180,
                [Keys.PaintM2] = 150, [Keys.BrickworkM2Half] = 450,
                [Keys.BrickworkM2Full] = 750,
            };

        private static PriceBookItem Seed(string key, string nameAr, string unitAr) =>
            new PriceBookItem
            {
                Key = key,
                NameAr = nameAr,
                UnitAr = unitAr,
                LastPrice = 0,
                Source = "",
                UpdatedAt = default,
                IsSeed = true
            };
    }
}
