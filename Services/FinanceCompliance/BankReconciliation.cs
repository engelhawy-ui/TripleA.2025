using System.Globalization;
using System.Text;

namespace SimpleAccountingAppNew.Services.FinanceCompliance
{
    /// <summary>
    /// سطر كشف بنك مستورد. اتفاقية الإشارة موحدة في كل الأساس:
    /// الموجب وارد/دائن (يزيد رصيد البنك)، والسالب منصرف/مدين.
    /// </summary>
    public sealed record BankStatementLine(
        int LineNumber,
        DateOnly Date,
        decimal SignedAmount,
        string? Reference,
        string Description,
        decimal? Balance)
    {
        /// <summary>بصمة حتمية لكشف إعادة استيراد السطر نفسه.</summary>
        public string Fingerprint =>
            string.Join("|",
                Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                FinanceComplianceMoney.Round2(SignedAmount)
                    .ToString("0.00", CultureInfo.InvariantCulture),
                BankReconciliationLogic.NormalizeReference(Reference),
                Description.Trim().ToUpperInvariant());
    }

    /// <summary>قيد دفتري مرشح للمطابقة، بالإشارة نفسها أعلاه.</summary>
    public sealed record BankLedgerEntry(
        string Id,
        DateOnly Date,
        decimal SignedAmount,
        string? Reference,
        string Description);

    /// <summary>نتيجة استيراد CSV: أسطر سليمة + أخطاء عربية برقم السطر.</summary>
    public sealed record BankCsvImportResult(
        IReadOnlyList<BankStatementLine> Lines,
        IReadOnlyList<string> Errors,
        IReadOnlyList<string> Warnings,
        char Delimiter)
    {
        public bool IsSuccess => Errors.Count == 0;
    }

    /// <summary>
    /// خيارات المطابقة. المبلغ مطابق للقرش دائمًا — لا تسامح
    /// مبلغيًا يخفي رسومًا أو فروقًا؛ التسامح في التاريخ فقط.
    /// </summary>
    public sealed record BankReconciliationOptions(
        int DateToleranceDays = 3);

    /// <summary>مطابقة واحدة مع درجتها وسببها بالعربية.</summary>
    public sealed record BankMatch(
        BankStatementLine Statement,
        BankLedgerEntry Ledger,
        int Tier,
        int DateDifferenceDays,
        bool IsAmbiguous,
        string ReasonArabic);

    /// <summary>
    /// نتيجة المطابقة كاملة: المطابق، وغير المطابق من الطرفين،
    /// والفروق. Difference = مجموع الكشف − مجموع الدفتر،
    /// وUnmatchedDifference يساويه لأن كل مطابقة بمبلغ مساوٍ.
    /// </summary>
    public sealed record BankReconciliationResult(
        IReadOnlyList<BankMatch> Matches,
        IReadOnlyList<BankStatementLine> UnmatchedStatement,
        IReadOnlyList<BankLedgerEntry> UnmatchedLedger,
        decimal StatementTotal,
        decimal LedgerTotal,
        decimal Difference,
        decimal UnmatchedDifference,
        int AmbiguousCount,
        decimal? ExpectedClosingBalance,
        decimal? ClosingBalanceVariance)
    {
        public bool IsFullyMatched =>
            UnmatchedStatement.Count == 0 && UnmatchedLedger.Count == 0
            && AmbiguousCount == 0
            && (ClosingBalanceVariance ?? 0m) == 0m;
    }

    /// <summary>قرار قفل شهر مع أسباب الرفض بالعربية.</summary>
    public sealed record MonthCloseDecision(
        bool Allowed, IReadOnlyList<string> ReasonsArabic);

