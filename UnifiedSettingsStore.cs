using System.IO;
using System.Reflection;
using System.Text.Json;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// ملف إعدادات موجود لكنه تالف (JSON غير صالح/فارغ/null).
    /// رسالته عربية وتسمي مسار الملف صراحة؛ بدء التشغيل يوقف
    /// البرنامج بها بدل فتح قاعدة افتراضية فارغة بإعدادات افتراضية.
    /// </summary>
    public sealed class CorruptSettingsException : InvalidOperationException
    {
        public string SettingsFilePath { get; }

        public CorruptSettingsException(string settingsFilePath, string detail)
            : base("ملف الإعدادات تالف، وتوقف البرنامج حتى لا يفتح قاعدة افتراضية فارغة:\n" +
                   settingsFilePath + "\n\n" + detail +
                   "\nلم يُستبدل الملف ولم تُستخدم إعدادات افتراضية. " +
                   "استعد الملف من نسخة احتياطية أو أصلحه، أو أعد تسميته يدويًا " +
                   "إن أردت إعادة البناء من الإعدادات القديمة، ثم شغّل البرنامج من جديد.")
            => SettingsFilePath = settingsFilePath;
    }

    /// <summary>
    /// مصدر الإعدادات الوحيد في البرنامج.
    ///
    /// الملف المعتمد (canonical) هو الذي تكتبه الواجهة منذ زمن:
    ///   %AppData%\SimpleAccountingAppNew\appsettings.json
    /// والملف القديم:
    ///   %AppData%\SimpleAccountingApp\settings.json
    /// كان يُقرأ من النسخ اليومية ومزامنة Drive وبدء التشغيل دون أن يكتبه أي
    /// كود، فكانت تلك المسارات تعمل بقيم افتراضية لا بقيم الواجهة.
    ///
    /// قاعدة الترحيل (موثقة ومتعمدة):
    /// 1) أي خاصية موجودة صراحة في الملف المعتمد تفوز دائمًا، حتى لو كانت
    ///    قيمتها افتراضية الشكل (مثل AutoBackup=false أو true) — الحضور في
    ///    الملف هو الدليل على اختيار المستخدم، لا شكل القيمة.
    /// 2) أي خاصية غائبة من المعتمد وموجودة في القديم تُرحَّل منه، فلا يضيع
    ///    أي إعداد قديم.
    /// 3) إن غاب المعتمد كليًا ووُجد القديم، يُبنى المعتمد من القديم.
    /// 4) الملف القديم لا يُكتب أبدًا بعد اليوم (قراءة ترحيل فقط)، ويُترك
    ///    مكانه كنسخة أمان؛ الكتابة الوحيدة على المعتمد وبشكل ذري.
    /// 5) ملف معتمد تالف: توقف صريح يسمي مسار الملف، ولو وُجد قديم
    ///    سليم — القديم قد يكون بائتًا (مسار قاعدة قديم/افتراضي)،
    ///    فإعادة البناء منه صامتًا قد تفتح قاعدة فارغة تبدو كأن
    ///    البيانات ضاعت وتكتب فوق الملف التالف القابل للإصلاح.
    ///    لا يُستبدل شيء؛ إصلاح الملف أو إعادة تسميته يدويًا قرار
    ///    صريح من المستخدم، وبعده يُرحَّل القديم عند التشغيل التالي.
    /// 6) قديم تالف مع معتمد سليم: المعتمد وحده الحكم ويُتجاهل
    ///    القديم (لا يُكتب أبدًا). قديم تالف بلا معتمد: توقف صريح.
    /// </summary>
    public static class UnifiedSettingsStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public static string CanonicalPath => AppProfile.RoamingPath("SimpleAccountingAppNew", "appsettings.json");

        public static string LegacyPath => AppProfile.RoamingPath("SimpleAccountingApp", "settings.json");

        /// <summary>
        /// رسالة بوابة بدء التشغيل عند فشل تحميل الإعدادات:
        /// التلف رسالته العربية المصممة كما هي (تسمي الملف
        /// وطريق الإصلاح)، وغيره رسالة عربية تسمي الملف
        /// المعتمد وما يُفحص — لا نص استثناء خام بلغة
        /// النظام وتفاصيله الداخلية يصل للمستخدم، والتفصيل
        /// الكامل في سجل البرنامج حيث سجّله المستدعي.
        /// </summary>
        public static string BuildLoadErrorMessage(Exception ex)
        {
            if (ex is CorruptSettingsException)
                return ex.Message;
            return "تعذر تحميل إعدادات البرنامج، وتوقف بدء التشغيل "
                + "حتى لا يعمل بقيم افتراضية تفتح قاعدة غير "
                + "قاعدة المكتب:\n" + CanonicalPath
                + "\nتحقق أن الملف موجود وغير مقفول ببرنامج آخر، "
                + "وأن لك صلاحية قراءته والكتابة في مجلده، ثم "
                + "شغّل البرنامج من جديد. تفاصيل الخطأ مسجلة "
                + "في سجل البرنامج.";
        }

        /// <summary>تحميل من المسارين الافتراضيين مع ترحيل عند الحاجة.</summary>
        public static AppSettings Load() => LoadFrom(CanonicalPath, LegacyPath);

        /// <summary>
        /// تحميل من مسارين محددين (قابل للاختبار). إن حدث ترحيل يُحفظ
        /// الملف المعتمد فورًا حتى لا يتكرر الترحيل ولا تعود القراءة للقديم.
        /// </summary>
        public static AppSettings LoadFrom(string canonicalPath, string legacyPath)
        {
            string? canonicalJson = ReadIfExists(canonicalPath);
            string? legacyJson = ReadIfExists(legacyPath);

            AppSettings settings = Merge(canonicalJson, legacyJson, out bool migrated,
                canonicalPath, legacyPath);

            if (migrated || canonicalJson == null)
            {
                SaveTo(settings, canonicalPath);
            }

            return SanitizeForProfile(settings);
        }

        internal static AppSettings SanitizeForProfile(AppSettings settings)
        {
            if (!AppProfile.IsTrial) return settings;
            string root = AppProfile.LocalRoot;
            bool Inside(string? path) => !string.IsNullOrWhiteSpace(path)
                && DataMigration.IsPathInside(path, root);
            settings.CompanyName = "مكتب تجريبي وهمي";
            // مكان قاعدة البيانات وحده لا يُربط بجذر التجربة:
            // أول تثبيت يسأل المستخدم أين يضعها حتى في البرتابل،
            // واختياره المحلي المطلق يُحترم كما هو ويعمل به
            // البرنامج كله. غير الصالح (نسبي/شبكة/بلا .db) يرجع
            // لافتراضي جذر التجربة. باقي مسارات التجربة أدناه
            // تبقى معزولة داخل الجذر كما هي.
            string defaultDatabasePath = AppProfile.DefaultDatabasePath;
            settings.DatabasePath = IsUsableChosenDatabasePath(settings.DatabasePath)
                ? settings.DatabasePath.Trim() : defaultDatabasePath;
            // خانة السماح قرار المستخدم كما في النسخة الحقيقية:
            // إطفاؤها يرجع بالحي للافتراضي، ولا تُفرض مفعّلة
            settings.AllowCustomDatabasePath =
                settings.AllowCustomDatabasePath
                && !string.Equals(Path.GetFullPath(settings.DatabasePath),
                    Path.GetFullPath(defaultDatabasePath),
                    StringComparison.OrdinalIgnoreCase);
            settings.ClientFilesSavePath = Inside(settings.ClientFilesSavePath)
                ? settings.ClientFilesSavePath : Path.Combine(root, "ClientFiles");
            settings.ContractsPath = Inside(settings.ContractsPath)
                ? settings.ContractsPath : Path.Combine(root, "Contracts");
            settings.BackupPath = Inside(settings.BackupPath)
                ? settings.BackupPath : Path.Combine(root, "Backup");
            settings.FullBackupDestinationPath = Inside(settings.FullBackupDestinationPath)
                ? settings.FullBackupDestinationPath : string.Empty;
            settings.AutoBackup = false;
            settings.FullBackupScheduleEnabled = false;
            settings.BackupEncryptionEnabled = false;
            if (!Inside(settings.LogoPath)) settings.LogoPath = string.Empty;
            if (!Inside(settings.CompanyLogo)) settings.CompanyLogo = string.Empty;
            foreach (var prop in typeof(AppSettings).GetProperties())
                if ((prop.Name.StartsWith("ExcelFile") || prop.Name.StartsWith("WordFile"))
                    && prop.PropertyType == typeof(string)
                    && !Inside(prop.GetValue(settings) as string))
                    prop.SetValue(settings, string.Empty);
            return settings;
        }

        /// <summary>مسار قاعدة مختار صالح للاحترام كما هو: محلي مطلق ينتهي بـ .db، لا شبكة.</summary>
        internal static bool IsUsableChosenDatabasePath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;
            string trimmed = path.Trim();
            if (trimmed.StartsWith(@"\\", StringComparison.Ordinal)
                || trimmed.StartsWith("//", StringComparison.Ordinal)
                || !Path.IsPathRooted(trimmed)
                || !Path.GetExtension(trimmed)
                    .Equals(".db", StringComparison.OrdinalIgnoreCase))
                return false;
            try { _ = Path.GetFullPath(trimmed); return true; }
            catch { return false; }
        }

        /// <summary>
        /// دمج نصَّي JSON بحسب قاعدة الترحيل أعلاه دون لمس القرص.
        /// migrated=true إن أُخذت أي قيمة من القديم أو غاب المعتمد.
        /// </summary>
        public static AppSettings Merge(string? canonicalJson, string? legacyJson, out bool migrated,
            string? canonicalPath = null, string? legacyPath = null)
        {
            migrated = false;

            AppSettings? canonical = TryDeserialize(canonicalJson, out bool canonicalCorrupt);
            AppSettings? legacy = TryDeserialize(legacyJson, out bool legacyCorrupt);

            if (canonicalCorrupt)
            {
                // توقف صريح ولو كان القديم سليمًا (قاعدة 5 أعلاه)
                throw new CorruptSettingsException(
                    canonicalPath ?? "appsettings.json",
                    legacy != null
                        ? "توجد إعدادات قديمة سليمة لكنها لم تُستخدم تلقائيًا لأنها قد تكون بائتة."
                        : "ولا توجد إعدادات قديمة سليمة للترحيل منها.");
            }

            if (canonical == null && legacy == null)
            {
                if (legacyCorrupt)
                {
                    throw new CorruptSettingsException(
                        legacyPath ?? "settings.json",
                        "هذا هو ملف الإعدادات القديم، ولا يوجد ملف معتمد سليم.");
                }

                migrated = true; // لا ملف أصلًا: سيُنشأ المعتمد بالقيم الافتراضية
                // تثبيت جديد كليًا (لا معتمد ولا قديم): تشفير
                // النسخ مفعَّل افتراضيًا من أول يوم. لا كلمة سر
                // محفوظة بعد، فأول نسخة/مزامنة تتوقف برسالة
                // صريحة تطلب تعيينها من صفحة النسخ الاحتياطي —
                // فشل مغلق، لا نسخة صريحة صامتة. من لا يريده
                // يعطّله من هناك بقرار صريح. ملف إعدادات قائم
                // (ولو غاب منه الحقل) لا يمسّه هذا: يبقى على
                // قيمة الخاصية الافتراضية false كما كان.
                var fresh = new AppSettings
                {
                    BackupEncryptionEnabled = true,
                };
                return NormalizeNullStrings(fresh);
            }

            if (canonical == null)
            {
                // المعتمد غائب (لا تالف) والقديم سليم: القديم يفوز كليًا
                migrated = true;
                AppSettings fromLegacy = legacy!;
                ApplyAliases(fromLegacy, legacyJson, canonicalJson: null);
                return NormalizeNullStrings(fromLegacy);
            }

            if (legacy == null)
            {
                return NormalizeNullStrings(canonical);
            }

            // الاثنان موجودان: الحاضر في المعتمد يفوز، والغائب يُرحَّل من القديم
            HashSet<string> canonicalProps = PresentProperties(canonicalJson);
            HashSet<string> legacyProps = PresentProperties(legacyJson);

            foreach (PropertyInfo prop in typeof(AppSettings).GetProperties(
                         BindingFlags.Public | BindingFlags.Instance))
            {
                if (!prop.CanRead || !prop.CanWrite)
                    continue;
                if (canonicalProps.Contains(prop.Name))
                    continue;
                if (!legacyProps.Contains(prop.Name))
                    continue;

                prop.SetValue(canonical, prop.GetValue(legacy));
                migrated = true;
            }

            if (ApplyAliases(canonical, legacyJson, canonicalJson))
                migrated = true;

            return NormalizeNullStrings(canonical);
        }

        /// <summary>
        /// حقل نصي قيمته null صراحة في JSON يتجاوز مهيئ الخاصية
        /// فيصل null إلى مسار بدء التشغيل (DatabasePath.Replace
        /// مثلًا) فيرمي NullReference على بيئة تبدو سليمة.
        /// التطبيع يعيد كل نص null إلى قيمته الافتراضية من
        /// AppSettings جديد، دون لمس أي قيمة حاضرة فعلًا.
        /// </summary>
        internal static AppSettings NormalizeNullStrings(AppSettings settings)
        {
            var defaults = new AppSettings();
            foreach (PropertyInfo prop in typeof(AppSettings).GetProperties(
                         BindingFlags.Public | BindingFlags.Instance))
            {
                if (prop.PropertyType != typeof(string)
                    || !prop.CanRead || !prop.CanWrite)
                    continue;
                if (prop.GetValue(settings) == null)
                    prop.SetValue(settings, prop.GetValue(defaults) ?? string.Empty);
            }
            return settings;
        }

        /// <summary>
        /// حفظ ذري في الملف المعتمد فقط (مؤقت ثم نقل فوقه)، مع
        /// حدث جهاز عند تغير إعداد حساس فعلًا (بند 6): وجهات
        /// النسخ/التشفير/المسارات/بيانات المكتب. حفظ تاريخ آخر
        /// نسخة/تجربة وحالة النافذة لا يصنع حدثًا.
        /// </summary>
        public static void Save(AppSettings settings)
        {
            settings = SanitizeForProfile(settings);
            AppSettings? previous = null;
            try
            {
                if (File.Exists(CanonicalPath))
                    previous = TryDeserialize(
                        File.ReadAllText(CanonicalPath), out _);
            }
            catch
            {
                previous = null;
            }
            SaveTo(settings, CanonicalPath);
            if (previous == null)
                return;
            var changed = SensitiveSettingsChanged(previous, settings);
            if (changed.Count > 0)
            {
                Services.DeviceAudit.TryRecord(
                    Services.DeviceAuditCategory.Settings,
                    "SensitiveSettingsChanged",
                    "تغيّرت إعدادات حساسة: " + string.Join("، ", changed));
            }
        }

        private static System.Collections.Generic.List<string>
            SensitiveSettingsChanged(AppSettings before, AppSettings after)
        {
            var changed = new System.Collections.Generic.List<string>();
            void Check(string label, object? a, object? b)
            {
                if (!Equals(a, b))
                    changed.Add(label);
            }
            Check("اسم المكتب", before.CompanyName, after.CompanyName);
            Check("مسار قاعدة البيانات", before.DatabasePath, after.DatabasePath);
            Check("السماح بمسار قاعدة مخصص",
                before.AllowCustomDatabasePath, after.AllowCustomDatabasePath);
            Check("مجلد النسخ الاحتياطي", before.BackupPath, after.BackupPath);
            Check("وجهة النسخة الشاملة المجدولة",
                before.FullBackupDestinationPath,
                after.FullBackupDestinationPath);
            Check("جدولة النسخة الشاملة",
                before.FullBackupScheduleEnabled,
                after.FullBackupScheduleEnabled);
            Check("تشفير النسخ",
                before.BackupEncryptionEnabled,
                after.BackupEncryptionEnabled);
            Check("حد محاولات الدخول",
                before.MaxFailedLoginAttempts, after.MaxFailedLoginAttempts);
            Check("قفل خمول الجلسة",
                before.IdleSessionLockMinutes, after.IdleSessionLockMinutes);
            Check("مجلد ملفات العملاء",
                before.ClientFilesSavePath, after.ClientFilesSavePath);
            Check("مجلد العقود", before.ContractsPath, after.ContractsPath);
            return changed;
        }

        public static void SaveTo(AppSettings settings, string canonicalPath)
        {
            // لا كتابة فوق ملف معتمد تالف بإعدادات ذاكرة (قد تكون
            // افتراضية/بائتة): التلف يُصلَح صراحة أولًا، وإلا ضاع
            // الملف القابل للإصلاح وحلّت محله قيم لا تعكس اختيار أحد.
            // القراءة بمسبار ReadIfExists لا File.Exists: خطأ
            // الوصول يرمي ولا يُقرأ «لا ملف» فيُستبدل القائم.
            string? existingJson = ReadIfExists(canonicalPath);
            if (existingJson != null)
            {
                TryDeserialize(existingJson, out bool existingCorrupt);
                if (existingCorrupt)
                    throw new CorruptSettingsException(canonicalPath,
                        "رُفض حفظ إعدادات فوقه حتى لا يُمحى قبل إصلاحه أو استعادته.");
            }

            string? dir = Path.GetDirectoryName(canonicalPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string tempPath = canonicalPath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(tempPath, JsonSerializer.Serialize(settings, JsonOptions));
                File.Move(tempPath, canonicalPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { /* مؤقت يتيم لا يضر */ }
                }
            }
        }

        // CompanyLogo (الاسم القديم) وLogoPath (الاسم الحالي) لنفس المعنى:
        // إن غاب الحالي أو فرغ وحضر القديم بقيمة، تُرحَّل القيمة للحالي.
        private static bool ApplyAliases(AppSettings target, string? legacyJson, string? canonicalJson)
        {
            if (!string.IsNullOrEmpty(target.LogoPath))
                return false;
            if (string.IsNullOrEmpty(target.CompanyLogo))
                return false;

            bool canonicalHasLogo = canonicalJson != null &&
                PresentProperties(canonicalJson).Contains(nameof(AppSettings.LogoPath));
            bool legacyHasLogo = legacyJson != null &&
                PresentProperties(legacyJson).Contains(nameof(AppSettings.CompanyLogo));

            if (canonicalHasLogo && !legacyHasLogo)
                return false;

            target.LogoPath = target.CompanyLogo;
            return true;
        }

        private static string? ReadIfExists(string path)
        {
            // غياب مؤكد فقط (ملف/مجلد غير موجود) يعني «لا
            // إعدادات». File.Exists يبتلع خطأ الصلاحيات/القفل
            // ويرجع false كالغياب، فكان ملف قائم متعذر القراءة
            // يُعامل غائبًا: قيم افتراضية/قديمة تُبنى فوقه ثم
            // يكتبها LoadFrom فوق المعتمد القائم. أي خطأ وصول
            // آخر يرمي هنا فيفشل التحميل مغلقًا عند المستدعي
            // (DataMigration.LoadSettingsFailClosed يغلّفه عربيًا).
            try
            {
                return File.ReadAllText(path);
            }
            catch (Exception ex) when (
                ex is FileNotFoundException
                || ex is DirectoryNotFoundException)
            {
                return null;
            }
        }

        private static AppSettings? TryDeserialize(string? json, out bool corrupt)
        {
            corrupt = false;
            if (json == null)
                return null; // الملف غائب أصلًا
            if (string.IsNullOrWhiteSpace(json))
            {
                corrupt = true; // ملف موجود فارغ: كتابة مقطوعة، لا غياب
                return null;
            }

            try
            {
                AppSettings? parsed =
                    JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (parsed == null)
                    corrupt = true; // «null» ليست إعدادات
                return parsed;
            }
            catch (JsonException)
            {
                corrupt = true;
                return null;
            }
        }

        private static HashSet<string> PresentProperties(string? json)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(json))
                return names;

            try
            {
                using JsonDocument doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty property in doc.RootElement.EnumerateObject())
                        names.Add(property.Name);
                }
            }
            catch (JsonException)
            {
                // التلف عولج في TryDeserialize؛ هنا مجرد غياب حضور
            }

            return names;
        }
    }
}
