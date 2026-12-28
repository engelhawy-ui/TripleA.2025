using System.Text.RegularExpressions;

namespace SimpleAccountingAppNew.Services.Plan4.CodeHealth
{
    /// <summary>
    /// قياس منطقي: الملف المنطقي يجمع الـpartials المرقّمة
    /// (Foo.01Bar.cs) وFoo.xaml.cs تحت جذع واحد، والكلاس
    /// المنطقي يجمع كل إعلانات partial لنفس الاسم الكامل
    /// (بما فيها ملفات لاحقة مثل Foo.Converters.cs) — فلا
    /// يخدع التقسيمُ الفيزيائيُّ الراتشتَ ولا يخفي كلاسًا
    /// ضخمًا موزعًا. الأنواع المحسوبة: class/interface/
    /// struct/record/enum (لا delegate). حجم الكلاس = أسطر
    /// الكود داخل مدى إعلانه؛ النوع المتداخل يُحسب وحده أيضًا
    /// ويبقى داخل مدى أبيه، فالمجموع ليس جمعًا للأنواع.
    /// المديول من المسار: Services/&lt;فرعي&gt; أو Services،
    /// و*.xaml.cs وViews = UI، وغيرها أول مقطع أو Root.
    /// </summary>
    public static class LogicalUnitMeasurer
    {
        internal sealed class TypeDecl
        {
            public string Name = "";
            public string Namespace = "";
            public string FullName = "";
            public int StartIndex;
            public int EndIndex;
            public int StartLine;
            public int EndLine;
            public int NetCodeLines;
        }

        internal sealed class ParsedFile
        {
            public string Path = "";
            public string Module = "";
            public LineCountsDto Lines = LineCountsDto.Zero;
            public string Sanitized = "";
            public List<TypeDecl> Types = new();
        }

        public static LineCountsDto CountLines(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            return Scan(text).Counts;
        }

        public static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("مسار فارغ", nameof(path));
            return path.Replace('\\', '/').TrimStart('/');
        }