    /// <summary>
    /// استيراد كشف بنك CSV بعناوين عربية أو إنجليزية.
    /// الفاصل يُكتشف من سطر العناوين (فاصلة/فاصلة منقوطة/تاب)،
    /// وتُدعم الحقول المقتبسة والأرقام العربية (٠-٩) وفواصل
    /// الآلاف والعملة والأقواس للسالب، وتواريخ ISO وdd/MM/yyyy
    /// وأسماء الشهور العربية والإنجليزية. سطر خاطئ لا يوقف
    /// الاستيراد: يُسجَّل خطؤه برقمه ويُستكمل الباقي.
    /// </summary>
    public static class BankStatementCsvParser
    {
        private enum Column { Date, Description, Reference, Debit, Credit, Amount, Balance }

        private static readonly (Column Kind, string[] Names)[] HeaderNames =
        {
            (Column.Date, new[]
            {
                "date", "transaction date", "value date", "posting date",
                "التاريخ", "تاريخ العملية", "تاريخ القيمة", "تاريخ الحركة"
            }),
            (Column.Description, new[]
            {
                "description", "details", "narrative", "particulars",
                "البيان", "الوصف", "التفاصيل", "بيان العملية"
            }),
            (Column.Reference, new[]
            {
                "reference", "ref", "reference number", "transaction id",
                "cheque number", "check number",
                "المرجع", "رقم المرجع", "رقم العملية", "رقم الشيك"
            }),
            (Column.Debit, new[]
            {
                "debit", "withdrawal", "money out", "paid out",
                "مدين", "سحب", "منصرف", "المسحوب"
            }),
            (Column.Credit, new[]
            {
                "credit", "deposit", "money in", "paid in",
                "دائن", "إيداع", "وارد", "المودع"
            }),
            (Column.Amount, new[]
            {
                "amount", "signed amount", "transaction amount",
                "المبلغ", "القيمة", "مبلغ العملية"
            }),
            (Column.Balance, new[]
            {
                "balance", "running balance", "closing balance",
                "الرصيد", "رصيد الحساب"
            })
        };

        public static BankCsvImportResult Parse(string csv)
        {
            var errors = new List<string>();
            var warnings = new List<string>();
            var lines = new List<BankStatementLine>();

            if (string.IsNullOrWhiteSpace(csv))
            {
                errors.Add("ملف كشف البنك فارغ — اختر ملف CSV به عناوين وحركات.");
                return new BankCsvImportResult(lines, errors, warnings, ',');
            }

            string text = csv.TrimStart('\uFEFF');
            char delimiter = DetectDelimiter(text);
            var records = SplitRecords(text, delimiter)
                .Where(r => r.Fields.Any(f => !string.IsNullOrWhiteSpace(f)))
                .ToList();
            if (records.Count == 0)
            {
                errors.Add("ملف كشف البنك فارغ — اختر ملف CSV به عناوين وحركات.");
                return new BankCsvImportResult(lines, errors, warnings, delimiter);
            }

            var columns = MapHeaders(records[0].Fields);
            if (!columns.ContainsKey(Column.Date))
                errors.Add("عمود التاريخ غير موجود في عناوين الكشف (Date / التاريخ).");
            if (!columns.ContainsKey(Column.Amount)
                && !columns.ContainsKey(Column.Debit)
                && !columns.ContainsKey(Column.Credit))
                errors.Add(
                    "عمود المبلغ غير موجود في عناوين الكشف " +
                    "(Amount أو Debit/Credit / المبلغ أو مدين/دائن).");
            if (errors.Count > 0)
                return new BankCsvImportResult(lines, errors, warnings, delimiter);

            string Cell(List<string> fields, Column kind) =>
                columns.TryGetValue(kind, out int index) && index < fields.Count
                    ? fields[index].Trim()
                    : string.Empty;

            foreach (var (lineNumber, fields) in records.Skip(1))
            {
                if (!TryParseDate(Cell(fields, Column.Date), out DateOnly date))
                {
                    errors.Add(
                        $"السطر {lineNumber}: التاريخ «{Cell(fields, Column.Date)}» غير مفهوم.");
                    continue;
                }

                if (!TryResolveAmount(fields, columns, Cell,
                        out decimal amount, out string amountError))
                {
                    errors.Add($"السطر {lineNumber}: {amountError}");
                    continue;
                }

                decimal? balance = null;
                string balanceText = Cell(fields, Column.Balance);
                if (balanceText.Length > 0)
                {
                    if (!TryParseDecimal(balanceText, out decimal parsedBalance))
                    {
                        errors.Add(
                            $"السطر {lineNumber}: الرصيد «{balanceText}» غير مفهوم.");
                        continue;
                    }
                    balance = FinanceComplianceMoney.Round2(parsedBalance);
                }

                string reference = Cell(fields, Column.Reference);
                lines.Add(new BankStatementLine(
                    lineNumber, date, FinanceComplianceMoney.Round2(amount),
                    reference.Length == 0 ? null : reference,
                    Cell(fields, Column.Description), balance));
            }

            foreach (var group in lines.GroupBy(l => l.Fingerprint)
                         .Where(g => g.Count() > 1))
            {
                warnings.Add(
                    "تكرار محتمل: أسطر كشف متطابقة في التاريخ والمبلغ " +
                    "والمرجع والبيان بأرقام " +
                    string.Join("، ", group.Select(l => l.LineNumber)) +
                    " — تأكد أنها ليست إعادة استيراد.");
            }

            return new BankCsvImportResult(lines, errors, warnings, delimiter);
        }

