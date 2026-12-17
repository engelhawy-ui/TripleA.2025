using System;
using System.IO;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.18.05: مسار حفظ العقود تلقائي — كل عقد يُحفظ في مجلد
    /// ملف العميل نفسه (مسار ملفات العملاء + اسم العميل) باسم
    /// «رقم العقد - نوعه - تاريخه» وبلا استبدال صامت (ترقيم).
    /// </summary>
    public class ClientContractSave21805Tests
    {
        [Fact]
        public void ClientFolder_IsBasePlusSanitizedClientName()
        {
            string folder = ClientContractFileService.ClientFolderPath(
                @"C:\ClientFiles", "أحمد/بركات: قطعة 704");
            Assert.Equal(
                Path.Combine(@"C:\ClientFiles", "أحمد_بركات_ قطعة 704"),
                folder);
        }

        [Fact]
        public void ContractFileName_HasNumberTypeAndDate()
        {
            string name = ClientContractFileService.ContractFileName(
                "LIC-2026-007", "عقد تراخيص ورسومات",
                new DateTime(2026, 12, 17), "docx");
            Assert.Equal("LIC-2026-007 - عقد تراخيص ورسومات - 2026-12-17.docx",
                name);
        }

        [Fact]
        public void UniquePath_NumbersInsteadOfOverwriting()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-contract-save-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string first = ClientContractFileService.UniquePath(
                    dir, "عقد.pdf");
                Assert.Equal(Path.Combine(dir, "عقد.pdf"), first);

                File.WriteAllText(first, "x");
                string second = ClientContractFileService.UniquePath(
                    dir, "عقد.pdf");
                Assert.Equal(Path.Combine(dir, "عقد (2).pdf"), second);

                File.WriteAllText(second, "x");
                Assert.Equal(Path.Combine(dir, "عقد (3).pdf"),
                    ClientContractFileService.UniquePath(dir, "عقد.pdf"));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void ContractExport_SavesAutomaticallyWithoutDialog()
        {
            string root = RepoRoot();
            string page = File.ReadAllText(Path.Combine(root,
                "ProfessionalContractsPage.xaml.cs"));

            // تصدير Word/PDF بلا حوار حفظ: مسار تلقائي في ملف العميل
            Assert.DoesNotContain("SaveFileDialog", page);
            Assert.Contains("ResolveContractSavePath", page);
            Assert.Contains("حُفظ العقد في ملف العميل", page);
            // وحوار حفظ المعاينة يفتح داخل مجلد العميل
            Assert.Contains("initialSaveDirectory:", page);
            Assert.Contains("EnsureClientFolder", page);
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }
    }
}
