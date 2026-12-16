using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.16.09: صفحة تكاليف التراخيص رمت XamlParseException
    /// «#FFE0E0E0 is not a valid value for BorderBrush» لأن
    /// CommonStyles عرّف BorderColor كـ Color وظلّل فرشاة App.xaml،
    /// وتراكمت 9+ نوافذ خطأ. الفحص: قيم ألوان سداسية صالحة الطول
    /// (3/4/6/8) في كل XAML، ولا مفتاح يُعرّف Color في قاموس
    /// وSolidColorBrush في آخر.
    /// </summary>
    public class XamlColorValues21609Tests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }

        private static IEnumerable<string> XamlFiles() =>
            Directory.EnumerateFiles(RepoRoot(), "*.xaml", SearchOption.AllDirectories)
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                         && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

        [Fact]
        public void AllHexColorLiterals_HaveValidLength()
        {
            var valid = new HashSet<int> { 3, 4, 6, 8 };
            foreach (string file in XamlFiles())
            {
                string text = File.ReadAllText(file);
                foreach (Match match in Regex.Matches(text, "#[0-9A-Fa-f]+"))
                {
                    int length = match.Value.Length - 1;
                    Assert.True(valid.Contains(length),
                        $"لون غير صالح {match.Value} في {Path.GetFileName(file)}");
                }
            }
        }

        [Fact]
        public void NoResourceKey_IsColorInOneDictionaryAndBrushInAnother()
        {
            var kinds = new Dictionary<string, HashSet<string>>();
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            foreach (string file in XamlFiles())
            {
                foreach (var element in XDocument.Load(file).Descendants())
                {
                    string kind = element.Name.LocalName;
                    if (kind != "Color" && kind != "SolidColorBrush") continue;
                    string? key = element.Attribute(x + "Key")?.Value;
                    if (string.IsNullOrEmpty(key)) continue;
                    if (!kinds.TryGetValue(key, out var set))
                        kinds[key] = set = new HashSet<string>();
                    set.Add(kind);
                }
            }
            foreach (var pair in kinds)
                Assert.False(pair.Value.Count > 1,
                    $"المفتاح {pair.Key} معرّف Color وSolidColorBrush معًا — " +
                    "دمج القاموسين يظلّل الفرشاة بلون خام ويرمي XamlParseException");
        }
    }
}