        private static bool TryResolveAmount(
            List<string> fields,
            Dictionary<Column, int> columns,
            Func<List<string>, Column, string> cell,
            out decimal amount, out string error)
        {
            amount = 0m;
            error = string.Empty;
            // عمود مبلغ موقّع حاضر يغلب مدين/دائن إن اجتمعا.
            string amountText = cell(fields, Column.Amount);
            if (amountText.Length > 0)
            {
                if (!TryParseDecimal(amountText, out amount))
                {
                    error = $"المبلغ «{amountText}» غير مفهوم.";
                    return false;
                }
                return true;
            }

            string debitText = cell(fields, Column.Debit);
            string creditText = cell(fields, Column.Credit);
            decimal debit = 0m, credit = 0m;
            if (debitText.Length > 0 && !TryParseDecimal(debitText, out debit))
            {
                error = $"المدين «{debitText}» غير مفهوم.";
                return false;
            }
            if (creditText.Length > 0 && !TryParseDecimal(creditText, out credit))
            {
                error = $"الدائن «{creditText}» غير مفهوم.";
                return false;
            }
            if (debit == 0m && credit == 0m)
            {
                error = "لا مبلغ في السطر (مدين ودائن فارغان).";
                return false;
            }
            if (debit != 0m && credit != 0m)
            {
                error = "المدين والدائن ممتلئان معًا في سطر واحد — راجع الكشف.";
                return false;
            }
            // المدين منصرف سالب والدائن وارد موجب، بقيم مطلقة من الكشف.
            amount = credit != 0m ? Math.Abs(credit) : -Math.Abs(debit);
            return true;
        }

