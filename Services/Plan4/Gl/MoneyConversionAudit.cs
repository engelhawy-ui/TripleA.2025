using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — مهمة 45: تقرير فروق تحويل أعمدة المال
    /// (REAL/double/NUMERIC-affinity) إلى decimal مضبوط
    /// (TEXT في SQLite) قبل أي تحويل، وبوابات التحويل الآمن.
    ///
    /// قواعد صارمة:
    /// - لا تحويل هنا ولا كتابة: قراءة قيم مصرّحة من المستدعي
    ///   (على نسخة، لا قاعدة حية) وحكم فقط.
    /// - قاعدة التقريب المقترحة AwayFromZero على مقياس
    ///   العمود المعلن، وهي مقترح يحتاج توقيع سند/الباشمهندس
    ///   (مهمة 3) قبل التنفيذ؛ تقريب SQL في SQLite ليس
    ///   AwayFromZero عند الحدود فلا يُحكم به.
    /// - الفرق الكلي يجب أن يقع داخل حد التفسير النظري:
    ///   عدد الصفوف دون المقياس × نصف وحدة المقياس. تجاوزه
    ///   يعني أن القيم ليست كسور تمثيل فقط بل بيانات تحتاج
    ///   تفسيرًا، فيُرفض التحويل ولا يُسوّى صامتًا.
    /// - قيمة double تُحوَّل (decimal)double (15 رقمًا معنويًا)
    ///   ثم تُقرَّب للمقياس؛ NaN/Infinity رفض صريح.
    /// </summary>
    public enum MoneyConversionVerdict
    {
        /// <summary>لا كسور دون المقياس: التحويل بلا أي تغيير رقم.</summary>
        CleanNoChange,
        /// <summary>كسور تمثيل وفرقها داخل حد التفسير: يحتاج عرضًا واعتمادًا.</summary>
        ExplainableNeedsApproval,
        /// <summary>الفرق يتجاوز حد التفسير: رفض حتى يُفسَّر مصدره.</summary>
        RejectExceedsBound,
        /// <summary>قيم غير صالحة (NaN/Infinity/مقياس خاطئ): رفض.</summary>
        Invalid
    }

    /// <summary>تقرير فروق عمود واحد قبل التحويل.</summary>
    public sealed record MoneyColumnConversionReport(
        string Table,
        string Column,
        int Scale,
        int RowsTotal,
        int RowsNull,
        int SubScaleRows,
        decimal SumBefore,
        decimal SumAfter,
        decimal Delta,
        decimal MaxRowDeviation,
        decimal ExplainableBound,
        MoneyConversionVerdict Verdict,
        IReadOnlyList<string> Errors)
    {
        /// <summary>بصمة محتوى تربط التقرير بأرقامه.</summary>
        public string Fingerprint => MoneyConversionAudit.FingerprintOf(this);
    }

    /// <summary>
    /// بوابات تنفيذ تحويل عمود/مجموعة أعمدة مال. كلها إلزامية؛
    /// غياب واحدة يمنع التنفيذ ويُذكر باسمها، فلا تحويل
    /// «سريع» على بيانات حقيقية بلا نسخة مجربة واعتماد.
    /// </summary>
    public sealed record MoneyConversionGates(
        bool BackupRestoreTested,
        bool AllDevicesSameVersion,
        bool SyncStoppedDuringConversion,
        bool DiffReportPresented,
        bool SanadReviewed,
        bool OwnerApproved,
        bool RoundingRuleSigned)
    {
        public IReadOnlyList<string> Missing
        {
            get
            {
                var missing = new List<string>();
                if (!BackupRestoreTested)
                    missing.Add("نسخة احتياطية مجربة الاستعادة");
                if (!AllDevicesSameVersion)
                    missing.Add("كل الأجهزة على نفس الإصدار");
                if (!SyncStoppedDuringConversion)
                    missing.Add("إيقاف المزامنة أثناء التحويل");
                if (!DiffReportPresented)
                    missing.Add("عرض تقرير الفروق");
                if (!SanadReviewed)
                    missing.Add("مراجعة سند");
                if (!OwnerApproved)
                    missing.Add("اعتماد الباشمهندس");
                if (!RoundingRuleSigned)
                    missing.Add("توقيع قاعدة التقريب والمقياس");
                return missing;
            }
        }

        public bool CanConvert => Missing.Count == 0;
    }

    public static class MoneyConversionAudit
    {
        /// <summary>قاعدة التقريب المقترحة لكل تحويل مال.</summary>
        public const MidpointRounding Rounding =
            MidpointRounding.AwayFromZero;

        public static decimal RoundToScale(decimal value, int scale) =>
            Math.Round(value, scale, Rounding);

        /// <summary>
        /// تحليل قيم عمود decimal مقروءة من تخزين عائم
        /// (REAL أو NUMERIC-affinity) على مقياسه المعلن.
        /// </summary>
        public static MoneyColumnConversionReport AnalyzeDecimals(
            string table, string column, int scale,
            IEnumerable<decimal?> values)
        {
            var list = (values ?? Enumerable.Empty<decimal?>()).ToList();
            return Analyze(table, column, scale,
                list.Where(v => v.HasValue).Select(v => v!.Value),
                list.Count(v => !v.HasValue), list.Count,
                new List<string>());
        }

        /// <summary>
        /// تحليل قيم عمود double (نسب أتعاب ونحوها): التحويل
        /// (decimal)double ثم تقريب المقياس، وNaN/Infinity
        /// خطأ صريح يمنع الحكم.
        /// </summary>
        public static MoneyColumnConversionReport AnalyzeDoubles(
            string table, string column, int scale,
            IEnumerable<double?> values)
        {
            var list = (values ?? Enumerable.Empty<double?>()).ToList();
            var errors = new List<string>();
            var decimals = new List<decimal>();
            foreach (double? value in list)
            {
                if (!value.HasValue) continue;
                if (double.IsNaN(value.Value)
                    || double.IsInfinity(value.Value))
                {
                    errors.Add(
                        $"قيمة غير منتهية في {table}.{column}؛ " +
                        "لا تحويل قبل إصلاحها من مصدرها.");
                    continue;
                }
                decimals.Add((decimal)value.Value);
            }
            return Analyze(table, column, scale, decimals,
                list.Count(v => !v.HasValue), list.Count, errors);
        }

        private static MoneyColumnConversionReport Analyze(
            string table, string column, int scale,
            IEnumerable<decimal> values, int rowsNull,
            int rowsTotal, List<string> errors)
        {
            string safeTable = (table ?? string.Empty).Trim();
            string safeColumn = (column ?? string.Empty).Trim();
            if (safeTable.Length == 0 || safeColumn.Length == 0)
                errors.Add("اسم جدول/عمود فارغ؛ لا تقرير بلا هوية.");
            if (scale < 0 || scale > 8)
                errors.Add($"مقياس {scale} خارج 0..8؛ راجع إعلان العمود.");

            var list = values.ToList();
            decimal sumBefore = 0m, sumAfter = 0m, maxDeviation = 0m;
            int subScale = 0;
            if (scale is >= 0 and <= 8)
            {
                foreach (decimal value in list)
                {
                    decimal rounded = RoundToScale(value, scale);
                    decimal deviation = Math.Abs(value - rounded);
                    if (deviation > 0m) subScale++;
                    if (deviation > maxDeviation)
                        maxDeviation = deviation;
                    sumBefore += value;
                    sumAfter += rounded;
                }
            }

            decimal unit = scale is >= 0 and <= 8
                ? 1m / (decimal)Math.Pow(10, scale)
                : 0m;
            decimal bound = subScale * unit / 2m;
            decimal delta = sumAfter - sumBefore;

            MoneyConversionVerdict verdict;
            if (errors.Count > 0)
                verdict = MoneyConversionVerdict.Invalid;
            else if (subScale == 0)
                verdict = MoneyConversionVerdict.CleanNoChange;
            else if (Math.Abs(delta) <= bound)
                verdict =
                    MoneyConversionVerdict.ExplainableNeedsApproval;
            else
                verdict = MoneyConversionVerdict.RejectExceedsBound;

            return new MoneyColumnConversionReport(
                safeTable, safeColumn, scale, rowsTotal, rowsNull,
                subScale, sumBefore, sumAfter, delta, maxDeviation,
                bound, verdict, errors);
        }

        /// <summary>
        /// حكم مجموعة أعمدة: التنفيذ ممنوع إن وُجد رفض/غير
        /// صالح، وممنوع بلا بوابات كاملة، والكسور القابلة
        /// للتفسير تحتاج الاعتماد داخل البوابات نفسها.
        /// </summary>
        public static (bool Allowed, IReadOnlyList<string> Reasons)
            ConversionDecision(
                IEnumerable<MoneyColumnConversionReport> reports,
                MoneyConversionGates gates)
        {
            var list = (reports
                ?? Enumerable.Empty<MoneyColumnConversionReport>())
                .ToList();
            var reasons = new List<string>();
            if (list.Count == 0)
                reasons.Add("لا تقارير فروق؛ التحويل بلا تقرير ممنوع.");
            foreach (var report in list)
            {
                if (report.Verdict
                    == MoneyConversionVerdict.RejectExceedsBound)
                    reasons.Add(
                        $"{report.Table}.{report.Column}: فرق " +
                        $"{report.Delta} يتجاوز حد التفسير " +
                        $"{report.ExplainableBound}.");
                if (report.Verdict == MoneyConversionVerdict.Invalid)
                    reasons.Add(
                        $"{report.Table}.{report.Column}: تقرير غير " +
                        "صالح (" + string.Join("؛ ", report.Errors) + ").");
            }
            if (gates is null)
                reasons.Add("بوابات التحويل غير مصرّحة.");
            else
                reasons.AddRange(gates.Missing.Select(
                    m => "بوابة ناقصة: " + m + "."));
            return (reasons.Count == 0, reasons);
        }

        internal static string FingerprintOf(
            MoneyColumnConversionReport report)
        {
            string canonical = string.Join("|",
                report.Table, report.Column,
                report.Scale.ToString(CultureInfo.InvariantCulture),
                report.RowsTotal.ToString(CultureInfo.InvariantCulture),
                report.SubScaleRows.ToString(
                    CultureInfo.InvariantCulture),
                report.SumBefore.ToString(
                    "F8", CultureInfo.InvariantCulture),
                report.SumAfter.ToString(
                    "F8", CultureInfo.InvariantCulture),
                report.Delta.ToString(
                    "F8", CultureInfo.InvariantCulture),
                report.Verdict.ToString());
            byte[] hash = SHA256.HashData(
                Encoding.UTF8.GetBytes(canonical));
            return Convert.ToHexString(hash)[..16];
        }
    }
}
