using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace SimpleAccountingAppNew
{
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
    /// 5) ملف معتمد تالف مع قديم سليم: يُستخدم القديم ويُعاد بناء المعتمد.
    ///    تلف الاثنين يرمي استثناءً ولا يُستبدل شيء بصمت.
    /// </summary>
    public static class UnifiedSettingsStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public static string CanonicalPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SimpleAccountingAppNew", "appsettings.json");

        public static string LegacyPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SimpleAccountingApp", "settings.json");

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

            AppSettings settings = Merge(canonicalJson, legacyJson, out bool migrated);

            if (migrated || canonicalJson == null)
            {
                SaveTo(settings, canonicalPath);
            }

            return settings;
        }

        /// <summary>
        /// دمج نصَّي JSON بحسب قاعدة الترحيل أعلاه دون لمس القرص.
        /// migrated=true إن أُخذت أي قيمة من القديم أو غاب المعتمد.
        /// </summary>
        public static AppSettings Merge(string? canonicalJson, string? legacyJson, out bool migrated)
        {
            migrated = false;

            AppSettings? canonical = TryDeserialize(canonicalJson, out bool canonicalCorrupt);
            AppSettings? legacy = TryDeserialize(legacyJson, out bool legacyCorrupt);

            if (canonical == null && legacy == null)
            {
                if (canonicalCorrupt || legacyCorrupt)
                {
                    throw new InvalidDataException(
                        "ملف الإعدادات تالف ولا توجد نسخة قديمة سليمة للترحيل منها؛ لم يُستبدل أي شيء.");
                }

                migrated = true; // لا ملف أصلًا: سيُنشأ المعتمد بالقيم الافتراضية
                return new AppSettings();
            }

            if (canonical == null)
            {
                // المعتمد غائب أو تالف والقديم سليم: القديم يفوز كليًا
                migrated = true;
                AppSettings fromLegacy = legacy!;
                ApplyAliases(fromLegacy, legacyJson, canonicalJson: null);
                return fromLegacy;
            }

            if (legacy == null)
            {
                return canonical;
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

            return canonical;
        }

        /// <summary>حفظ ذري في الملف المعتمد فقط (مؤقت ثم نقل فوقه).</summary>
        public static void Save(AppSettings settings) => SaveTo(settings, CanonicalPath);

        public static void SaveTo(AppSettings settings, string canonicalPath)
        {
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
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        private static AppSettings? TryDeserialize(string? json, out bool corrupt)
        {
            corrupt = false;
            if (string.IsNullOrWhiteSpace(json))
                return null;

            try
            {
                return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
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