        /// <summary>
        /// تحليل مبلغ: أرقام عربية، فواصل آلاف، فاصلة عشرية
        /// (عند وجود نقطة وفاصلة فالأخيرة هي العشرية)، أقواس
        /// أو شرطة أخيرة للسالب، ولاحقة عملة تُتجاهل.
        /// </summary>
        public static bool TryParseDecimal(string text, out decimal value)
        {
            value = 0m;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = NormalizeDigits(text.Trim())
                .Replace("\u066C", "")          // فاصلة آلاف عربية
                .Replace(" ", "")
                .Replace("\u00A0", "");
            foreach (string currency in new[]
                     { "EGP", "LE", "ج.م.", "ج.م", "جنيه", "ر.س" })
                s = s.Replace(currency, "", StringComparison.OrdinalIgnoreCase);

            bool negative = false;
            if (s.StartsWith("(", StringComparison.Ordinal)
                && s.EndsWith(")", StringComparison.Ordinal))
            {
                negative = true;
                s = s[1..^1];
            }
            if (s.EndsWith("-", StringComparison.Ordinal))
            {
                negative = true;
                s = s[..^1];
            }
            s = s.Replace("\u066B", ".");       // فاصلة عشرية عربية

            int lastDot = s.LastIndexOf('.');
            int lastComma = s.LastIndexOf(',');
            if (lastDot >= 0 && lastComma >= 0)
            {
                // الأخير هو الفاصل العشري والآخر للآلاف.
                if (lastComma > lastDot)
                    s = s.Replace(".", "").Replace(',', '.');
                else
                    s = s.Replace(",", "");
            }
            else if (lastComma >= 0)
            {
                int digitsAfter = s.Length - lastComma - 1;
                bool singleComma = s.IndexOf(',') == lastComma;
                // 1234,56 عشرية؛ 1,234 آلاف؛ وتعدد الفواصل آلاف.
                s = singleComma && digitsAfter is 1 or 2
                    ? s.Replace(',', '.')
                    : s.Replace(",", "");
            }

            if (!decimal.TryParse(s,
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out value))
                return false;
            if (negative) value = -Math.Abs(value);
            return true;
        }

        /// <summary>
        /// تحليل تاريخ: ISO أولًا ثم يوم/شهر/سنة (المصري)،
        /// وأسماء شهور عربية وإنجليزية. لا يُخمَّن شهر/يوم أمريكي.
        /// </summary>
        public static bool TryParseDate(string text, out DateOnly date)
        {
            date = default;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = NormalizeDigits(text.Trim());
            // إسقاط وقت ملحق إن وجد (2026-01-05 10:30).
            int space = s.IndexOf(' ');
            if (space > 0 && s[..space].Any(char.IsDigit)
                && s[(space + 1)..].Contains(':'))
                s = s[..space];

            string[] formats =
            {
                "yyyy-MM-dd", "yyyy/MM/dd", "yyyy.MM.dd",
                "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy",
                "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yy",
                "dd MMM yyyy", "d MMM yyyy", "MMM dd yyyy"
            };
            if (DateOnly.TryParseExact(s, formats,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out date))
                return true;

            // أسماء شهور عربية: 5 يناير 2026
            string[] arabicMonths =
            {
                "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
                "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
            };
            for (int i = 0; i < arabicMonths.Length; i++)
            {
                if (!s.Contains(arabicMonths[i])) continue;
                string replaced = s.Replace(arabicMonths[i], (i + 1).ToString(
                    CultureInfo.InvariantCulture));
                return DateOnly.TryParseExact(replaced,
                    new[] { "d M yyyy", "dd MM yyyy", "yyyy M d" },
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out date);
            }
            return false;
        }

        private static string NormalizeDigits(string s)
        {
            var builder = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                builder.Append(c switch
                {
                    >= '\u0660' and <= '\u0669' => (char)('0' + (c - '\u0660')),
                    >= '\u06F0' and <= '\u06F9' => (char)('0' + (c - '\u06F0')),
                    _ => c
                });
            }
            return builder.ToString();
        }

        private static char DetectDelimiter(string text)
        {
            string firstLine = text.Split('\n')[0];
            bool inQuotes = false;
            int commas = 0, semicolons = 0, tabs = 0;
            foreach (char c in firstLine)
            {
                if (c == '"') inQuotes = !inQuotes;
                else if (!inQuotes && c == ',') commas++;
                else if (!inQuotes && c == ';') semicolons++;
                else if (!inQuotes && c == '\t') tabs++;
            }
            if (tabs >= semicolons && tabs >= commas && tabs > 0) return '\t';
            return semicolons > commas ? ';' : ',';
        }

