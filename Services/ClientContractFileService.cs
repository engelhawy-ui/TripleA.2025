using System;
using System.IO;
using System.Text.RegularExpressions;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// مسار حفظ العقود التلقائي (v02.18.05): كل عقد يُحفظ داخل
    /// مجلد ملف العميل نفسه على الكمبيوتر — نفس المجلد الذي يفتحه
    /// زر «فتح ملف العميل» في إدارة العملاء (المسار الأساسي من
    /// إعداد «مسار حفظ ملفات العملاء» + مجلد باسم العميل) — بلا
    /// حوار حفظ كل مرة، وباسم واضح: رقم العقد - نوعه - تاريخه،
    /// وبلا استبدال صامت لملف موجود (ترقيم «(2)»، «(3)»...).
    /// </summary>
    internal static class ClientContractFileService
    {
        /// <summary>المسار الأساسي لملفات العملاء من الإعدادات،
        /// وبنفس احتياطي صفحة العملاء عند فراغه.</summary>
        public static string BaseClientFilesPath =>
            !string.IsNullOrWhiteSpace(SettingsManager.CurrentSettings?.ClientFilesSavePath)
                ? SettingsManager.CurrentSettings!.ClientFilesSavePath
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "SimpleAccountingAppClientFiles");

        /// <summary>تنظيف اسم مجلد/ملف من الرموز الممنوعة في ويندوز
        /// بنفس قاعدة زر «فتح ملف العميل» حتى يطابق المجلد نفسه.</summary>
        public static string SanitizeName(string? name, string fallback)
        {
            string invalidChars = Regex.Escape(
                new string(Path.GetInvalidFileNameChars()) +
                new string(Path.GetInvalidPathChars()));
            string cleaned = Regex.Replace(name ?? string.Empty,
                $"[{invalidChars}]", "_").Trim().TrimEnd('.');
            return cleaned.Length == 0 ? fallback : cleaned;
        }

        /// <summary>مجلد ملف العميل بالاسم وحده (الصيغة القديمة).</summary>
        public static string ClientFolderPath(string basePath, string? clientName) =>
            Path.Combine(basePath, SanitizeName(clientName, "عميل"));

        /// <summary>
        /// مجلد ملف عميل بكوده واسمه دون نقل أي مجلد قائم صامتًا:
        /// مجلد مبدوء بكود العميل («C-180 - الاسم») يُستخدم كما
        /// هو ولو تغيّر اسم العميل بعد إنشائه (لا إعادة تسمية)،
        /// وإلا مجلد قديم بالاسم وحده يُربط كما هو (لا نقل ولا
        /// إعادة تسمية)، وإلا فالمجلد الجديد وحده يأخذ الكود
        /// حتى لا يشارك عميلان بنفس الاسم مجلدًا واحدًا. بلا كود
        /// يبقى السلوك القديم بالاسم وحده. لا يُنشئ شيئًا.
        /// </summary>
        public static string ResolveClientFolderPath(
            string basePath, string? clientName, string? clientCode)
        {
            string legacy = ClientFolderPath(basePath, clientName);
            string code = SanitizeName(clientCode, string.Empty);
            if (code.Length == 0)
                return legacy;

            string coded = Path.Combine(basePath,
                $"{code} - {SanitizeName(clientName, "عميل")}");
            if (Directory.Exists(coded))
                return coded;

            // مجلد مرمّز باسم سابق للعميل نفسه: يُربط كما هو
            try
            {
                if (Directory.Exists(basePath))
                {
                    string prefix = code + " - ";
                    foreach (string dir in Directory.GetDirectories(basePath))
                    {
                        if (Path.GetFileName(dir).StartsWith(
                                prefix, StringComparison.OrdinalIgnoreCase))
                            return dir;
                    }
                }
            }
            catch
            {
                // تعذر المسح (صلاحيات/مسار شبكة): نكمل بالفحص المباشر
            }

            return Directory.Exists(legacy) ? legacy : coded;
        }

        /// <summary>اسم ملف العقد: «رقم العقد - نوع العقد - التاريخ.امتداد».</summary>
        public static string ContractFileName(string? contractNumber,
            string? contractType, DateTime contractDate, string extension)
        {
            string number = SanitizeName(contractNumber, "عقد");
            string type = SanitizeName(contractType, "عقد");
            string ext = (extension ?? string.Empty).Trim().TrimStart('.');
            string name = $"{number} - {type} - {contractDate:yyyy-MM-dd}";
            return ext.Length == 0 ? name : $"{name}.{ext}";
        }

        /// <summary>مسار غير مستعمل داخل المجلد: الاسم نفسه إن كان
        /// حرًا، وإلا «الاسم (2)» ثم «(3)»... فلا يُستبدل ملف قائم.</summary>
        public static string UniquePath(string directory, string fileName)
        {
            string candidate = Path.Combine(directory, fileName);
            if (!File.Exists(candidate))
                return candidate;

            string stem = Path.GetFileNameWithoutExtension(fileName);
            string ext = Path.GetExtension(fileName);
            for (int i = 2; ; i++)
            {
                candidate = Path.Combine(directory, $"{stem} ({i}){ext}");
                if (!File.Exists(candidate))
                    return candidate;
            }
        }

        /// <summary>المسار الكامل لحفظ عقد عميل: ينشئ مجلد العميل إن
        /// لم يوجد ويعيد مسارًا حرًا بالاسم الواضح.</summary>
        public static string ResolveContractSavePath(string? clientName,
            string? contractNumber, string? contractType,
            DateTime contractDate, string extension,
            string? clientCode = null)
        {
            string folder = ResolveClientFolderPath(
                BaseClientFilesPath, clientName, clientCode);
            Directory.CreateDirectory(folder);
            return UniquePath(folder,
                ContractFileName(contractNumber, contractType, contractDate, extension));
        }

        /// <summary>مجلد العميل منشأً جاهزًا (لحوار حفظ المعاينة
        /// فيفتح داخل ملف العميل بدل المستندات).</summary>
        public static string EnsureClientFolder(
            string? clientName, string? clientCode = null)
        {
            string folder = ResolveClientFolderPath(
                BaseClientFilesPath, clientName, clientCode);
            Directory.CreateDirectory(folder);
            return folder;
        }
    }
}
