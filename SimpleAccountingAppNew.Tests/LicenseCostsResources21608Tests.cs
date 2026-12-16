using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.16.08: صفحة تكاليف التراخيص كانت ترمي
    /// «'Resources' property has already been set» عند الفتح لأن
    /// Page.Resources جمعت ResourceDictionary وأنماط Style كأبناء
    /// مباشرين، فيحاول WPF تعيين Resources مرتين. الفحص يغطي كل
    /// ملفات XAML: أي عنصر *.Resources فيه ResourceDictionary يجب
    /// أن يكون وحيدًا، والأنماط داخل القاموس نفسه.
    /// </summary>
    public class LicenseCostsResources21608Tests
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

        [Fact]
        public void NoResourcesElement_MixesResourceDictionaryWithSiblings()
        {
            foreach (string file in Directory.EnumerateFiles(
                         RepoRoot(), "*.xaml", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                              && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
            {
                var doc = XDocument.Load(file);
                foreach (var resources in doc.Descendants()
                             .Where(e => e.Name.LocalName.EndsWith(".Resources")))
                {
                    var children = resources.Elements().ToList();
                    bool hasDictionary = children.Any(
                        e => e.Name.LocalName == "ResourceDictionary");
                    Assert.False(hasDictionary && children.Count > 1,
                        $"Resources مختلطة في {Path.GetFileName(file)}: " +
                        "ResourceDictionary مع عناصر شقيقة تعيّن Resources مرتين");
                }
            }
        }
    }
}
