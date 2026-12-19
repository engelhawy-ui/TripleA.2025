using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// بند مستخلص مقاول واحد = فاتورة من فواتير المقاول الظاهرة في
    /// كشف حساب المورد (بنفس فلتر الفترة والعميل/المشروع المطبق في
    /// الكشف). البند على مستوى الفاتورة لا على مستوى بند داخلها لأن
    /// دفعات الموردين مرتبطة بالفاتورة (PurchaseInvoiceId) لا ببند
    /// بعينه، فالمدفوع/المتبقي لكل فاتورة محسوب من بيانات قائمة بلا
    /// توزيع مخترع لدفعة على بنود داخلية؛ وبنود الفواتير المختارة
    /// نفسها هي جدول أعمال المستخلص.
    /// </summary>
    public sealed class SupplierExtractLine : INotifyPropertyChanged
    {
        private bool _isSelected;

        public SupplierExtractLine(PurchaseInvoice invoice, decimal paid)
        {
            Invoice = invoice ?? throw new ArgumentNullException(nameof(invoice));
            Paid = paid;
            // التحديد الافتراضي للمستحق القابل للإصدار فقط: فاتورة
            // مسددة كليًا أو غير معتمدة لا تدخل من نفسها، وإلا
            // خضع تعليق الضمان لقيمتها كاملة وخرج المستحق سالبًا/
            // مضللًا بلا قصد من المستخدم. إدخالها يبقى ممكنًا
            // يدويًا من خانة اختيارها، وأثره ظاهر في النافذة
            // والمستند (انظر InclusionNote).
            _isSelected = IsEligibleForDefaultSelection;
        }

        public PurchaseInvoice Invoice { get; }

        /// <summary>قيمة البند = إجمالي الفاتورة المعتمد كما هو.</summary>
        public decimal Value => Invoice.TotalAmount;

        /// <summary>
        /// المدفوع من البند: للمكتب مجموع دفعات الموردين المرتبطة
        /// بالفاتورة حتى تاريخ الإصدار؛ وللفاتورة التي دفعها العميل
        /// مباشرة قيمتها كاملة، وللمستحقة على العميل صفر.
        /// </summary>
        public decimal Paid { get; }

        /// <summary>المتبقي = القيمة − المدفوع (سالب عند الدفع الزائد، يُعرض كما هو).</summary>
        public decimal Remaining => Value - Paid;

        /// <summary>
        /// مسددة كليًا: قيمة موجبة غطّاها المدفوع كاملة أو زاد
        /// (يشمل ما دفعه العميل مباشرة، فمدفوعه قيمته بتعريفه).
        /// </summary>
        public bool IsFullyPaid => Value > 0 && Paid >= Value;

        /// <summary>اعتماد الفاتورة كما هو مسجل عليها.</summary>
        public bool IsApproved => Invoice.IsApproved;

        /// <summary>
        /// مؤهل للتحديد الافتراضي ولزر «تحديد المستحق فقط»:
        /// معتمد وغير مسدد كليًا. غير المؤهل لا يُحدَّد إلا
        /// يدويًا بندًا بندًا.
        /// </summary>
        public bool IsEligibleForDefaultSelection => IsApproved && !IsFullyPaid;

        /// <summary>
        /// سبب عدم التحديد الافتراضي وأثر الإدخال اليدوي، فارغ
        /// للمؤهل. يُعرض في نافذة الاختيار حتى لا يدخل بند
        /// مسدد/غير معتمد صامتًا: قيمته تدخل أساس تعليق الضمان
        /// ومدفوعه يُخصم كاملًا فينقص المستحق أو يسلب.
        /// </summary>
        public string InclusionNote
        {
            get
            {
                if (IsEligibleForDefaultSelection)
                    return string.Empty;
                var reasons = new List<string>();
                if (IsFullyPaid)
                    reasons.Add("مسددة كليًا");
                if (!IsApproved)
                    reasons.Add("غير معتمدة");
                return string.Join(" و", reasons)
                    + " — لا تُحدد افتراضيًا؛ إدخالها يدويًا يُخضع قيمتها "
                    + "لتعليق الضمان ويخصم مدفوعها فينقص المستحق أو يسلب";
            }
        }

        /// <summary>
        /// اختيار البند في نافذة المستخلص؛ الافتراضي للمؤهل فقط
        /// (معتمد وغير مسدد كليًا) حتى يكون الإصدار بأقل مدخلات
        /// دون مستحق سالب/مضلل من بنود منتهية.
        /// </summary>
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value)
                    return;
                _isSelected = value;
                OnPropertyChanged();
            }
        }

        public DateTime Date => Invoice.InvoiceDate;

        public string InvoiceNumber =>
            string.IsNullOrWhiteSpace(Invoice.InvoiceNumber)
                ? "غير محدد"
                : Invoice.InvoiceNumber;

        /// <summary>اسم عرض العميل/المشروع بالقطعة كما في قوائم البرنامج.</summary>
        public string ClientName =>
            Invoice.Client?.DisplayName ?? "غير محدد";

        /// <summary>بيان البند: بنود الفاتورة المسجلة، وإلا ملاحظاتها.</summary>
        public string Description
        {
            get
            {
                var items = Invoice.Items?
                    .Select(item => item.ItemDescription)
                    .Where(text => !string.IsNullOrWhiteSpace(text))
                    .ToList() ?? new List<string>();
                if (items.Count > 0)
                    return string.Join("، ", items);
                return string.IsNullOrWhiteSpace(Invoice.Notes)
                    ? "بلا بنود مسجلة"
                    : Invoice.Notes.Trim();
            }
        }

        /// <summary>
        /// حالة السداد، وتُلحق بها «غير معتمدة» صراحة إن لم
        /// تُعتمد الفاتورة حتى يراها المستخدم في النافذة قبل أي
        /// إدخال يدوي (لم تكن ظاهرة أصلًا).
        /// </summary>
        public string StatusText
        {
            get
            {
                string paymentStatus = Invoice.Payer switch
                {
                    PurchaseInvoicePayer.ClientDirectPaid => "مسددة من العميل مباشرة",
                    PurchaseInvoicePayer.ClientDirectPayable => "مستحقة على العميل للمورد",
                    _ when Paid > Value && Value > 0 => "مسددة (دفع زائد)",
                    _ when Remaining <= 0 && Value > 0 => "مسددة",
                    _ when Paid > 0 => "مسددة جزئيًا",
                    _ => "غير مسددة"
                };
                return IsApproved
                    ? paymentStatus
                    : paymentStatus + " — غير معتمدة";
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    /// <summary>إجماليات بنود مستخلص مختارة.</summary>
    public sealed record SupplierExtractTotals(
        int Count, decimal Value, decimal Paid, decimal Remaining);

    /// <summary>
    /// خيارات حساب المستخلص كما في ممارسة الشركات: تعليق ضمان أعمال
    /// بنسبة من قيمة البنود (افتراضي 5%، وصفر يلغيه)، واستقطاعان
    /// اختياريان بمبلغ (استرداد دفعة مقدمة، وخصومات أخرى/ضرائب)
    /// افتراضيهما صفر فلا يظهران في الخلاصة. كلها عرض/اعتماد فقط:
    /// لا تُحفظ ولا تُرحَّل ولا تغيّر أي بيانات مالية.
    /// </summary>
    public sealed record SupplierExtractOptions(
        decimal RetentionPercent = 5m,
        decimal AdvanceRecoveryAmount = 0m,
        decimal OtherDeductionsAmount = 0m)
    {
        public static readonly SupplierExtractOptions Default = new();
    }

    /// <summary>
    /// حساب مستخلص كامل: إجمالي قيمة البنود (إجماليات الفواتير
    /// المعتمدة)، قيمة التعليق، الصافي بعد التعليق، الاستقطاعات
    /// الاختيارية، المدفوع سابقًا، والمستحق صرفه الآن (قد يسلب عند
    /// دفع/استقطاع أكبر من الصافي فيُعرض كما هو).
    /// </summary>
    public sealed record SupplierExtractCalculation(
        decimal ItemsTotal,
        decimal RetentionPercent,
        decimal RetentionAmount,
        decimal NetAfterRetention,
        decimal AdvanceRecoveryAmount,
        decimal OtherDeductionsAmount,
        decimal PreviouslyPaid,
        decimal DueNow);

    /// <summary>
    /// منطق مستخلص المقاول النقي (بلا قاعدة بيانات ولا واجهة حتى
    /// يُختبر ببيانات اصطناعية): حساب المدفوع/المتبقي لكل فاتورة
    /// ظاهرة في الكشف، وإجماليات المحدد، وعنوان المستخلص من البند
    /// العام لبنود الفواتير المختارة، وحساب التعليق والاستقطاعات
    /// والمستحق، وبناء مستند مضغوط رأسي لصفحة A4 واحدة معتادة
    /// لنواة التصدير/الطباعة القائمة. المستخلص مستند عرض/اعتماد
    /// فقط: لا يغيّر أي بيانات مالية ولا يرحّل قيودًا، ولا يوجد في
    /// البرنامج نموذج مستخلصات محفوظ يفرض غير ذلك.
    /// </summary>
    public static class SupplierExtractLogic
    {
        /// <summary>
        /// بناء بنود المستخلص من فواتير الكشف الظاهرة ودفعات المورد.
        /// الفترة والعميل/المشروع حدّدا الفواتير قبل الوصول هنا؛
        /// والمدفوع كل الدفعات المرتبطة بالفاتورة حتى تاريخ الإصدار
        /// (الفترة تحدد البنود الظاهرة فقط، فلا يظهر متبقٍّ أكبر من
        /// الحقيقي لمجرد أن دفعة وقعت خارج الفترة). الدفعات غير
        /// المرتبطة بفاتورة لا تُوزَّع على البنود.
        /// </summary>
        public static List<SupplierExtractLine> BuildLines(
            IEnumerable<PurchaseInvoice> visibleInvoices,
            IEnumerable<SupplierPayment> supplierPayments)
        {
            ArgumentNullException.ThrowIfNull(visibleInvoices);
            ArgumentNullException.ThrowIfNull(supplierPayments);

            var paidByInvoiceId = supplierPayments
                .Where(payment => payment.PurchaseInvoiceId.HasValue)
                .GroupBy(payment => payment.PurchaseInvoiceId!.Value)
                .ToDictionary(
                    group => group.Key,
                    group => group.Sum(payment => payment.Amount));

            return visibleInvoices
                .OrderBy(invoice => invoice.InvoiceDate)
                .ThenBy(invoice => invoice.ID)
                .Select(invoice => new SupplierExtractLine(
                    invoice,
                    PaidFor(invoice, paidByInvoiceId)))
                .ToList();
        }

        private static decimal PaidFor(
            PurchaseInvoice invoice,
            IReadOnlyDictionary<int, decimal> paidByInvoiceId)
            => invoice.Payer switch
            {
                // دفعها العميل مباشرة: مسددة بتعريف حالتها، ولا دفعة
                // مورد لها بالتصميم (أي دفعة مرتبطة بها تنبيه في
                // الكشف لا مدفوع مكتب).
                PurchaseInvoicePayer.ClientDirectPaid => invoice.TotalAmount,
                PurchaseInvoicePayer.ClientDirectPayable => 0m,
                _ => paidByInvoiceId.TryGetValue(invoice.ID, out decimal paid)
                    ? paid
                    : 0m
            };

        /// <summary>
        /// تحديد/إلغاء تحديد بنود نافذة الاختيار. قرار موثّق:
        /// التحديد الجماعي (زر «تحديد المستحق فقط» في النافذة،
        /// لا «تحديد الكل») يشمل المؤهل فقط — المعتمد غير
        /// المسدد كليًا — ولا يعيد إدخال المسدد كليًا/غير
        /// المعتمد صامتًا؛ إدخال أيٍّ منهما يدوي بندًا بندًا
        /// مع تنبيه ظاهر بأثره. الإلغاء الجماعي يمس الكل كما هو.
        /// </summary>
        public static void SetAllSelected(
            IEnumerable<SupplierExtractLine> lines, bool selected)
        {
            ArgumentNullException.ThrowIfNull(lines);
            foreach (var line in lines)
                line.IsSelected = selected && line.IsEligibleForDefaultSelection;
        }

        /// <summary>إجماليات البنود المحددة فقط.</summary>
        public static SupplierExtractTotals Totals(
            IEnumerable<SupplierExtractLine> lines)
        {
            ArgumentNullException.ThrowIfNull(lines);
            var selected = lines.Where(line => line.IsSelected).ToList();
            return new SupplierExtractTotals(
                selected.Count,
                selected.Sum(line => line.Value),
                selected.Sum(line => line.Paid),
                selected.Sum(line => line.Remaining));
        }

        /// <summary>
        /// البنود العامة المميزة لبنود الفواتير المختارة بترتيب
        /// ظهورها (الفاتورة الأقدم ثم ترتيب بنودها)، بلا فارغ
        /// وبلا تكرار بعد قصّ المسافات الطرفية.
        /// </summary>
        public static IReadOnlyList<string> GeneralItems(
            IEnumerable<SupplierExtractLine> selectedLines)
        {
            ArgumentNullException.ThrowIfNull(selectedLines);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();
            foreach (var line in selectedLines
                         .OrderBy(l => l.Date).ThenBy(l => l.Invoice.ID))
            {
                foreach (var item in line.Invoice.Items
                             ?? Enumerable.Empty<PurchaseInvoiceItem>())
                {
                    var general = item.GeneralItem?.Trim();
                    if (!string.IsNullOrEmpty(general) && seen.Add(general))
                        result.Add(general);
                }
            }
            return result;
        }

        /// <summary>
        /// عنوان المستخلص من البند العام: واحد «مستخلص {البند}»،
        /// واثنان أو ثلاثة يجمعها العنوان، وأكثر من ثلاثة أو لا
        /// بند عام أصلًا «مستخلص أعمال» (وتُسرد البنود العامة في
        /// الترويسة عند كثرتها) — بلا اختراع اسم غير مسجل.
        /// </summary>
        public static string ExtractTitle(IReadOnlyList<string> generalItems)
        {
            ArgumentNullException.ThrowIfNull(generalItems);
            return generalItems.Count switch
            {
                1 => $"مستخلص {generalItems[0]}",
                2 => $"مستخلص {generalItems[0]} و{generalItems[1]}",
                3 => $"مستخلص {generalItems[0]}، {generalItems[1]} و{generalItems[2]}",
                _ => "مستخلص أعمال"
            };
        }

        /// <summary>
        /// حساب المستخلص من البنود المختارة وخيارات التعليق
        /// والاستقطاعات. أساس التعليق إجمالي قيمة البنود بإجماليات
        /// الفواتير المعتمدة (لا مجموع بنودها المسجلة إن اختلفا؛
        /// الفرق يظهر تسوية صريحة في جدول البنود). قيمة التعليق
        /// مقرّبة لقرشين، والمستحق = الصافي بعد التعليق − استرداد
        /// المقدمة − الخصومات الأخرى − المدفوع سابقًا.
        /// </summary>
        public static SupplierExtractCalculation Calculate(
            IReadOnlyList<SupplierExtractLine> selectedLines,
            SupplierExtractOptions options)
        {
            ArgumentNullException.ThrowIfNull(selectedLines);
            ArgumentNullException.ThrowIfNull(options);
            ValidateOptions(options);

            decimal itemsTotal = selectedLines.Sum(line => line.Value);
            decimal previouslyPaid = selectedLines.Sum(line => line.Paid);
            decimal retentionAmount = Math.Round(
                itemsTotal * options.RetentionPercent / 100m, 2,
                MidpointRounding.AwayFromZero);
            decimal netAfterRetention = itemsTotal - retentionAmount;
            decimal dueNow = netAfterRetention
                - options.AdvanceRecoveryAmount
                - options.OtherDeductionsAmount
                - previouslyPaid;
            return new SupplierExtractCalculation(
                itemsTotal,
                options.RetentionPercent,
                retentionAmount,
                netAfterRetention,
                options.AdvanceRecoveryAmount,
                options.OtherDeductionsAmount,
                previouslyPaid,
                dueNow);
        }

        private static void ValidateOptions(SupplierExtractOptions options)
        {
            if (options.RetentionPercent < 0m || options.RetentionPercent > 100m)
                throw new ArgumentOutOfRangeException(nameof(options),
                    "نسبة تعليق الضمان يجب أن تكون بين 0 و100 (صفر يلغي التعليق).");
            if (options.AdvanceRecoveryAmount < 0m)
                throw new ArgumentOutOfRangeException(nameof(options),
                    "استرداد الدفعة المقدمة لا يكون سالبًا (صفر يعني لا استرداد).");
            if (options.OtherDeductionsAmount < 0m)
                throw new ArgumentOutOfRangeException(nameof(options),
                    "الخصومات الأخرى/الضرائب لا تكون سالبة (صفر يعني لا خصومات).");
        }

        /// <summary>
        /// قراءة خيارات المستخلص من خانات نافذة الاختيار: أرقام
        /// عربية أو غربية، علامة % اختيارية بعد النسبة، وفواصل
        /// آلاف في المبالغ. النسبة الفارغة خطأ صريح (صفر يلغيها)،
        /// وخانتا الاستقطاع الفارغتان صفر. الخطأ رسالة عربية
        /// محددة الخانة لعرضها كما هي.
        /// </summary>
        public static bool TryParseOptions(
            string? retentionPercentText,
            string? advanceRecoveryText,
            string? otherDeductionsText,
            out SupplierExtractOptions options,
            out string? error)
        {
            options = SupplierExtractOptions.Default;
            if (!TryParseNumber(retentionPercentText, "نسبة تعليق الضمان",
                    emptyIsZero: false, allowPercentSign: true,
                    out decimal retentionPercent, out error))
                return false;
            if (retentionPercent < 0m || retentionPercent > 100m)
            {
                error = "نسبة تعليق الضمان يجب أن تكون بين 0 و100 (صفر يلغي التعليق).";
                return false;
            }
            if (!TryParseNumber(advanceRecoveryText, "استرداد الدفعة المقدمة",
                    emptyIsZero: true, allowPercentSign: false,
                    out decimal advanceRecovery, out error))
                return false;
            if (!TryParseNumber(otherDeductionsText, "الخصومات الأخرى/الضرائب",
                    emptyIsZero: true, allowPercentSign: false,
                    out decimal otherDeductions, out error))
                return false;
            if (advanceRecovery < 0m)
            {
                error = "استرداد الدفعة المقدمة لا يكون سالبًا (صفر يعني لا استرداد).";
                return false;
            }
            if (otherDeductions < 0m)
            {
                error = "الخصومات الأخرى/الضرائب لا تكون سالبة (صفر يعني لا خصومات).";
                return false;
            }
            options = new SupplierExtractOptions(
                retentionPercent, advanceRecovery, otherDeductions);
            error = null;
            return true;
        }

        private static bool TryParseNumber(
            string? text, string label, bool emptyIsZero, bool allowPercentSign,
            out decimal value, out string? error)
        {
            value = 0m;
            error = null;
            var normalized = ArabicTextNormalizer.NormalizeDigits(
                text?.Trim(), arabicDecimalSeparators: true).Trim();
            if (allowPercentSign)
                normalized = normalized.TrimEnd('%', '٪').Trim();
            if (normalized.Length == 0)
            {
                if (emptyIsZero)
                    return true;
                error = $"{label}: أدخل قيمة (صفر لإلغائها).";
                return false;
            }
            // فاصلة وحيدة بلا نقطة وبعدها غير 3 أرقام: فاصلة عشرية
            // كما يكتبها المستخدم (2,5)؛ وبعدها 3 أرقام فاصلة آلاف
            // (117,910) تبقى كما هي لقراءة Number.
            if (!normalized.Contains('.')
                && normalized.Count(c => c == ',') == 1)
            {
                var afterComma = normalized[(normalized.IndexOf(',') + 1)..];
                if (afterComma.Length != 3
                    && afterComma.All(char.IsDigit))
                    normalized = normalized.Replace(',', '.');
            }
            if (!decimal.TryParse(normalized,
                    NumberStyles.Number, CultureInfo.InvariantCulture,
                    out value))
            {
                error = $"{label}: «{text?.Trim()}» ليست رقمًا صحيحًا.";
                return false;
            }
            return true;
        }

        /// <summary>
        /// بناء مستند المستخلص المضغوط الرأسي من البنود المحددة:
        /// ترويسة موجزة عنوانها من البند العام، وجدول بنود أعمال
        /// واحد (البند العام/الصنف/الوحدة/الكمية/السعر/الإجمالي،
        /// وعمود فاتورة عند تعدد الفواتير) بتسوية صريحة إن اختلف
        /// مجموع بنود فاتورة عن إجماليها المعتمد، وخلاصة حساب
        /// (قيمة البنود/التعليق/الصافي/الاستقطاعات/المدفوع
        /// سابقًا/المستحق صرفه الآن)، واعتماد وتوقيعات. يُطبع
        /// ويُصدَّر بمسارات النواة القائمة نفسها.
        /// </summary>
        public static ReportDocument BuildDocument(
            string officeName,
            string? logoPath,
            string supplierName,
            string? clientFilterName,
            DateTime? fromDate,
            DateTime? toDate,
            IReadOnlyList<SupplierExtractLine> selectedLines,
            DateTime issuedAt,
            string? userName,
            SupplierExtractOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(selectedLines);
            if (selectedLines.Count == 0)
                throw new InvalidOperationException(
                    "اختر بندًا واحدًا على الأقل لإصدار المستخلص.");
            options ??= SupplierExtractOptions.Default;

            var ordered = selectedLines
                .OrderBy(l => l.Date).ThenBy(l => l.Invoice.ID).ToList();
            var calculation = Calculate(ordered, options);
            var generalItems = GeneralItems(ordered);
            string title = ExtractTitle(generalItems);
            bool multipleInvoices = ordered.Count > 1;

            var filters = new List<string>
            {
                "العميل/المشروع: " + (clientFilterName
                    ?? (multipleInvoices ? "كل العملاء" : ordered[0].ClientName)),
                multipleInvoices
                    ? ordered.Count <= 5
                        ? "الفواتير: " + string.Join("، ",
                            ordered.Select(l => l.InvoiceNumber))
                        : $"عدد الفواتير: {ordered.Count}"
                    : $"الفاتورة: {ordered[0].InvoiceNumber} — " +
                      $"تاريخها {ordered[0].Date:yyyy-MM-dd} — {ordered[0].StatusText}"
            };
            if (generalItems.Count > 3)
            {
                // العنوان صار «مستخلص أعمال» لكثرتها، فتُسرد هنا.
                filters.Add("البنود العامة: "
                    + string.Join("، ", generalItems.Take(8))
                    + (generalItems.Count > 8
                        ? $" وغيرها ({generalItems.Count - 8})"
                        : string.Empty));
            }
            var clientDirectLines = ordered
                .Where(l => l.Invoice.Payer != PurchaseInvoicePayer.Office)
                .ToList();
            if (clientDirectLines.Count > 0)
            {
                // لا يُقرأ المستحق كله مديونية مكتب وفيه ما دفعه/
                // سيدفعه العميل مباشرة.
                filters.Add(
                    $"منها {clientDirectLines.Count} فاتورة دفعها/سيدفعها " +
                    $"العميل مباشرة بقيمة {clientDirectLines.Sum(l => l.Value):N2} " +
                    "ج.م — توثيقية خارج مديونية المكتب");
            }
            var manuallyIncluded = ordered
                .Where(l => !l.IsEligibleForDefaultSelection)
                .ToList();
            if (manuallyIncluded.Count > 0)
            {
                // أُدخلت يدويًا رغم أنها خارج التحديد الافتراضي:
                // يُعلن في المستند نفسه أن قيمتها خضعت للتعليق
                // ومدفوعها خُصم، حتى لا يُقرأ المستحق المنقوص/
                // السالب كخطأ حسابي.
                int fullyPaidCount = manuallyIncluded.Count(l => l.IsFullyPaid);
                int unapprovedCount = manuallyIncluded.Count(l => !l.IsApproved);
                var kinds = new List<string>();
                if (fullyPaidCount > 0)
                    kinds.Add($"{fullyPaidCount} مسددة كليًا");
                if (unapprovedCount > 0)
                    kinds.Add($"{unapprovedCount} غير معتمدة");
                filters.Add(
                    $"تنبيه: أُدخل يدويًا {manuallyIncluded.Count} بند خارج " +
                    $"التحديد الافتراضي ({string.Join("، ", kinds)}) بقيمة " +
                    $"{manuallyIncluded.Sum(l => l.Value):N2} ج.م ومدفوع " +
                    $"{manuallyIncluded.Sum(l => l.Paid):N2} ج.م — قيمتها " +
                    "داخلة في أساس تعليق الضمان ومدفوعها مخصوم من المستحق");
            }
            filters.Add(
                "المدفوع سابقًا: دفعات الموردين المرتبطة بالفاتورة حتى " +
                "تاريخ الإصدار، وغير المرتبطة لا تُوزَّع على البنود");
            filters.Add(
                "مستند عرض/اعتماد فقط: لا يرحّل قيودًا ولا يغيّر بيانات مالية");

            var document = new ReportDocument
            {
                CompactPortrait = true,
                Header = new ReportHeader
                {
                    OfficeName = officeName,
                    LogoPath = logoPath,
                    // العنوان الرئيسي من البند العام في العنوان ونوع
                    // التقرير (اسم الملف) معًا، وعدد الفواتير بعده
                    // حتى لا يلتبس مستخلصان بنفس البند.
                    ReportType = $"{title} - {ordered.Count} بند",
                    Title = title,
                    EntityName = supplierName,
                    PeriodText =
                        SupplierStatementReportBuilder.PeriodText(fromDate, toDate),
                    AppliedFilters = filters,
                    IssuedAt = issuedAt,
                    UserName = userName
                }
            };

            document.Sections.Add(BuildItemsTable(ordered, multipleInvoices,
                calculation.ItemsTotal));
            document.Sections.Add(BuildSummary(calculation));
            document.Sections.Add(new TextSection
            {
                Title = "الاعتماد والتوقيعات",
                SheetName = "المستخلص",
                Paragraphs = new List<string>
                {
                    "يُعتمد صرف المستحق أعلاه عن الأعمال المذكورة في هذا " +
                    "المستخلص، وهو مستند عرض/اعتماد فقط لا يرحّل قيودًا " +
                    "ولا يغيّر أي بيانات مالية قائمة.",
                    "اعتماد المكتب: ........................    " +
                    "توقيع المقاول: ........................    " +
                    "التاريخ: ........................"
                }
            });

            return document;
        }

        /// <summary>
        /// جدول بنود الأعمال الواحد: بنود كل فاتورة مختارة صفوفًا
        /// (كمية × سعر = إجمالي كما هي مسجلة)، وفاتورة بلا بنود
        /// صفًا واحدًا بإجماليها المعتمد دون تفصيل مخترع، ومجموع
        /// فرعي وتسوية صريحة لكل فاتورة اختلف مجموع بنودها عن
        /// إجماليها، وإجمالي ختامي هو أساس خلاصة الحساب.
        /// </summary>
        private static TableSection BuildItemsTable(
            IReadOnlyList<SupplierExtractLine> ordered,
            bool multipleInvoices,
            decimal itemsTotal)
        {
            var columns = new List<ReportColumn>();
            if (multipleInvoices)
                columns.Add(new ReportColumn("invoice", "الفاتورة",
                    ReportValueKind.Text, 15, ReportAlignment.Center));
            columns.AddRange(new[]
            {
                new ReportColumn("general", "البند العام", ReportValueKind.Text, 22),
                new ReportColumn("item", "الصنف/البند", ReportValueKind.Text, 36),
                new ReportColumn("unit", "الوحدة", ReportValueKind.Text, 10,
                    ReportAlignment.Center),
                new ReportColumn("qty", "الكمية", ReportValueKind.Quantity, 12,
                    ReportAlignment.Center),
                new ReportColumn("price", "السعر", ReportValueKind.Money, 16,
                    ReportAlignment.Center),
                new ReportColumn("total", "الإجمالي", ReportValueKind.Money, 18,
                    ReportAlignment.Center, isSummable: true)
            });
            int itemColumn = multipleInvoices ? 2 : 1;
            int totalColumn = columns.Count - 1;

            var table = new TableSection
            {
                Title = "بنود المستخلص",
                SheetName = "المستخلص",
                EmptyText = "لا توجد بنود مختارة في هذا المستخلص.",
                Columns = columns
            };

            ReportValue[] Cells(string? invoice, string general, string item,
                string unit, ReportValue quantity, ReportValue price,
                ReportValue total)
            {
                var cells = new List<ReportValue>();
                if (multipleInvoices)
                    cells.Add(ReportValue.FromText(invoice));
                cells.Add(ReportValue.FromText(general));
                cells.Add(ReportValue.FromText(item));
                cells.Add(ReportValue.FromText(unit));
                cells.Add(quantity);
                cells.Add(price);
                cells.Add(total);
                return cells.ToArray();
            }

            var reconciliations = new List<(string InvoiceNumber, decimal Difference)>();
            foreach (var line in ordered)
            {
                string invoiceCell = line.Invoice.Payer == PurchaseInvoicePayer.Office
                    ? line.InvoiceNumber
                    : line.InvoiceNumber + " (عميل مباشرة)";
                var items = line.Invoice.Items?.ToList()
                    ?? new List<PurchaseInvoiceItem>();
                if (items.Count == 0)
                {
                    table.Rows.Add(ReportRow.Data(Cells(
                        invoiceCell, "غير محدد",
                        string.IsNullOrWhiteSpace(line.Invoice.Notes)
                            ? "بلا بنود مسجلة — يُعتمد إجمالي الفاتورة كما هو"
                            : line.Invoice.Notes.Trim(),
                        "غير محدد",
                        ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromMoney(line.Value))));
                    continue;
                }
                foreach (var item in items)
                {
                    table.Rows.Add(ReportRow.Data(Cells(
                        invoiceCell,
                        string.IsNullOrWhiteSpace(item.GeneralItem)
                            ? "غير محدد" : item.GeneralItem.Trim(),
                        item.ItemDescription,
                        string.IsNullOrWhiteSpace(item.Unit)
                            ? "غير محدد" : item.Unit.Trim(),
                        item.Quantity.HasValue
                            ? ReportValue.FromQuantity(item.Quantity.Value)
                            : ReportValue.Empty,
                        item.UnitPrice.HasValue
                            ? ReportValue.FromMoney(item.UnitPrice.Value)
                            : ReportValue.Empty,
                        ReportValue.FromMoney(item.LineTotal))));
                }
                decimal difference = line.Value - items.Sum(i => i.LineTotal);
                if (difference != 0m)
                    reconciliations.Add((line.InvoiceNumber, difference));
            }

            ReportValue[] LabelRow(string label, ReportValue total)
            {
                var cells = Enumerable.Repeat(ReportValue.Empty, columns.Count)
                    .ToArray();
                cells[itemColumn] = ReportValue.FromText(label);
                cells[totalColumn] = total;
                return cells;
            }

            if (reconciliations.Count > 0)
            {
                // مجموع البنود المسجلة بصيغة حية في Excel ومحسوب
                // من الصفوف في باقي الصيغ، ثم تسوية كل فاتورة
                // مختلفة، فالإجمالي المعتمد صريحًا لا مجموع صفوف.
                table.Rows.Add(ReportRow.Subtotal(
                    LabelRow("مجموع البنود المسجلة", ReportValue.Empty)));
                foreach (var (invoiceNumber, difference) in reconciliations)
                {
                    table.Rows.Add(ReportRow.Reconciliation(LabelRow(
                        $"تسوية فاتورة {invoiceNumber}: إجمالي الفاتورة " +
                        "المعتمد − مجموع بنودها",
                        ReportValue.FromMoney(difference))));
                }
                table.Rows.Add(ReportRow.Total(LabelRow(
                    "إجمالي قيمة البنود (المعتمد)",
                    ReportValue.FromMoney(itemsTotal))));
            }
            else
            {
                // خلية الإجمالي فارغة ليبني Excel صيغة SUM حية على
                // صفوف البنود، وباقي الصيغ تعرض مجموع الصفوف.
                table.Rows.Add(ReportRow.Total(LabelRow(
                    "إجمالي قيمة البنود", ReportValue.Empty)));
            }
            return table;
        }

        /// <summary>
        /// خلاصة الحساب بترتيب المستخلص الجاري: قيمة البنود،
        /// التعليق والصافي بعده، الاستقطاعات الاختيارية إن وُجدت
        /// فقط، المدفوع سابقًا، والمستحق صرفه الآن. المستقطع
        /// والمدفوع بقيم سالبة حتى تُقرأ الخلاصة حسابًا واحدًا.
        /// </summary>
        private static SummarySection BuildSummary(
            SupplierExtractCalculation calculation)
        {
            var metrics = new List<SummaryMetric>
            {
                new("إجمالي قيمة البنود",
                    ReportValue.FromMoney(calculation.ItemsTotal),
                    SummaryEmphasis.Expense)
            };
            if (calculation.RetentionPercent > 0m)
            {
                metrics.Add(new SummaryMetric(
                    "يُخصم: تعليق ضمان أعمال بنسبة " +
                    calculation.RetentionPercent.ToString(
                        "0.##", CultureInfo.InvariantCulture) + "٪",
                    ReportValue.FromMoney(-calculation.RetentionAmount)));
                metrics.Add(new SummaryMetric(
                    "الصافي بعد التعليق",
                    ReportValue.FromMoney(calculation.NetAfterRetention)));
            }
            if (calculation.AdvanceRecoveryAmount > 0m)
            {
                metrics.Add(new SummaryMetric(
                    "يُخصم: استرداد دفعة مقدمة",
                    ReportValue.FromMoney(-calculation.AdvanceRecoveryAmount)));
            }
            if (calculation.OtherDeductionsAmount > 0m)
            {
                metrics.Add(new SummaryMetric(
                    "يُخصم: خصومات أخرى / ضرائب",
                    ReportValue.FromMoney(-calculation.OtherDeductionsAmount)));
            }
            metrics.Add(new SummaryMetric(
                "يُخصم: المدفوع سابقًا",
                ReportValue.FromMoney(-calculation.PreviouslyPaid),
                SummaryEmphasis.Income));
            metrics.Add(new SummaryMetric(
                calculation.DueNow < 0m
                    ? "المستحق صرفه الآن (سالب: المدفوع/المستقطع أكبر من الصافي)"
                    : "المستحق صرفه الآن",
                ReportValue.FromMoney(calculation.DueNow),
                SummaryEmphasis.Total));

            return new SummarySection
            {
                Title = "خلاصة الحساب",
                SheetName = "المستخلص",
                Metrics = metrics
            };
        }
    }
}