        private static List<(int LineNumber, List<string> Fields)> SplitRecords(
            string text, char delimiter)
        {
            var records = new List<(int, List<string>)>();
            var fields = new List<string>();
            var field = new StringBuilder();
            bool inQuotes = false;
            int lineNumber = 1;
            int recordStartLine = 1;

            void EndField()
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            void EndRecord()
            {
                EndField();
                records.Add((recordStartLine, fields));
                fields = new List<string>();
            }

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            field.Append('"');
                            i++;
                        }
                        else inQuotes = false;
                    }
                    else
                    {
                        if (c == '\n') lineNumber++;
                        field.Append(c);
                    }
                }
                else if (c == '"' && field.Length == 0)
                {
                    inQuotes = true;
                }
                else if (c == delimiter)
                {
                    EndField();
                }
                else if (c == '\r')
                {
                    // يُعالج مع \n التالي أو وحده.
                    if (i + 1 >= text.Length || text[i + 1] != '\n')
                    {
                        EndRecord();
                        lineNumber++;
                        recordStartLine = lineNumber;
                    }
                }
                else if (c == '\n')
                {
                    EndRecord();
                    lineNumber++;
                    recordStartLine = lineNumber;
                }
                else field.Append(c);
            }
            if (field.Length > 0 || fields.Count > 0) EndRecord();
            return records;
        }

        private static Dictionary<Column, int> MapHeaders(List<string> headers)
        {
            var map = new Dictionary<Column, int>();
            for (int i = 0; i < headers.Count; i++)
            {
                string normalized = NormalizeHeader(headers[i]);
                foreach (var (kind, names) in HeaderNames)
                {
                    if (map.ContainsKey(kind)) continue;
                    if (names.Any(n => NormalizeHeader(n) == normalized))
                        map[kind] = i;
                }
            }
            return map;
        }

        private static string NormalizeHeader(string header)
        {
            string s = header.Trim().ToLowerInvariant()
                .Replace("_", " ").Replace("-", " ").Replace("\u0640", "");
            // توحيد صور الألف والتاء المربوطة حتى لا يفشل عنوان صحيح.
            s = s.Replace('إ', 'ا').Replace('أ', 'ا').Replace('آ', 'ا')
                 .Replace('ة', 'ه').Replace('ى', 'ي');
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            return s.Trim();
        }
    }

    /// <summary>
    /// مطابقة بنك حتمية: كل زوج مرشح يُرتَّب بدرجة ثابتة ثم
    /// يُسند جشعًا بهذا الترتيب، فالنتيجة نفسها مهما كان ترتيب
    /// الإدخال. الدرجات: 1 مرجع+مبلغ+تاريخ، 2 مرجع+مبلغ داخل
    /// سماح التاريخ، 3 مبلغ+تاريخ بلا مرجع متعارض، 4 مبلغ
    /// داخل السماح بلا مرجع متعارض. مرجعان مختلفان لا يتطابقان
    /// أبدًا بمجرد المبلغ. التعادل التام يُعلَّم غامضًا ولا
    /// يُخفى، ويمنع قفل الشهر حتى يُحسم يدويًا لاحقًا.
    /// </summary>
    public static class BankReconciliationLogic
    {
        /// <summary>توحيد مرجع للمقارنة: بلا مسافات/شرطات، حروف كبيرة.</summary>
        public static string NormalizeReference(string? reference)
        {
            if (string.IsNullOrWhiteSpace(reference)) return string.Empty;
            var builder = new StringBuilder(reference.Length);
            foreach (char c in reference.Trim())
            {
                if (c is ' ' or '-' or '_' or '/') continue;
                builder.Append(char.ToUpperInvariant(c));
            }
            return builder.ToString();
        }

        public static BankReconciliationResult Reconcile(
            IReadOnlyList<BankStatementLine> statement,
            IReadOnlyList<BankLedgerEntry> ledger,
            BankReconciliationOptions? options = null,
            decimal? openingBalance = null,
            decimal? closingBalance = null)
        {
            options ??= new BankReconciliationOptions();
            if (options.DateToleranceDays is < 0 or > 31)
                throw new ArgumentOutOfRangeException(
                    nameof(options), "سماح فرق التاريخ بين 0 و31 يومًا.");
            if (ledger.GroupBy(e => e.Id, StringComparer.Ordinal)
                      .Any(g => g.Count() > 1))
                throw new ArgumentException(
                    "معرفات قيود الدفتر مكررة — المطابقة الحتمية تحتاج معرفًا فريدًا لكل قيد.",
                    nameof(ledger));

            var candidates = new List<Candidate>();
            foreach (var line in statement)
            foreach (var entry in ledger)
            {
                if (FinanceComplianceMoney.Round2(line.SignedAmount)
                    != FinanceComplianceMoney.Round2(entry.SignedAmount))
                    continue;
                int dateDiff = Math.Abs(line.Date.DayNumber - entry.Date.DayNumber);
                string lineRef = NormalizeReference(line.Reference);
                string entryRef = NormalizeReference(entry.Reference);
                bool bothRefs = lineRef.Length > 0 && entryRef.Length > 0;
                bool refsEqual = bothRefs && lineRef == entryRef;

                int? tier =
                    refsEqual && dateDiff == 0 ? 1 :
                    refsEqual && dateDiff <= options.DateToleranceDays ? 2 :
                    !bothRefs && dateDiff == 0 ? 3 :
                    !bothRefs && dateDiff <= options.DateToleranceDays ? 4 :
                    null;
                if (tier.HasValue)
                    candidates.Add(new Candidate(line, entry, tier.Value, dateDiff));
            }

            // غموض: مرشح آخر بنفس الدرجة وفرق التاريخ لأي من الطرفين.
            bool IsAmbiguous(Candidate c) => candidates.Any(other =>
                !ReferenceEquals(other, c)
                && other.Tier == c.Tier
                && other.DateDiff == c.DateDiff
                && (ReferenceEquals(other.Statement, c.Statement)
                    || other.Ledger.Id == c.Ledger.Id));

            var ordered = candidates
                .OrderBy(c => c.Tier)
                .ThenBy(c => c.DateDiff)
                .ThenBy(c => c.Statement.Date)
                .ThenBy(c => c.Statement.LineNumber)
                .ThenBy(c => c.Ledger.Date)
                .ThenBy(c => c.Ledger.Id, StringComparer.Ordinal)
                .ToList();

            // الهوية بالمرجع: رقم سطر مكرر من استيرادين لا يدمج سطرين.
            var usedStatement = new HashSet<BankStatementLine>(
                ReferenceEqualityComparer.Instance);
            var usedLedger = new HashSet<string>(StringComparer.Ordinal);
            var matches = new List<BankMatch>();
            foreach (var candidate in ordered)
            {
                if (usedStatement.Contains(candidate.Statement)
                    || usedLedger.Contains(candidate.Ledger.Id))
                    continue;
                usedStatement.Add(candidate.Statement);
                usedLedger.Add(candidate.Ledger.Id);
                matches.Add(new BankMatch(
                    candidate.Statement, candidate.Ledger,
                    candidate.Tier, candidate.DateDiff,
                    IsAmbiguous(candidate), ReasonFor(candidate.Tier)));
            }

            var unmatchedStatement = statement
                .Where(l => !usedStatement.Contains(l))
                .OrderBy(l => l.Date).ThenBy(l => l.LineNumber).ToList();
            var unmatchedLedger = ledger
                .Where(e => !usedLedger.Contains(e.Id))
                .OrderBy(e => e.Date)
                .ThenBy(e => e.Id, StringComparer.Ordinal).ToList();

            decimal statementTotal = FinanceComplianceMoney.Round2(
                statement.Sum(l => l.SignedAmount));
            decimal ledgerTotal = FinanceComplianceMoney.Round2(
                ledger.Sum(e => e.SignedAmount));
            decimal unmatchedDifference = FinanceComplianceMoney.Round2(
                unmatchedStatement.Sum(l => l.SignedAmount)
                - unmatchedLedger.Sum(e => e.SignedAmount));

            decimal? expectedClosing = openingBalance.HasValue
                ? FinanceComplianceMoney.Round2(openingBalance.Value + statementTotal)
                : null;
            decimal? closingVariance =
                expectedClosing.HasValue && closingBalance.HasValue
                    ? FinanceComplianceMoney.Round2(
                        closingBalance.Value - expectedClosing.Value)
                    : null;

            return new BankReconciliationResult(
                matches, unmatchedStatement, unmatchedLedger,
                statementTotal, ledgerTotal,
                FinanceComplianceMoney.Round2(statementTotal - ledgerTotal),
                unmatchedDifference,
                matches.Count(m => m.IsAmbiguous),
                expectedClosing, closingVariance);
        }

        /// <summary>
        /// منع قفل شهر قبل مطابقة بنكه: لا كشف مستورد، أو غير
        /// مطابق من أي طرف داخل الشهر، أو مطابقة غامضة، أو فرق
        /// رصيد إقفال — كلها موانع. شهر بلا حركات يحتاج تأكيدًا
        /// صريحًا أن الكشف فارغ، فالصمت لا يعني المطابقة.
        /// </summary>
        public static MonthCloseDecision EvaluateMonthClose(
            int year, int month,
            BankReconciliationResult? result,
            bool statementImported,
            bool emptyStatementConfirmed = false)
        {
            var reasons = new List<string>();
            if (month is < 1 or > 12)
            {
                reasons.Add("الشهر غير صالح.");
                return new MonthCloseDecision(false, reasons);
            }
            var period = TaxPeriodRange.ForMonth(year, month);

            if (!statementImported || result == null)
            {
                reasons.Add(
                    $"كشف بنك {period.Label} غير مستورد بعد — " +
                    "لا قفل قبل المطابقة البنكية.");
                return new MonthCloseDecision(false, reasons);
            }

            int unmatchedStatement = result.UnmatchedStatement
                .Count(l => period.Contains(l.Date));
            int unmatchedLedger = result.UnmatchedLedger
                .Count(e => period.Contains(e.Date));
            int ambiguous = result.Matches
                .Count(m => m.IsAmbiguous && period.Contains(m.Statement.Date));
            bool hasStatementLines =
                result.Matches.Any(m => period.Contains(m.Statement.Date))
                || unmatchedStatement > 0;

            if (!hasStatementLines && !emptyStatementConfirmed)
                reasons.Add(
                    $"لا حركات كشف في {period.Label} — " +
                    "أكّد صراحة أن كشف الشهر فارغ قبل القفل.");
            if (unmatchedStatement > 0)
                reasons.Add(
                    $"{unmatchedStatement} سطر كشف غير مطابق في {period.Label} — " +
                    "سجّله أو علّله قبل القفل.");
            if (unmatchedLedger > 0)
                reasons.Add(
                    $"{unmatchedLedger} قيد دفتري غير مطابق في {period.Label} — " +
                    "تحقق من ظهوره بالبنك قبل القفل.");
            if (ambiguous > 0)
                reasons.Add(
                    $"{ambiguous} مطابقة غامضة متعادلة في {period.Label} — " +
                    "احسمها يدويًا قبل القفل.");
            if ((result.ClosingBalanceVariance ?? 0m) != 0m)
                reasons.Add(
                    "فرق رصيد إقفال الكشف عن المتوقع " +
                    result.ClosingBalanceVariance!.Value.ToString(
                        "0.00", CultureInfo.InvariantCulture) +
                    " — لا قفل مع فرق رصيد.");

            return new MonthCloseDecision(reasons.Count == 0, reasons);
        }

        private static string ReasonFor(int tier) => tier switch
        {
            1 => "مرجع ومبلغ وتاريخ مطابقون",
            2 => "مرجع ومبلغ مطابقان وتاريخ داخل السماح",
            3 => "مبلغ وتاريخ مطابقان بلا مرجع متعارض",
            _ => "مبلغ مطابق وتاريخ داخل السماح بلا مرجع متعارض"
        };

        private sealed record Candidate(
            BankStatementLine Statement,
            BankLedgerEntry Ledger,
            int Tier,
            int DateDiff);
    }
}
