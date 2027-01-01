using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SimpleAccountingAppNew.Services;
using Xunit;
using Xunit.Abstractions;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بوابة الألوان — الطبقة 2 (فحص XAML/C#): لا لون يعيش خارج
    /// الرموز الدلالية. صفر SolidColorBrush/Color/hex محلي خارج
    /// Styles/ وApp.xaml، وصفر StaticResource لمفاتيح Brush/Color
    /// في أي XAML (المرجع الحي DynamicResource وحده يتبع تبديل
    /// الثيم حتى لو استُبدل مدخل القاموس)، والألوان الصلبة في C#
    /// قائمة سماح صريحة ضيقة بعدّ دقيق (طباعة/رسم/مثبّت/ثيم):
    /// أي لون جديد — أو زيادة في موضع مسموح — يفشل حتى يُراجع
    /// ويُسجَّل هنا صراحة، وأي سماح صار بلا استعمال يفشل أيضًا
    /// حتى تُضيَّق القائمة. Transparent وحده مستثنى: ألفا صفر،
    /// ليس لون ثيم.
    /// </summary>
    public class SemanticThemeColorGateTests
    {
        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                && !File.Exists(Path.Combine(
                    dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private static IEnumerable<string> SourceFiles(string pattern)
        {
            string root = FindRepoRoot();
            foreach (string path in Directory.EnumerateFiles(
                         root, pattern, SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, path)
                    .Replace('\\', '/');
                if (rel.StartsWith("SimpleAccountingAppNew.Tests/")
                    || rel.Contains("/obj/") || rel.Contains("/bin/")
                    || rel.StartsWith("obj/") || rel.StartsWith("bin/")
                    || rel.StartsWith(".git/"))
                    continue;
                yield return rel;
            }
        }

        private static string ReadRel(string rel) =>
            File.ReadAllText(Path.Combine(
                FindRepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar)));

        private static int LineOf(string text, int index) =>
            1 + text.Take(index).Count(c => c == '\n');

        private static string StripXamlComments(string text) =>
            Regex.Replace(text, "<!--.*?-->",
                m => new string('\n', m.Value.Count(c => c == '\n')),
                RegexOptions.Singleline);

        // استثناء الظل: القائمة فارغة عمدًا وبقرار صريح — الظلال
        // في الشاشات صارت Color="{DynamicResource
        // ShellNavyDeepBrushColor}" (رمز لون) لا hex محليًا، فلا
        // حاجة لاستثناء. أي عودة لـhex ظل تفشل هنا؛ وإضافة بند
        // (ملف|قيمة بعدّ دقيق) قرار فريق يُسجَّل في هذه القائمة
        // وحدها، وبند بلا استعمال يفشل حتى يُحذف.
        private static readonly IReadOnlyDictionary<string, int>
            ShadowHexExceptions = new Dictionary<string, int>();

        [Fact]
        public void Xaml_NoLocalBrushColorOrHex_OutsideStylesAndApp()
        {
            var violations = new List<string>();
            var shadowAllowance = new Dictionary<string, int>(
                ShadowHexExceptions);
            var localElement = new Regex(
                "<(?:SolidColorBrush|Color|LinearGradientBrush"
                + "|RadialGradientBrush)\\b");
            var hex = new Regex("#[0-9A-Fa-f]{3,8}\\b");
            var namedColor = new Regex(
                "(?:Foreground|Background|BorderBrush|Fill|Stroke"
                + "|CaretBrush|SelectionBrush|Color|StopColor"
                + "|HorizontalGridLinesBrush|VerticalGridLinesBrush"
                + "|RowBackground|AlternatingRowBackground)"
                + "=\"([A-Za-z]+)\"");
            var setterNamedColor = new Regex(
                "Property=\"(?:Foreground|Background|BorderBrush|Fill"
                + "|Stroke|CaretBrush|SelectionBrush)\"\\s+"
                + "Value=\"([A-Za-z]+)\"");
            var shadowColor = new Regex(
                "<DropShadowEffect\\b[^>]*?\\bColor=\"([^\"]+)\"");

            foreach (string rel in SourceFiles("*.xaml"))
            {
                if (rel == "App.xaml"
                    || rel.StartsWith("Styles/", StringComparison.Ordinal))
                    continue;
                string text = StripXamlComments(ReadRel(rel));

                // ظل مستثنى صراحة: يُفرَّغ موضعه قبل الفحص العام
                // حتى لا يُحسب مرتين، وبعدّ دقيق لكل ملف|قيمة.
                text = shadowColor.Replace(text, m =>
                {
                    string key = rel + "|" + m.Groups[1].Value;
                    if (shadowAllowance.TryGetValue(key, out int left)
                        && left > 0)
                    {
                        shadowAllowance[key] = left - 1;
                        return m.Value.Replace(
                            "\"" + m.Groups[1].Value + "\"",
                            "\"Transparent\"");
                    }
                    return m.Value;
                });

                foreach (Match m in localElement.Matches(text))
                    violations.Add(
                        $"{rel}:{LineOf(text, m.Index)} عنصر لون محلي {m.Value}");
                foreach (Match m in hex.Matches(text))
                    violations.Add(
                        $"{rel}:{LineOf(text, m.Index)} hex محلي {m.Value}");
                foreach (Regex named in new[] { namedColor, setterNamedColor })
                    foreach (Match m in named.Matches(text))
                        if (!string.Equals(m.Groups[1].Value,
                                "Transparent",
                                StringComparison.OrdinalIgnoreCase))
                            violations.Add(
                                $"{rel}:{LineOf(text, m.Index)} "
                                + $"لون مسمّى صلب {m.Value}");
            }

            foreach (var (key, left) in shadowAllowance)
                if (left > 0)
                    violations.Add(
                        $"استثناء ظل بلا استعمال يُحذف: {key} (بقي {left})");

            Assert.True(violations.Count == 0,
                $"ألوان محلية خارج Styles/App.xaml: {violations.Count}\n"
                + string.Join("\n", violations.Take(50)));
        }

        [Fact]
        public void Xaml_NoStaticResource_ForBrushOrColorKeys()
        {
            // مفاتيح اللون: ما عُرّف فرشاة/لونًا في Styles/App،
            // أو اسمه Brush/Color، أو مفتاح لوحة ثيم — أيها ظهر
            // بـStaticResource فهو تجميد محتمل عند تبديل الثيم.
            // ما عُرّف في Styles/App عنصرًا غير لوني (محول مثل
            // StatusColorConverter أو نمط) ليس مفتاح لون ولو حمل
            // اسمه Color، ومرجعه الثابت مشروع.
            var colorKeys = new HashSet<string>(
                ThemeService.LightPalette.Keys, StringComparer.Ordinal);
            var nonColorKeys = new HashSet<string>(
                StringComparer.Ordinal);
            foreach (string rel in SourceFiles("*.xaml"))
            {
                if (rel != "App.xaml"
                    && !rel.StartsWith("Styles/", StringComparison.Ordinal))
                    continue;
                foreach (Match m in Regex.Matches(
                             StripXamlComments(ReadRel(rel)),
                             "<([A-Za-z0-9_.:]+)[^>]*\\bx:Key=\"([^\"]+)\""))
                {
                    if (m.Groups[1].Value is "SolidColorBrush" or "Color")
                        colorKeys.Add(m.Groups[2].Value);
                    else
                        nonColorKeys.Add(m.Groups[2].Value);
                }
            }
            colorKeys.ExceptWith(nonColorKeys
                .Where(k => !ThemeService.LightPalette.ContainsKey(k)));

            var perFile = new Dictionary<string, int>();
            var examples = new List<string>();
            int total = 0;
            foreach (string rel in SourceFiles("*.xaml"))
            {
                string text = StripXamlComments(ReadRel(rel));
                foreach (Match m in Regex.Matches(text,
                             "\\{StaticResource\\s+([A-Za-z0-9_.]+)\\}"))
                {
                    string key = m.Groups[1].Value;
                    bool isColorKey = colorKeys.Contains(key)
                        || ((key.Contains("Brush")
                             || key.Contains("Color"))
                            && !nonColorKeys.Contains(key)
                            && !key.EndsWith("Converter",
                                StringComparison.Ordinal));
                    if (!isColorKey)
                        continue;
                    total++;
                    perFile[rel] = perFile.GetValueOrDefault(rel) + 1;
                    if (examples.Count < 30)
                        examples.Add(
                            $"{rel}:{LineOf(text, m.Index)} {key}");
                }
            }

            string summary = string.Join("\n", perFile
                .OrderByDescending(p => p.Value)
                .Take(20)
                .Select(p => $"{p.Key}: {p.Value}"));
            Assert.True(total == 0,
                $"StaticResource لمفاتيح Brush/Color: {total} موضعًا "
                + $"في {perFile.Count} ملفًا — المطلوب DynamicResource.\n"
                + summary + "\nأمثلة:\n" + string.Join("\n", examples));
        }

        // قائمة سماح C#: (ملف، نمط، عدّ دقيق، سبب). العدّ دقيق
        // لا سقف: زيادة واحدة في موضع مسموح تفشل كالجديد تمامًا.
        // عدّ hex في ThemeService مشتق (قيمتا كل مفتاح لوحة) حتى
        // لا يحتاج رمز جديد تعديل رقم، لكن أي hex خارج اللوحتين
        // يرفع العدّ فوق المشتق فيفشل.
        private static readonly (string File, string Pattern,
            Func<int> Count, string Reason)[] CSharpAllowlist =
        {
            ("Views/Ui/ThemeService.cs", "hex",
                () => 2 * ThemeService.LightPalette.Count,
                "ثيم: قيم لوحتي الفاتح/الداكن نفسها"),
            ("Views/Ui/ThemeService.cs", "newSolidColorBrush",
                () => 1, "ثيم: الفرشاة الحية الواحدة لكل مفتاح"),
            ("Views/Ui/ThemeService.cs", "colorConverter",
                () => 1, "ثيم: تحويل قيم اللوحة إلى Color"),
            ("Services/Export/ReportTheme.cs", "hex",
                () => 12, "طباعة: ثوابت ألوان التقارير"),
            ("Services/Export/PdfReportWriter.cs", "hex",
                () => 1, "طباعة: لون نص PDF"),
            ("Services/Export/ReceiptFlowDocumentBuilder.cs", "hex",
                () => 1, "طباعة: لون نص الإيصال"),
            ("Services/Export/ReceiptFlowDocumentBuilder.cs",
                "newSolidColorBrush", () => 1,
                "طباعة: فرشاة مستند الإيصال من لون محسوب"),
            ("Services/Export/ReceiptFlowDocumentBuilder.cs",
                "colorConverter", () => 1,
                "طباعة: تحويل hex الإيصال"),
            ("Services/Export/ExcelReportWriter.cs", "xlColor",
                () => 22, "طباعة/تصدير Excel من ثوابت ReportTheme"),
            ("Services/SiteManagement/SiteScheduleImportService.cs",
                "hex", () => 1, "قالب Excel للاستيراد: ترويسة"),
            ("Services/SiteManagement/SiteScheduleImportService.cs",
                "xlColor", () => 2, "قالب Excel للاستيراد: ترويسة"),
            ("Installer/Program.cs", "brushesNamed",
                () => 1, "مثبّت مستقل بلا ثيم البرنامج"),
            ("Installer/Program.cs", "colorFrom",
                () => 1, "مثبّت مستقل بلا ثيم البرنامج"),
            ("Installer/Program.cs", "newSolidColorBrush",
                () => 1, "مثبّت مستقل بلا ثيم البرنامج"),
            ("Services/EmployeeAttachmentService.cs", "brushesNamed",
                () => 1, "رسم: خلفية بيضاء لصورة مرفق مصدّرة"),
            ("Views/SiteManagement/ChangeOrderWindow.xaml.cs",
                "brushesNamed", () => 1,
                "رسم: خلفية بيضاء لصورة التوقيع"),
            ("OfficeAccountsContent.xaml.cs", "oxyColorFrom",
                () => 10, "رسم: سلسلة ألوان مخطط OxyPlot"),
            ("Views/AdvancedReportsReportBuilder.cs",
                "oxyColorsNamed", () => 12,
                "رسم: مخطط OxyPlot على خلفية بيضاء"),
            ("Views/Shell/ShellWindow.03BadgesNotifications.cs",
                "colorFrom", () => 1,
                "ظل إشعار DropShadowEffect — أي ظل جديد يفشل"),
        };

        private static readonly IReadOnlyDictionary<string, Regex>
            CSharpColorPatterns = new Dictionary<string, Regex>
            {
                ["hex"] = new Regex(
                    "\"#(?:[0-9A-Fa-f]{3,4}|[0-9A-Fa-f]{6}"
                    + "|[0-9A-Fa-f]{8})\""),
                ["brushesNamed"] = new Regex(
                    "\\bBrushes\\.(?!Transparent\\b)[A-Z][A-Za-z]+"),
                ["colorsNamed"] = new Regex(
                    "\\bColors\\.(?!Transparent\\b)[A-Z][A-Za-z]+"),
                ["colorFrom"] = new Regex(
                    "\\bColor\\.From(?:Rgb|Argb|ScRgb)\\s*\\("),
                ["newSolidColorBrush"] = new Regex(
                    "\\bnew\\s+SolidColorBrush\\s*\\("),
                ["newGradientBrush"] = new Regex(
                    "\\bnew\\s+(?:Linear|Radial)GradientBrush\\s*\\("),
                ["colorConverter"] = new Regex(
                    "\\bColorConverter\\.ConvertFrom(?:String)?\\s*\\("),
                ["xlColor"] = new Regex("\\bXLColor\\."),
                ["oxyColorFrom"] = new Regex(
                    "\\bOxyColor\\.From\\w+\\s*\\("),
                ["oxyColorsNamed"] = new Regex(
                    "\\bOxyColors\\.(?!Transparent\\b)[A-Z][A-Za-z]+"),
                ["drawingColor"] = new Regex(
                    "\\bSystem\\.Drawing\\.Color\\b"),
            };

        [Fact]
        public void CSharp_HardColors_OnlyExplicitAllowlistExactCounts()
        {
            var actual = new Dictionary<(string, string), List<int>>();
            foreach (string rel in SourceFiles("*.cs"))
            {
                string text = StripCSharpComments(ReadRel(rel));
                foreach (var (name, regex) in CSharpColorPatterns)
                {
                    var lines = regex.Matches(text)
                        .Select(m => LineOf(text, m.Index)).ToList();
                    if (lines.Count > 0)
                        actual[(rel, name)] = lines;
                }
            }

            var violations = new List<string>();
            var allowed = CSharpAllowlist.ToDictionary(
                e => (e.File, e.Pattern), e => e);
            foreach (var ((file, pattern), lines) in actual)
            {
                if (!allowed.TryGetValue((file, pattern), out var entry))
                    violations.Add(
                        $"{file} [{pattern}] ×{lines.Count} "
                        + $"(أسطر {string.Join(",", lines.Take(5))}) "
                        + "— لون صلب خارج قائمة السماح؛ استعمل رمزًا "
                        + "دلاليًا (ThemeService.Brush) أو سجّل سماحًا "
                        + "صريحًا بسبب طباعة/رسم/مثبّت/ثيم");
                else if (lines.Count != entry.Count())
                    violations.Add(
                        $"{file} [{pattern}] العدد {lines.Count} "
                        + $"والمسموح الدقيق {entry.Count()} "
                        + $"({entry.Reason}) — أي جديد يُراجع صراحة");
            }
            foreach (var entry in CSharpAllowlist)
                if (!actual.ContainsKey((entry.File, entry.Pattern)))
                    violations.Add(
                        $"{entry.File} [{entry.Pattern}] سماح بلا "
                        + "استعمال يُحذف من القائمة حتى تبقى ضيقة");

            Assert.True(violations.Count == 0,
                "ألوان C# الصلبة خارج السماح الصريح:\n"
                + string.Join("\n", violations));
        }

        // تجريد تعليقات C# مع إبقاء محتوى النصوص (hex يعيش فيها)
        // وحفظ أرقام الأسطر. يتعامل مع النص العادي والحرفي
        // (@""") والخام (""") وحروف char حتى لا يُحسب // داخل
        // نص تعليقًا ولا لون داخل تعليق مخالفة.
        private static string StripCSharpComments(string text)
        {
            var sb = new StringBuilder(text.Length);
            int i = 0, n = text.Length;
            while (i < n)
            {
                char c = text[i];
                char next = i + 1 < n ? text[i + 1] : '\0';

                if (c == '/' && next == '/')
                {
                    while (i < n && text[i] != '\n') { sb.Append(' '); i++; }
                    continue;
                }
                if (c == '/' && next == '*')
                {
                    sb.Append("  "); i += 2;
                    while (i < n && !(text[i] == '*'
                           && i + 1 < n && text[i + 1] == '/'))
                    {
                        sb.Append(text[i] == '\n' ? '\n' : ' ');
                        i++;
                    }
                    if (i < n) { sb.Append("  "); i += 2; }
                    continue;
                }

                // بادئات النص: $ و@ بأي ترتيب قبل علامة الاقتباس.
                int q = i;
                bool verbatim = false;
                while (q < n && (text[q] == '$' || text[q] == '@'))
                {
                    if (text[q] == '@') verbatim = true;
                    q++;
                }
                if (q < n && text[q] == '"')
                {
                    int quotes = 0;
                    while (q + quotes < n && text[q + quotes] == '"')
                        quotes++;
                    if (quotes >= 3)
                    {
                        // نص خام: ينتهي بعدد علامات الفتح نفسه.
                        string fence = new string('"', quotes);
                        int end = text.IndexOf(fence, q + quotes,
                            StringComparison.Ordinal);
                        int stop = end < 0 ? n : end + quotes;
                        sb.Append(text, i, stop - i);
                        i = stop;
                        continue;
                    }
                    sb.Append(text, i, q - i + 1);
                    i = q + 1;
                    while (i < n)
                    {
                        sb.Append(text[i]);
                        if (!verbatim && text[i] == '\\' && i + 1 < n)
                        {
                            sb.Append(text[i + 1]);
                            i += 2;
                            continue;
                        }
                        if (text[i] == '"')
                        {
                            if (verbatim && i + 1 < n
                                && text[i + 1] == '"')
                            {
                                sb.Append('"');
                                i += 2;
                                continue;
                            }
                            i++;
                            break;
                        }
                        i++;
                    }
                    continue;
                }

                if (c == '\'')
                {
                    sb.Append(c);
                    i++;
                    while (i < n)
                    {
                        sb.Append(text[i]);
                        if (text[i] == '\\' && i + 1 < n)
                        {
                            sb.Append(text[i + 1]);
                            i += 2;
                            continue;
                        }
                        i++;
                        if (text[i - 1] == '\'') break;
                    }
                    continue;
                }

                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// بوابة الألوان — الطبقة 3 (بصري مرسوم): عيّنة كنترولات
    /// حقيقية بأنماط ShellStyles نفسها (نص، زر أساسي/ثانوي،
    /// حقل، Placeholder، رأس وخلية جدول محددة وغير محددة،
    /// معطّل حقل وزر، نص حالة) تُرسم على خيط STA بالثيمين على
    /// الشجرة نفسها، ويُقاس التباين من البكسلات المرسومة فعلًا
    /// (أكثر لون تكرارًا خلفية، وأعلى لون تباينًا ضدها بعدد
    /// بكسلات كافٍ نصًّا) لا من قيم الرموز. يخرج أسوأ 10 قياسات
    /// في مخرجات الاختبار، ويفشل أي قياس تحت أرضية طبقته:
    /// جدول ≥ 7، نص/Placeholder ≥ 4.5، معطّل ≥ 3.
    /// يعمل على ويندوز فقط (WPF)؛ على غيره يُبنى ولا يُشغَّل.
    /// </summary>
    public class SemanticThemeRenderedContrastTests
    {
        private readonly ITestOutputHelper _output;

        public SemanticThemeRenderedContrastTests(
            ITestOutputHelper output) => _output = output;

        private sealed record Measurement(
            string Theme, string Sample, double Ratio, double Floor,
            string ForegroundHex, string BackgroundHex);

        private sealed class SampleRow
        {
            public string Name { get; set; } = "";
            public string Amount { get; set; } = "";
        }

        [Fact]
        public void RenderedSampleControls_MeetFloors_InLightAndDark()
        {
            if (!OperatingSystem.IsWindows())
            {
                _output.WriteLine(
                    "الطبقة 3 تُبنى هنا وتُشغَّل على ويندوز فقط (WPF/STA).");
                return;
            }

            var results = new List<Measurement>();
            Exception? failure = null;
            var thread = new Thread(() =>
            {
                try { results = RenderAndMeasure(); }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure != null)
                throw new InvalidOperationException(
                    "فشل رسم/قياس عيّنة الكنترولات", failure);

            var worst10 = results.OrderBy(r => r.Ratio).Take(10).ToList();
            _output.WriteLine("أسوأ 10 قياسات مرسومة:");
            foreach (var r in worst10)
                _output.WriteLine(
                    $"{r.Theme} | {r.Sample} | {r.Ratio:F2}:1 "
                    + $"(أرضية {r.Floor:F1}) | نص {r.ForegroundHex} "
                    + $"على {r.BackgroundHex}");

            var below = results.Where(r => r.Ratio < r.Floor).ToList();
            Assert.True(below.Count == 0,
                "قياسات مرسومة تحت الأرضية:\n"
                + string.Join("\n", below.Select(r =>
                    $"{r.Theme} | {r.Sample} | {r.Ratio:F2}:1 "
                    + $"< {r.Floor:F1} | نص {r.ForegroundHex} "
                    + $"على {r.BackgroundHex}"))
                + "\nأسوأ 10:\n"
                + string.Join("\n", worst10.Select(r =>
                    $"{r.Theme} | {r.Sample} | {r.Ratio:F2}:1 "
                    + $"(أرضية {r.Floor:F1})")));
        }

        private static List<Measurement> RenderAndMeasure()
        {
            string root = FindRepoRoot();
            ResourceDictionary dictionary;
            using (var stream = File.OpenRead(Path.Combine(
                       root, "Styles", "ShellStyles.xaml")))
                dictionary = (ResourceDictionary)XamlReader.Load(stream);

            var samples = new List<(string Name, double Floor,
                FrameworkElement Element)>();
            // القياس باتجاه LTR: لوحة RTL تعكس مواضع العناصر
            // الضيقة فتقع حدود العيّنة على فراغ اللوحة لا على
            // الزر/الحقل نفسه (النص العربي يُرسم كما هو).
            var panel = new StackPanel
            {
                Width = 680,
                FlowDirection = FlowDirection.LeftToRight,
            };
            panel.Resources.MergedDictionaries.Add(dictionary);
            panel.SetResourceReference(
                Panel.BackgroundProperty, "UiContentBackgroundBrush");

            void Add(string name, double floor, FrameworkElement element)
            {
                element.Margin = new Thickness(8, 4, 8, 4);
                panel.Children.Add(element);
                samples.Add((name, floor, element));
            }

            Border TextRow(string foregroundKey, string backgroundKey,
                string text)
            {
                var border = new Border
                {
                    Padding = new Thickness(12, 8, 12, 8),
                    Child = new TextBlock
                    {
                        Text = text,
                        FontSize = 20,
                        FontWeight = FontWeights.Bold,
                    },
                };
                border.SetResourceReference(
                    Border.BackgroundProperty, backgroundKey);
                ((TextBlock)border.Child).SetResourceReference(
                    TextBlock.ForegroundProperty, foregroundKey);
                return border;
            }

            Add("نص أساسي على سطح", 7.0,
                TextRow("UiTextBrush", "UiSurfaceBrush",
                    "نص أساسي 12345"));
            Add("نص ثانوي على سطح", 4.5,
                TextRow("UiTextSecondaryBrush", "UiSurfaceBrush",
                    "نص ثانوي 12345"));
            Add("Placeholder على حقل", 4.5,
                TextRow("UiPlaceholderBrush", "UiInputBackgroundBrush",
                    "نص إرشادي 12345"));
            Add("نص نجاح على ناعم", 4.5,
                TextRow("UiSuccessTextBrush", "UiSuccessSoftBrush",
                    "نص نجاح 12345"));
            Add("نص خطر على ناعم", 4.5,
                TextRow("UiDangerTextBrush", "UiDangerSoftBrush",
                    "نص خطر 12345"));

            Button StyledButton(string styleKey, string content,
                bool enabled = true)
            {
                var button = new Button
                {
                    Content = content,
                    FontSize = 18,
                    FontWeight = FontWeights.Bold,
                    Width = 320,
                    Height = 52,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    IsEnabled = enabled,
                    Style = (Style)dictionary[styleKey],
                };
                return button;
            }

            Add("زر أساسي", 4.5,
                StyledButton("ShellPrimaryButtonStyle", "حفظ 12345"));
            Add("زر ثانوي", 4.5,
                StyledButton("ShellSecondaryButtonStyle", "إلغاء 12345"));
            Add("زر أساسي معطّل", 3.0,
                StyledButton("ShellPrimaryButtonStyle", "حفظ معطّل 12345",
                    enabled: false));

            TextBox Field(string foregroundKey, string backgroundKey,
                string text, bool enabled = true)
            {
                var box = new TextBox
                {
                    Text = text,
                    FontSize = 18,
                    FontWeight = FontWeights.Bold,
                    Width = 420,
                    Height = 48,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    IsEnabled = enabled,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 4, 10, 4),
                    VerticalContentAlignment = VerticalAlignment.Center,
                };
                box.SetResourceReference(
                    Control.ForegroundProperty, foregroundKey);
                box.SetResourceReference(
                    Control.BackgroundProperty, backgroundKey);
                box.SetResourceReference(
                    Control.BorderBrushProperty, "UiBorderStrongBrush");
                return box;
            }

            Add("حقل إدخال", 4.5,
                Field("UiTextBrush", "UiInputBackgroundBrush",
                    "قيمة حقل 12345"));
            Add("حقل معطّل", 3.0,
                Field("UiDisabledTextBrush", "UiSurfaceAltBrush",
                    "حقل معطّل 12345", enabled: false));

            var grid = new DataGrid
            {
                Width = 560,
                HorizontalAlignment = HorizontalAlignment.Left,
                AutoGenerateColumns = false,
                EnableRowVirtualization = false,
                SelectionMode = DataGridSelectionMode.Single,
                SelectionUnit = DataGridSelectionUnit.FullRow,
                RowHeight = 42,
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                ItemsSource = new[]
                {
                    new SampleRow { Name = "صف محدد", Amount = "12345" },
                    new SampleRow { Name = "صف عادي", Amount = "67890" },
                },
            };
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = "الاسم",
                Binding = new Binding(nameof(SampleRow.Name)),
                Width = 300,
            });
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = "المبلغ",
                Binding = new Binding(nameof(SampleRow.Amount)),
                Width = 200,
            });
            grid.SelectedIndex = 0;
            grid.Margin = new Thickness(8, 4, 8, 4);
            panel.Children.Add(grid);

            var results = new List<Measurement>();
            foreach (var (theme, palette) in new[]
            {
                ("فاتح", ThemeService.LightPalette),
                ("داكن", ThemeService.DarkPalette),
            })
            {
                ApplyPalette(dictionary, palette);
                panel.Measure(new Size(680, double.PositiveInfinity));
                panel.Arrange(new Rect(
                    0, 0, 680, panel.DesiredSize.Height));
                panel.UpdateLayout();

                var gridSamples = new List<(string, double,
                    FrameworkElement)>(samples);
                var header = FindVisualChild<DataGridColumnHeader>(grid)
                    ?? throw new InvalidOperationException(
                        "رأس الجدول لم يُبنَ في العيّنة المرسومة");
                var selectedRow = grid.ItemContainerGenerator
                    .ContainerFromIndex(0) as DataGridRow
                    ?? throw new InvalidOperationException(
                        "صف الجدول المحدد لم يُبنَ في العيّنة المرسومة");
                var plainRow = grid.ItemContainerGenerator
                    .ContainerFromIndex(1) as DataGridRow
                    ?? throw new InvalidOperationException(
                        "صف الجدول العادي لم يُبنَ في العيّنة المرسومة");
                gridSamples.Add(("رأس جدول", 7.0, header));
                gridSamples.Add(("خلية محددة", 4.5, selectedRow));
                gridSamples.Add(("خلية غير محددة", 7.0, plainRow));

                const double scale = 2.0;
                int width = (int)Math.Ceiling(panel.ActualWidth * scale);
                int height = (int)Math.Ceiling(panel.ActualHeight * scale);
                var bitmap = new RenderTargetBitmap(
                    width, height, 96 * scale, 96 * scale,
                    PixelFormats.Pbgra32);
                bitmap.Render(panel);
                var pixels = new byte[width * height * 4];
                bitmap.CopyPixels(pixels, width * 4, 0);

                foreach (var (name, floor, element) in gridSamples)
                {
                    Rect bounds = element.TransformToAncestor(panel)
                        .TransformBounds(new Rect(element.RenderSize));
                    results.Add(MeasureRegion(
                        theme, name, floor, bounds, scale,
                        pixels, width, height));
                }
            }
            return results;
        }

        // تبديل اللوحة على القاموس نفسه كما يفعل الثيم: قيمة
        // Color المرافقة إن وجدت (الفرشاة مربوطة بها Dynamic)،
        // وإلا لون الفرشاة في مكانها أو مدخل جديد للمفاتيح
        // القديمة غير المعرّفة في ShellStyles.
        private static void ApplyPalette(
            ResourceDictionary dictionary,
            IReadOnlyDictionary<string, string> palette)
        {
            foreach (var (key, hex) in palette)
            {
                var color = (Color)ColorConverter
                    .ConvertFromString(hex);
                if (dictionary.Contains(key + "Color"))
                    dictionary[key + "Color"] = color;
                else if (dictionary.Contains(key)
                         && dictionary[key] is SolidColorBrush brush
                         && !brush.IsFrozen)
                    brush.Color = color;
                else
                    dictionary[key] = new SolidColorBrush(color);
            }
        }

        private static Measurement MeasureRegion(
            string theme, string name, double floor, Rect bounds,
            double scale, byte[] pixels, int width, int height)
        {
            int x0 = Math.Max(0, (int)Math.Floor(bounds.X * scale));
            int y0 = Math.Max(0, (int)Math.Floor(bounds.Y * scale));
            int x1 = Math.Min(width,
                (int)Math.Ceiling((bounds.X + bounds.Width) * scale));
            int y1 = Math.Min(height,
                (int)Math.Ceiling((bounds.Y + bounds.Height) * scale));

            var counts = new Dictionary<int, int>();
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    int i = (y * width + x) * 4;
                    if (pixels[i + 3] < 250)
                        continue;
                    int rgb = (pixels[i + 2] << 16)
                        | (pixels[i + 1] << 8) | pixels[i];
                    counts[rgb] = counts.GetValueOrDefault(rgb) + 1;
                }
            if (counts.Count == 0)
                throw new InvalidOperationException(
                    $"{theme} | {name}: منطقة مرسومة فارغة");

            int background = counts
                .OrderByDescending(c => c.Value).First().Key;
            // النص: أعلى لون تباينًا ضد الخلفية بشرط حضور حقيقي
            // (≥ 8 بكسلات بمقياس ×2) حتى لا يفوز بكسل شارد.
            var foreground = counts
                .Where(c => c.Value >= 8)
                .OrderByDescending(c => Contrast(c.Key, background))
                .First().Key;
            return new Measurement(
                theme, name, Contrast(foreground, background), floor,
                Hex(foreground), Hex(background));
        }

        private static string Hex(int rgb) =>
            $"#{(rgb >> 16) & 0xFF:X2}{(rgb >> 8) & 0xFF:X2}"
            + $"{rgb & 0xFF:X2}";

        private static double Contrast(int a, int b)
        {
            double Luminance(int rgb)
            {
                double Channel(int shift)
                {
                    double c = ((rgb >> shift) & 0xFF) / 255.0;
                    return c <= 0.03928
                        ? c / 12.92
                        : Math.Pow((c + 0.055) / 1.055, 2.4);
                }
                return 0.2126 * Channel(16)
                    + 0.7152 * Channel(8)
                    + 0.0722 * Channel(0);
            }
            double x = Luminance(a), y = Luminance(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        private static T? FindVisualChild<T>(DependencyObject parent)
            where T : DependencyObject
        {
            int children = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < children; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                    return match;
                if (FindVisualChild<T>(child) is { } nested)
                    return nested;
            }
            return null;
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                && !File.Exists(Path.Combine(
                    dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }
    }
}
