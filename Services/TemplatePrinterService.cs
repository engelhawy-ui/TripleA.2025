using System;
using System.Collections.Generic;
using System.Linq;
using System.Printing;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>طابعة معروضة باسمها ومُعرَّفة باسمها الكامل عند النظام.</summary>
    public sealed record TemplatePrinter(string Name, string FullName)
    {
        public override string ToString() => Name;
    }

    /// <summary>
    /// طابعات قوالب الملفات (Word/Excel من شاشة الملفات
    /// ومعاينتها): تعداد طابعات النظام المحلية والمتصلة،
    /// واختيار البداية (آخر اختيار محفوظ ثم افتراضية النظام ثم
    /// أول طابعة)، وتذكّر آخر اختيار في الإعدادات الموحدة بين
    /// الجلسات. الطباعة نفسها في ShellPrintService عبر التطبيق
    /// المقترن (Office نفسه يصيّر الملف) — هذه الخدمة لا تطبع
    /// ولا تلمس تنسيق أي قالب.
    /// </summary>
    public static class TemplatePrinterService
    {
        /// <summary>
        /// اختيار البداية من قائمة أسماء كاملة: آخر اختيار محفوظ
        /// إن ما زال موجودًا، وإلا افتراضية النظام، وإلا أول
        /// طابعة، وإلا null. مطابقة بلا حساسية لحالة الحروف كما
        /// في Windows، ويُعاد الاسم بصيغته في القائمة.
        /// </summary>
        public static string? ChooseInitialPrinter(
            IReadOnlyList<string> printers, string? remembered,
            string? systemDefault)
        {
            if (printers == null || printers.Count == 0)
                return null;
            return Match(printers, remembered)
                ?? PrintOptions.ChooseDefaultPrinter(printers, systemDefault);
        }

        private static string? Match(
            IReadOnlyList<string> printers, string? wanted)
        {
            if (string.IsNullOrWhiteSpace(wanted))
                return null;
            string trimmed = wanted.Trim();
            foreach (var printer in printers)
            {
                if (!string.IsNullOrWhiteSpace(printer)
                    && string.Equals(printer.Trim(), trimmed,
                        StringComparison.OrdinalIgnoreCase))
                    return printer;
            }
            return null;
        }

        /// <summary>
        /// طابعات النظام (محلية ومتصلة) واسم الافتراضية الكامل.
        /// تعذّر الوصول لخدمة الطباعة = قائمة فارغة لا استثناء،
        /// فتبقى الشاشة عاملة ويُشرح غياب الطابعات في الواجهة.
        /// </summary>
        public static (IReadOnlyList<TemplatePrinter> Printers,
            string? SystemDefault) ListPrinters()
        {
            var printers = new List<TemplatePrinter>();
            string? systemDefault = null;
            try
            {
                using var server = new LocalPrintServer();
                try
                {
                    using var defaultQueue = server.DefaultPrintQueue;
                    systemDefault = defaultQueue?.FullName
                        ?? defaultQueue?.Name;
                }
                catch
                {
                    // لا طابعة افتراضية مضبوطة؛ الاختيار يقع على
                    // المحفوظة أو أول طابعة.
                }
                using var queues = server.GetPrintQueues(
                    new[]
                    {
                        EnumeratedPrintQueueTypes.Local,
                        EnumeratedPrintQueueTypes.Connections
                    });
                foreach (var queue in queues)
                {
                    using (queue)
                    {
                        var fullName = string.IsNullOrWhiteSpace(queue.FullName)
                            ? queue.Name : queue.FullName;
                        if (!string.IsNullOrWhiteSpace(fullName)
                            && printers.All(p => p.FullName != fullName))
                            printers.Add(new TemplatePrinter(
                                string.IsNullOrWhiteSpace(queue.Name)
                                    ? fullName : queue.Name,
                                fullName));
                    }
                }
            }
            catch
            {
                printers.Clear();
                systemDefault = null;
            }
            return (printers, systemDefault);
        }

        /// <summary>
        /// آخر اختيار محفوظ، أو فارغ إن لم يُحفظ/تعذّرت قراءة
        /// الإعدادات — فشل التذكّر لا يعطّل الطباعة أبدًا.
        /// </summary>
        public static string RememberedPrinterName()
        {
            try
            {
                return UnifiedSettingsStore.Load()
                    .LastTemplatePrinterName ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// تذكّر الاختيار بين الجلسات: تحميل-تعديل-حفظ على
        /// الإعدادات الموحدة حتى لا تُدهس قيم أخرى، وفشل الحفظ
        /// صامت (الطباعة نفسها لا تتوقف على التذكّر).
        /// </summary>
        public static void RememberPrinterName(string? printerName)
        {
            if (string.IsNullOrWhiteSpace(printerName))
                return;
            try
            {
                var settings = UnifiedSettingsStore.Load();
                if (string.Equals(settings.LastTemplatePrinterName,
                        printerName.Trim(), StringComparison.Ordinal))
                    return;
                settings.LastTemplatePrinterName = printerName.Trim();
                UnifiedSettingsStore.Save(settings);
            }
            catch
            {
                // التذكّر تحسين لا شرط طباعة
            }
        }
    }
}
