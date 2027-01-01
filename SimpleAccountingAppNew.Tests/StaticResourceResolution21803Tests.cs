using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.18.03: صفحة «عناصر القوالب» كانت ترمي XamlParseException
    /// عند الفتح لأنها تستعمل UnifiedHomeButtonStyle و
    /// UnifiedExitButtonStyle المعرّفين فقط في Styles/CommonStyles.xaml
    /// دون أن تدمجه، وApp.xaml لا يدمجه أيضًا. الفحص يغطي كل ملفات
    /// XAML: كل StaticResource مستعمل يجب أن يكون معرّفًا في الملف
    /// نفسه أو فيما يدمجه (مباشرة أو بتسلسل) أو في App.xaml.
    /// </summary>
    public class StaticResourceResolution21803Tests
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

        private static readonly Regex KeyRegex =
            new Regex("x:Key=\"([^\"]+)\"", RegexOptions.Compiled);
        // المفتاح لا يبدأ بقوس: {StaticResource {x:Type ...}}
        // امتداد ترميز متداخل صالح لا مفتاح مورد.
        private static readonly Regex UseRegex =
            new Regex(@"\{StaticResource ([^{ }][^} ]*)",
                RegexOptions.Compiled);
        private static readonly Regex MergeRegex =
            new Regex("ResourceDictionary Source=\"([^\"]+)\"", RegexOptions.Compiled);

        private static HashSet<string> DefinedKeys(string file, string root,
            HashSet<string> visited)
        {
            var keys = new HashSet<string>();
            string full = Path.GetFullPath(file);
            if (!File.Exists(full) || !visited.Add(full)) return keys;
            string text = File.ReadAllText(full);
            foreach (Match m in KeyRegex.Matches(text)) keys.Add(m.Groups[1].Value);
            foreach (Match m in MergeRegex.Matches(text))
            {
                string source = m.Groups[1].Value.Replace('\\', '/');
                string merged = source.StartsWith("/")
                    ? Path.Combine(root, source.TrimStart('/'))
                    : Path.Combine(Path.GetDirectoryName(full) ?? root, source);
                keys.UnionWith(DefinedKeys(merged, root, visited));
            }
            return keys;
        }

        [Fact]
        public void EveryStaticResource_IsDefinedInFileMergedOrApp()
        {
            string root = RepoRoot();
            var appKeys = DefinedKeys(Path.Combine(root, "App.xaml"), root,
                new HashSet<string>());
            var failures = new List<string>();

            foreach (string file in Directory.EnumerateFiles(
                         root, "*.xaml", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                              && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
            {
                var available = DefinedKeys(file, root, new HashSet<string>());
                available.UnionWith(appKeys);
                string text = File.ReadAllText(file);
                foreach (string used in UseRegex.Matches(text)
                             .Select(m => m.Groups[1].Value).Distinct())
                {
                    if (!available.Contains(used))
                        failures.Add($"{Path.GetRelativePath(root, file)}: {used}");
                }
            }

            Assert.True(failures.Count == 0,
                "StaticResource بلا تعريف متاح (يكسر فتح الصفحة): " +
                string.Join("؛ ", failures));
        }
    }
}