        public static string ModuleOf(string relativePath)
        {
            string p = NormalizePath(relativePath);
            string[] seg = p.Split('/');
            if (p.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase)
                || seg[0] == "Views")
                return "UI";
            if (seg[0] == "Services")
                return seg.Length > 2 ? "Services/" + seg[1] : "Services";
            return seg.Length > 1 ? seg[0] : "Root";
        }

        /// <summary>مفتاح الملف المنطقي: مجلد + جذع بلا لاحقة partial.</summary>
        public static string LogicalFileKey(string relativePath)
        {
            string p = NormalizePath(relativePath);
            int slash = p.LastIndexOf('/');
            string dir = slash >= 0 ? p.Substring(0, slash + 1) : "";
            string name = slash >= 0 ? p.Substring(slash + 1) : p;
            if (name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - 3);
            if (name.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - 5);
            // Foo.01EntryForm / Foo.Designer / Foo.g / Foo.Partial
            name = Regex.Replace(name,
                @"\.(\d{2}[^.]*|Designer|g|Partial)$", "",
                RegexOptions.IgnoreCase);
            return dir + name;
        }

        public static IReadOnlyList<LogicalFileDto> MeasureFiles(
            IReadOnlyList<SourceFileDto> files) =>
            MeasureFiles(Parse(files));

        public static IReadOnlyList<LogicalClassDto> MeasureClasses(
            IReadOnlyList<SourceFileDto> files) =>
            MeasureClasses(Parse(files));

        internal static IReadOnlyList<LogicalFileDto> MeasureFiles(
            IReadOnlyList<ParsedFile> parsed) =>
            parsed.GroupBy(f => LogicalFileKey(f.Path), StringComparer.Ordinal)
                .Select(g => new LogicalFileDto(
                    g.Key,
                    // ملف منطقي فيه xaml.cs واجهة ولو باقيه partials جذرية
                    g.Any(f => f.Module == "UI") ? "UI"
                        : g.OrderBy(f => f.Path, StringComparer.Ordinal)
                            .First().Module,
                    g.Select(f => f.Path)
                        .OrderBy(p => p, StringComparer.Ordinal).ToList(),
                    g.Aggregate(LineCountsDto.Zero,
                        (acc, f) => acc.Plus(f.Lines))))
                .OrderBy(f => f.Key, StringComparer.Ordinal).ToList();

        internal static IReadOnlyList<LogicalClassDto> MeasureClasses(
            IReadOnlyList<ParsedFile> parsed) =>
            parsed.SelectMany(f => f.Types.Select(t => (File: f, Type: t)))
                .GroupBy(x => x.Type.FullName, StringComparer.Ordinal)
                .Select(g => new LogicalClassDto(
                    g.Key,
                    g.First().Type.Name,
                    g.First().Type.Namespace,
                    g.Select(x => x.File.Module).Distinct(StringComparer.Ordinal)
                        .OrderBy(m => m, StringComparer.Ordinal).ToList(),
                    g.Select(x => x.File.Path).Distinct(StringComparer.Ordinal)
                        .OrderBy(p => p, StringComparer.Ordinal).ToList(),
                    g.Count(),
                    g.Sum(x => x.Type.NetCodeLines),
                    g.Sum(x => x.Type.EndLine - x.Type.StartLine + 1)))
                .OrderBy(c => c.FullName, StringComparer.Ordinal).ToList();

        internal static IReadOnlyList<ParsedFile> Parse(
            IReadOnlyList<SourceFileDto> files)
        {
            if (files == null) throw new ArgumentNullException(nameof(files));
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<ParsedFile>();
            foreach (SourceFileDto dto in files)
            {
                if (dto == null || dto.Text == null)
                    throw new ArgumentException("DTO ملف ناقص", nameof(files));
                string path = NormalizePath(dto.RelativePath);
                if (!seen.Add(path))
                    throw new ArgumentException(
                        "مسار مكرر: " + path, nameof(files));
                ScanResult scan = Scan(dto.Text);
                result.Add(new ParsedFile
                {
                    Path = path,
                    Module = ModuleOf(path),
                    Lines = scan.Counts,
                    Sanitized = scan.Sanitized,
                    Types = FindTypes(scan),
                });
            }
            return result.OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        }

        // ---------- اكتشاف الأنواع على نص مُطهَّر ----------
        private static readonly Regex TypeRegex = new(
            @"\b(?:class|interface|struct|enum" +
            @"|record(?:\s+(?:class|struct))?)\s+" +
            @"(?!(?:void|int|string|bool|var|new|where|return)\b)" +
            @"([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Compiled);
        private static readonly Regex NamespaceRegex = new(
            @"\bnamespace\s+([A-Za-z_][A-Za-z0-9_.]*)",
            RegexOptions.Compiled);

        private static List<TypeDecl> FindTypes(ScanResult scan)
        {
            string s = scan.Sanitized;
            Match ns = NamespaceRegex.Match(s);
            string nsName = ns.Success ? ns.Groups[1].Value : "";
            var decls = new List<TypeDecl>();
            foreach (Match m in TypeRegex.Matches(s))
            {
                int open = -1, end = m.Index + m.Length;
                for (int i = end; i < s.Length; i++)
                {
                    if (s[i] == '{') { open = i; break; }
                    if (s[i] == ';') { end = i; break; }
                }
                if (open >= 0)
                {
                    int depth = 0;
                    end = s.Length - 1;
                    for (int i = open; i < s.Length; i++)
                    {
                        if (s[i] == '{') depth++;
                        else if (s[i] == '}' && --depth == 0) { end = i; break; }
                    }
                }
                int startLine = scan.LineOf(m.Index);
                int endLine = scan.LineOf(Math.Max(m.Index, end));
                int net = 0;
                for (int l = startLine; l <= endLine && l < scan.HasCode.Length; l++)
                    if (scan.HasCode[l]) net++;
                decls.Add(new TypeDecl
                {
                    Name = m.Groups[1].Value,
                    Namespace = nsName,
                    StartIndex = m.Index,
                    EndIndex = end,
                    StartLine = startLine,
                    EndLine = endLine,
                    NetCodeLines = net,
                });
            }
            // الاسم الكامل يشمل سلسلة الأب المتداخل حتى لا يتصادم
            // نوعان بنفس الاسم داخل أبوين مختلفين.
            foreach (TypeDecl d in decls)
            {
                var chain = new List<string> { d.Name };
                TypeDecl? parent = decls
                    .Where(o => !ReferenceEquals(o, d)
                        && o.StartIndex < d.StartIndex
                        && o.EndIndex > d.EndIndex)
                    .OrderBy(o => o.EndIndex - o.StartIndex)
                    .FirstOrDefault();
                while (parent != null)
                {
                    chain.Insert(0, parent.Name);
                    TypeDecl cur = parent;
                    parent = decls
                        .Where(o => !ReferenceEquals(o, cur)
                            && o.StartIndex < cur.StartIndex
                            && o.EndIndex > cur.EndIndex)
                        .OrderBy(o => o.EndIndex - o.StartIndex)
                        .FirstOrDefault();
                }
                d.FullName = (nsName.Length > 0 ? nsName + "." : "")
                    + string.Join(".", chain);
            }
            return decls;
        }

        // ---------- مسح: عدّ أسطر + تطهير تعليقات/نصوص ----------
        internal sealed class ScanResult
        {
            public string Sanitized = "";
            public bool[] HasCode = Array.Empty<bool>();
            public LineCountsDto Counts = LineCountsDto.Zero;
            private int[] _lineStarts = Array.Empty<int>();

            public int LineOf(int index)
            {
                int i = Array.BinarySearch(_lineStarts, index);
                return i >= 0 ? i : ~i - 1;
            }

            public void SetLineStarts(int[] starts) => _lineStarts = starts;
        }

        private enum State { Normal, Line, Block, Str, Verbatim, Chr, Raw }

        internal static ScanResult Scan(string text)
        {
            int lineCount = text.Length == 0 ? 0
                : text.Count(c => c == '\n')
                    + (text.EndsWith("\n", StringComparison.Ordinal) ? 0 : 1);
            var hasCode = new bool[lineCount];
            var hasComment = new bool[lineCount];
            var starts = new List<int> { 0 };
            char[] san = text.ToCharArray();
            var state = State.Normal;
            int line = 0, rawQuotes = 0;

            void Blank(int i) { if (san[i] != '\n') san[i] = ' '; }

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                char next = i + 1 < text.Length ? text[i + 1] : '\0';
                if (c == '\n')
                {
                    line++;
                    starts.Add(i + 1);
                    if (state == State.Line) state = State.Normal;
                    continue;
                }
                switch (state)
                {
                    case State.Normal:
                        if (c == '/' && next == '/')
                        { state = State.Line; hasComment[line] = true; Blank(i); }
                        else if (c == '/' && next == '*')
                        { state = State.Block; hasComment[line] = true; Blank(i); }
                        else if (c == '"')
                        {
                            hasCode[line] = true; Blank(i);
                            int run = 1;
                            while (i + run < text.Length
                                && text[i + run] == '"') run++;
                            bool verbatim = (i > 0 && text[i - 1] == '@')
                                || (i > 1 && text[i - 2] == '@'
                                    && text[i - 1] == '$');
                            if (run >= 3)
                            {
                                state = State.Raw; rawQuotes = run;
                                for (int k = 1; k < run; k++) Blank(i + k);
                                i += run - 1;
                            }
                            else state = verbatim ? State.Verbatim : State.Str;
                        }
                        else if (c == '\'')
                        { state = State.Chr; hasCode[line] = true; Blank(i); }
                        else if (!char.IsWhiteSpace(c)) hasCode[line] = true;
                        break;
                    case State.Line:
                        hasComment[line] = true; Blank(i); break;
                    case State.Block:
                        hasComment[line] = true; Blank(i);
                        if (c == '*' && next == '/')
                        { Blank(i + 1); i++; state = State.Normal; }
                        break;
                    case State.Str:
                    case State.Chr:
                        if (!char.IsWhiteSpace(c)) hasCode[line] = true;
                        Blank(i);
                        if (c == '\\' && next != '\n' && next != '\0')
                        { Blank(i + 1); i++; }
                        else if ((state == State.Str && c == '"')
                            || (state == State.Chr && c == '\''))
                            state = State.Normal;
                        break;
                    case State.Verbatim:
                        if (!char.IsWhiteSpace(c)) hasCode[line] = true;
                        Blank(i);
                        if (c == '"' && next == '"') { Blank(i + 1); i++; }
                        else if (c == '"') state = State.Normal;
                        break;
                    case State.Raw:
                        if (!char.IsWhiteSpace(c)) hasCode[line] = true;
                        Blank(i);
                        if (c == '"')
                        {
                            int run = 1;
                            while (i + run < text.Length
                                && text[i + run] == '"') run++;
                            if (run >= rawQuotes)
                            {
                                for (int k = 1; k < run; k++) Blank(i + k);
                                i += run - 1;
                                state = State.Normal;
                            }
                        }
                        break;
                }
            }

            int blank = 0, commentOnly = 0, net = 0;
            for (int l = 0; l < lineCount; l++)
            {
                if (hasCode[l]) net++;
                else if (hasComment[l]) commentOnly++;
                else blank++;
            }
            var result = new ScanResult
            {
                Sanitized = new string(san),
                HasCode = hasCode,
                Counts = new LineCountsDto(lineCount, blank, commentOnly, net),
            };
            result.SetLineStarts(starts.ToArray());
            return result;
        }
    }
}
