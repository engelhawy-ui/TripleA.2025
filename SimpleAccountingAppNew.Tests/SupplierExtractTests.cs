using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// مستخلص المقاول من صفحة كشف حساب المورد: اختيار بند
    /// (فاتورة ظاهرة في الكشف) واحد أو أكثر بالفترة والعميل/
    /// المشروع المختارين، وعنوان من البند العام لبنود الفواتير
    /// المختارة، وجدول بنود أعمال واحد وخلاصة حساب بتعليق ضمان
    /// (افتراضي 5%) واستقطاعات اختيارية ومدفوع سابقًا ومستحق
    /// صرفه الآن، في مستند مضغوط رأسي لصفحة A4 واحدة معتادة،
    /// بلا أي تغيير في البيانات المالية وبلا نموذج مستخلصات
    /// محفوظ في البرنامج. التحديد الافتراضي و«تحديد المستحق
    /// فقط» للمعتمد غير المسدد كليًا وحده؛ المسدد كليًا وغير
    /// المعتمد يدويًا فقط مع تنبيه ظاهر بأثر التعليق عليهما.
    /// بيانات اصطناعية فقط.
    /// </summary>
    public class SupplierExtractTests
    {
        private static PurchaseInvoice Invoice(
            int id, decimal total,
            PurchaseInvoicePayer payer = PurchaseInvoicePayer.Office,
            string itemDescription = "أعمال خرسانة",
            string generalItem = "خرسانة",
            bool approved = true)
            => new()
            {
                ID = id,
                InvoiceNumber = $"PI-EXT-{id}",
                InvoiceDate = new DateTime(2026, 1, 10).AddDays(id),
                SupplierOrContractorId = 3,
                Client = new Client
                {
                    ID = 5,
                    OwnerName = "عميل تجريبي",
                    PieceNumber = "12",
                    ClientCode = "C-5"
                },
                TotalAmount = total,
                Payer = payer,
                IsApproved = approved,
                Items = new List<PurchaseInvoiceItem>
                {
                    new()
                    {
                        ID = id * 10, GeneralItem = generalItem,
                        ItemDescription = itemDescription,
                        Unit = "م3", Quantity = 2m, UnitPrice = total / 2m
                    }
                }
            };

        private static PurchaseInvoice InvoiceWithItems(
            int id, decimal total,
            params (string General, string Description, string Unit,
                decimal Quantity, decimal UnitPrice)[] items)
        {
            var invoice = Invoice(id, total);
            invoice.Items = items.Select((item, index) => new PurchaseInvoiceItem
            {
                ID = id * 100 + index,
                GeneralItem = item.General,
                ItemDescription = item.Description,
                Unit = item.Unit,
                Quantity = item.Quantity,
                UnitPrice = item.UnitPrice
            }).ToList();
            return invoice;
        }

        /// <summary>مثال المستخدم: فاتورة واحدة بخمسة بنود بندها العام واحد.</summary>
        private static PurchaseInvoice Pi140Like()
        {
            var invoice = InvoiceWithItems(140, 117910m,
                ("القواعد المسلحه", "صب خرسانة مسلحة للقواعد", "م3", 42.5m, 1850m),
                ("القواعد المسلحه", "شدات خشبية للقواعد", "م2", 180m, 95m),
                ("القواعد المسلحه", "عزل بيتوميني للقواعد", "م2", 120m, 85m),
                ("القواعد المسلحه", "ردم ودك حول القواعد", "م3", 95m, 84m),
                ("القواعد المسلحه", "نقل مخلفات الحفر", "نقلة", 2m, 2002.5m));
            invoice.InvoiceNumber = "PI-140";
            return invoice;
        }

        private static SupplierPayment Payment(
            int id, decimal amount, int? invoiceId)
            => new()
            {
                ID = id,
                TransactionNumber = $"pay-{id}",
                SupplierOrContractorId = 3,
                Amount = amount,
                PaymentDate = new DateTime(2026, 1, 20),
                PaymentMethod = "كاش",
                PurchaseInvoiceId = invoiceId
            };

        private static ReportDocument Build(
            IReadOnlyList<SupplierExtractLine> selected,
            SupplierExtractOptions? options = null)
            => SupplierExtractLogic.BuildDocument(
                "مكتب تجريبي", null, "مقاول تجريبي",
                "عميل تجريبي — قطعة 12 (C-5)",
                new DateTime(2026, 1, 1), new DateTime(2026, 1, 31),
                selected, new DateTime(2026, 2, 1, 9, 0, 0),
                "مستخدم تجريبي", options);

        private static SummarySection SummaryOf(ReportDocument document)
            => document.Sections.OfType<SummarySection>().Single();

        private static decimal MetricValue(ReportDocument document, string labelPart)
            => SummaryOf(document).Metrics
                .Single(m => m.Label.Contains(labelPart)).Value.Number!.Value;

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

        // صنف مفكك إلى partials مرقمة (موجة الشاشات الكبيرة
        // 2026-12-26/27): مصدره مجموع أجزائه بترتيبها، النواة
        // أولًا ثم الأجزاء المرقمة وبقية partials، لا ملف واحد
        // بعينه. ملف بلا أجزاء مرقمة يُقرأ كما هو حرفيًا.
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? baseName =
                name.EndsWith(".xaml.cs", StringComparison.Ordinal)
                    ? name[..^".xaml.cs".Length]
                : name.EndsWith(".cs", StringComparison.Ordinal)
                    && !name[..^3].Contains('.')
                    ? name[..^3]
                    : null;
            if (baseName == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string? dirName = Path.GetDirectoryName(path);
            string dir = string.IsNullOrEmpty(dirName)
                ? "." : dirName;
            if (!Directory.Exists(dir))
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string[] siblings = Directory.GetFiles(
                dir, baseName + ".*.cs");
            bool split = siblings.Any(f =>
            {
                string rest = Path.GetFileName(f)
                    [(baseName.Length + 1)..];
                return rest.Length > 2
                    && char.IsDigit(rest[0])
                    && char.IsDigit(rest[1]);
            });
            if (!split)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string fullPath = Path.GetFullPath(path);
            return string.Concat(siblings
                .Concat(File.Exists(path)
                    ? new[] { path }
                    : Array.Empty<string>())
                .GroupBy(f => Path.GetFullPath(f),
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(f => string.Equals(
                    Path.GetFullPath(f), fullPath,
                    StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
        }
        private static string ReadSource(params string[] parts)
            => ReadPartialAware(RepoRoot(), parts);

        // ---------- المدفوع/المتبقي لكل بند ----------

        [Fact]
        public void Lines_PaidAndRemainingPerInvoice_FromLinkedPaymentsOnly()
        {
            var partial = Invoice(1, 1000m);
            var unpaid = Invoice(2, 500m);
            var overpaid = Invoice(3, 400m);
            var lines = SupplierExtractLogic.BuildLines(
                new[] { partial, unpaid, overpaid },
                new[]
                {
                    Payment(11, 300m, 1),
                    Payment(12, 200m, 1),   // دفعتان لنفس الفاتورة تجمعان
                    Payment(13, 450m, 3),   // دفع زائد يظهر متبقيًا سالبًا
                    Payment(14, 999m, null), // غير مرتبطة: لا تُوزَّع
                    Payment(15, 777m, 99)    // لفاتورة غير ظاهرة: لا تدخل
                });

            Assert.Equal(3, lines.Count);
            Assert.Equal((1000m, 500m, 500m),
                (lines[0].Value, lines[0].Paid, lines[0].Remaining));
            Assert.Equal("مسددة جزئيًا", lines[0].StatusText);
            Assert.Equal((500m, 0m, 500m),
                (lines[1].Value, lines[1].Paid, lines[1].Remaining));
            Assert.Equal("غير مسددة", lines[1].StatusText);
            Assert.Equal((400m, 450m, -50m),
                (lines[2].Value, lines[2].Paid, lines[2].Remaining));
            Assert.Equal("مسددة (دفع زائد)", lines[2].StatusText);
            // اسم عرض العميل بالقطعة، وبيان البند من بنود الفاتورة
            Assert.Contains("قطعة 12", lines[0].ClientName);
            Assert.Equal("أعمال خرسانة", lines[0].Description);
            // الافتراضي للمعتمد غير المسدد كليًا فقط: الجزئي وغير
            // المسدد محددان، والمدفوع زيادة (مسدد كليًا) لا يدخل
            // من نفسه حتى لا يخضع تعليق 5% لقيمته ويُسلب المستحق
            Assert.True(lines[0].IsSelected);
            Assert.True(lines[1].IsSelected);
            Assert.False(lines[2].IsSelected);
            Assert.True(lines[2].IsFullyPaid);
            Assert.False(lines[2].IsEligibleForDefaultSelection);
            Assert.Contains("مسددة كليًا", lines[2].InclusionNote);
        }

        [Fact]
        public void Lines_ClientDirectPaidAndPayable()
        {
            var paid = Invoice(1, 800m, PurchaseInvoicePayer.ClientDirectPaid);
            var payable = Invoice(2, 600m, PurchaseInvoicePayer.ClientDirectPayable);
            var lines = SupplierExtractLogic.BuildLines(
                new[] { paid, payable },
                // دفعة مورد مرتبطة بفاتورة عميل مباشرة لا تُحسب مدفوع مكتب
                new[] { Payment(11, 100m, 1), Payment(12, 100m, 2) });

            Assert.Equal((800m, 800m, 0m),
                (lines[0].Value, lines[0].Paid, lines[0].Remaining));
            Assert.Equal("مسددة من العميل مباشرة", lines[0].StatusText);
            Assert.Equal((600m, 0m, 600m),
                (lines[1].Value, lines[1].Paid, lines[1].Remaining));
            Assert.Equal("مستحقة على العميل للمورد", lines[1].StatusText);
            // ما دفعه العميل مباشرة مسدد كليًا بتعريفه: خارج
            // التحديد الافتراضي، والمستحق على العميل المعتمد داخله
            Assert.False(lines[0].IsSelected);
            Assert.True(lines[0].IsFullyPaid);
            Assert.True(lines[1].IsSelected);
        }

        [Fact]
        public void DefaultSelection_ExcludesFullyPaidAndUnapproved_ManualStaysPossible()
        {
            var lines = SupplierExtractLogic.BuildLines(
                new[]
                {
                    Invoice(1, 1000m),                                  // معتمد غير مسدد
                    Invoice(2, 1000m),                                  // معتمد مسدد كليًا
                    Invoice(3, 1000m, approved: false),                 // غير معتمد غير مسدد
                    Invoice(4, 1000m, approved: false),                 // غير معتمد مسدد كليًا
                    Invoice(5, 1000m, approved: false)                  // غير معتمد جزئي
                },
                new[]
                {
                    Payment(11, 1000m, 2),
                    Payment(12, 1000m, 4),
                    Payment(13, 400m, 5)
                });

            // الافتراضي: الأول وحده
            Assert.Equal(new[] { true, false, false, false, false },
                lines.Select(l => l.IsSelected).ToArray());
            Assert.Equal(new SupplierExtractTotals(1, 1000m, 0m, 1000m),
                SupplierExtractLogic.Totals(lines));
            // المستحق الافتراضي موجب سليم: 1000 − تعليق 5%
            Assert.Equal(950m, SupplierExtractLogic.Calculate(
                lines.Where(l => l.IsSelected).ToList(),
                SupplierExtractOptions.Default).DueNow);

            // أسباب الاستبعاد ظاهرة، و«غير معتمدة» في حالة السداد
            Assert.Contains("مسددة كليًا", lines[1].InclusionNote);
            Assert.Contains("غير معتمدة", lines[2].InclusionNote);
            Assert.Contains("مسددة كليًا", lines[3].InclusionNote);
            Assert.Contains("غير معتمدة", lines[3].InclusionNote);
            Assert.Equal("غير مسددة — غير معتمدة", lines[2].StatusText);
            Assert.Equal("مسددة جزئيًا — غير معتمدة", lines[4].StatusText);
            Assert.Equal(string.Empty, lines[0].InclusionNote);

            // الإدخال اليدوي ممكن بندًا بندًا، وأثره في الحساب
            // ظاهر: مسدد كليًا وحده مستحقه سالب بقيمة التعليق
            lines[1].IsSelected = true;
            var manual = SupplierExtractLogic.Calculate(
                new[] { lines[1] }, SupplierExtractOptions.Default);
            Assert.Equal(50m, manual.RetentionAmount);
            Assert.Equal(-50m, manual.DueNow);
        }

        [Fact]
        public void Totals_SelectedOnly_AndSelectEligibleOnlyClearAll()
        {
            // الثاني مسدد كليًا (500 من 500): خارج الافتراضي
            var lines = SupplierExtractLogic.BuildLines(
                new[] { Invoice(1, 1000m), Invoice(2, 500m), Invoice(3, 250m) },
                new[] { Payment(11, 400m, 1), Payment(12, 500m, 2) });
            Assert.Equal(new SupplierExtractTotals(2, 1250m, 400m, 850m),
                SupplierExtractLogic.Totals(lines));

            // إلغاء التحديد يمس الكل، ثم بند واحد يدويًا
            SupplierExtractLogic.SetAllSelected(lines, false);
            Assert.Equal(new SupplierExtractTotals(0, 0m, 0m, 0m),
                SupplierExtractLogic.Totals(lines));
            lines[0].IsSelected = true;
            Assert.Equal(new SupplierExtractTotals(1, 1000m, 400m, 600m),
                SupplierExtractLogic.Totals(lines));

            // «تحديد المستحق فقط» لا يعيد إدخال المسدد كليًا
            // صامتًا: المؤهل وحده (الأول والثالث)
            SupplierExtractLogic.SetAllSelected(lines, true);
            Assert.False(lines[1].IsSelected);
            Assert.Equal(new SupplierExtractTotals(2, 1250m, 400m, 850m),
                SupplierExtractLogic.Totals(lines));

            // إدخاله يدويًا وحده يضيفه للإجماليات
            lines[1].IsSelected = true;
            Assert.Equal(new SupplierExtractTotals(3, 1750m, 900m, 850m),
                SupplierExtractLogic.Totals(lines));

            // وتحديد المستحق بعده يخرجه مجددًا كما يعلن اسمه
            SupplierExtractLogic.SetAllSelected(lines, true);
            Assert.False(lines[1].IsSelected);
        }

        // ---------- العنوان من البند العام ----------

        [Fact]
        public void Title_SingleGeneralItem_IsMainTitle()
        {
            var lines = SupplierExtractLogic.BuildLines(
                new[] { Pi140Like() }, Array.Empty<SupplierPayment>());
            Assert.Equal(new[] { "القواعد المسلحه" },
                SupplierExtractLogic.GeneralItems(lines));

            var document = Build(lines);
            Assert.Equal("مستخلص القواعد المسلحه", document.Header.Title);
            Assert.StartsWith("مستخلص القواعد المسلحه", document.Header.ReportType);
            var fileName = new ExportService()
                .BuildFileName(document, ExportFormat.Excel);
            Assert.Contains("مستخلص_القواعد_المسلحه", fileName);
            Assert.Contains("1_بند", fileName);
        }

        [Fact]
        public void Title_TwoOrThreeGeneralItems_JoinedInTitle()
        {
            var two = SupplierExtractLogic.BuildLines(
                new[]
                {
                    Invoice(1, 1000m, generalItem: "خرسانة"),
                    Invoice(2, 500m, generalItem: "مباني"),
                    Invoice(3, 250m, generalItem: " خرسانة ") // مكرر بعد القص
                },
                Array.Empty<SupplierPayment>());
            Assert.Equal(new[] { "خرسانة", "مباني" },
                SupplierExtractLogic.GeneralItems(two));
            Assert.Equal("مستخلص خرسانة ومباني",
                SupplierExtractLogic.ExtractTitle(
                    SupplierExtractLogic.GeneralItems(two)));

            Assert.Equal("مستخلص خرسانة، مباني وعزل",
                SupplierExtractLogic.ExtractTitle(
                    new[] { "خرسانة", "مباني", "عزل" }));
        }

        [Fact]
        public void Title_ManyOrNoGeneralItem_GenericWithHeaderList()
        {
            var many = SupplierExtractLogic.BuildLines(
                new[]
                {
                    Invoice(1, 100m, generalItem: "خرسانة"),
                    Invoice(2, 100m, generalItem: "مباني"),
                    Invoice(3, 100m, generalItem: "عزل"),
                    Invoice(4, 100m, generalItem: "تشطيبات")
                },
                Array.Empty<SupplierPayment>());
            var manyDocument = Build(many);
            Assert.Equal("مستخلص أعمال", manyDocument.Header.Title);
            Assert.Contains(manyDocument.Header.AppliedFilters,
                f => f.Contains("البنود العامة:")
                     && f.Contains("خرسانة") && f.Contains("تشطيبات"));

            var none = SupplierExtractLogic.BuildLines(
                new[] { Invoice(1, 100m, generalItem: "  ") },
                Array.Empty<SupplierPayment>());
            Assert.Empty(SupplierExtractLogic.GeneralItems(none));
            var noneDocument = Build(none);
            // بلا بند عام: عنوان عام بلا اختراع وبلا سرد فارغ
            Assert.Equal("مستخلص أعمال", noneDocument.Header.Title);
            Assert.DoesNotContain(noneDocument.Header.AppliedFilters,
                f => f.Contains("البنود العامة:"));
        }

        // ---------- حساب التعليق والاستقطاعات والمستحق ----------

        [Fact]
        public void Calculation_Pi140Like_RetentionFivePercent()
        {
            var lines = SupplierExtractLogic.BuildLines(
                new[] { Pi140Like() }, Array.Empty<SupplierPayment>());

            var calculation = SupplierExtractLogic.Calculate(
                lines, SupplierExtractOptions.Default);
            Assert.Equal(117910m, calculation.ItemsTotal);
            Assert.Equal(5895.50m, calculation.RetentionAmount);
            Assert.Equal(112014.50m, calculation.NetAfterRetention);
            Assert.Equal(0m, calculation.PreviouslyPaid);
            Assert.Equal(112014.50m, calculation.DueNow);
        }

        [Fact]
        public void Calculation_ZeroRetentionAndOptionalDeductions()
        {
            var lines = SupplierExtractLogic.BuildLines(
                new[] { Invoice(1, 10000m) },
                new[] { Payment(11, 1000m, 1) });

            // صفر يلغي التعليق، ولا استقطاعات: المستحق = القيمة − المدفوع
            var noRetention = SupplierExtractLogic.Calculate(
                lines, new SupplierExtractOptions(0m));
            Assert.Equal(0m, noRetention.RetentionAmount);
            Assert.Equal(10000m, noRetention.NetAfterRetention);
            Assert.Equal(9000m, noRetention.DueNow);
            var noRetentionDocument = Build(lines, new SupplierExtractOptions(0m));
            Assert.DoesNotContain(SummaryOf(noRetentionDocument).Metrics,
                m => m.Label.Contains("تعليق") || m.Label.Contains("الصافي")
                     || m.Label.Contains("استرداد") || m.Label.Contains("خصومات"));
            Assert.Equal(9000m, MetricValue(noRetentionDocument, "المستحق صرفه الآن"));

            // تعليق + استرداد مقدمة + خصومات أخرى تدخل المستحق كلها
            var withDeductions = SupplierExtractLogic.Calculate(
                lines, new SupplierExtractOptions(5m, 500m, 250m));
            Assert.Equal(500m, withDeductions.RetentionAmount);
            Assert.Equal(9500m, withDeductions.NetAfterRetention);
            Assert.Equal(7750m, withDeductions.DueNow);

            var document = Build(lines, new SupplierExtractOptions(5m, 500m, 250m));
            Assert.Equal(10000m, MetricValue(document, "إجمالي قيمة البنود"));
            Assert.Equal(-500m, MetricValue(document, "تعليق ضمان أعمال بنسبة 5٪"));
            Assert.Equal(9500m, MetricValue(document, "الصافي بعد التعليق"));
            Assert.Equal(-500m, MetricValue(document, "استرداد دفعة مقدمة"));
            Assert.Equal(-250m, MetricValue(document, "خصومات أخرى"));
            Assert.Equal(-1000m, MetricValue(document, "المدفوع سابقًا"));
            Assert.Equal(7750m, MetricValue(document, "المستحق صرفه الآن"));
        }

        [Fact]
        public void Calculation_DueNegativeShownAsIs()
        {
            var lines = SupplierExtractLogic.BuildLines(
                new[] { Invoice(1, 1000m) },
                new[] { Payment(11, 1200m, 1) });
            var calculation = SupplierExtractLogic.Calculate(
                lines, SupplierExtractOptions.Default);
            // صافي 950 − مدفوع 1200 = مستحق سالب يُعرض كما هو
            Assert.Equal(-250m, calculation.DueNow);
            var document = Build(lines);
            Assert.Contains(SummaryOf(document).Metrics,
                m => m.Label.Contains("المستحق صرفه الآن (سالب"));
        }

        [Fact]
        public void Document_ManuallyIncludedSettledOrUnapproved_WarnedInHeader()
        {
            var lines = SupplierExtractLogic.BuildLines(
                new[]
                {
                    Invoice(1, 1000m),
                    Invoice(2, 500m),                    // مسدد كليًا
                    Invoice(3, 250m, approved: false)    // غير معتمد
                },
                new[] { Payment(11, 500m, 2) });

            // بالتحديد الافتراضي لا تنبيه في المستند
            var defaultDocument = Build(
                lines.Where(l => l.IsSelected).ToList());
            Assert.DoesNotContain(defaultDocument.Header.AppliedFilters,
                f => f.Contains("خارج التحديد الافتراضي"));

            // إدخالهما يدويًا يُعلن في الترويسة بعددهما وقيمتهما
            // ومدفوعهما وأثر التعليق، فلا يُقرأ المستحق مضللًا
            lines[1].IsSelected = true;
            lines[2].IsSelected = true;
            var manualDocument = Build(lines);
            Assert.Contains(manualDocument.Header.AppliedFilters,
                f => f.Contains("أُدخل يدويًا 2 بند خارج التحديد الافتراضي")
                     && f.Contains("1 مسددة كليًا")
                     && f.Contains("1 غير معتمدة")
                     && f.Contains("750")
                     && f.Contains("500")
                     && f.Contains("أساس تعليق الضمان"));
        }

        [Fact]
        public void Options_ValidationAndParsing()
        {
            var lines = SupplierExtractLogic.BuildLines(
                new[] { Invoice(1, 1000m) }, Array.Empty<SupplierPayment>());
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                SupplierExtractLogic.Calculate(lines,
                    new SupplierExtractOptions(101m)));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                SupplierExtractLogic.Calculate(lines,
                    new SupplierExtractOptions(-1m)));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                SupplierExtractLogic.Calculate(lines,
                    new SupplierExtractOptions(5m, -1m)));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                SupplierExtractLogic.Calculate(lines,
                    new SupplierExtractOptions(5m, 0m, -1m)));

            // أرقام عربية وعلامة % وفاصلة عشرية وفواصل آلاف
            Assert.True(SupplierExtractLogic.TryParseOptions(
                "٥٪", "", "1,500", out var parsed, out var error));
            Assert.Null(error);
            Assert.Equal(new SupplierExtractOptions(5m, 0m, 1500m), parsed);
            Assert.True(SupplierExtractLogic.TryParseOptions(
                "2,5", "0", "0", out var decimalComma, out _));
            Assert.Equal(2.5m, decimalComma.RetentionPercent);
            Assert.True(SupplierExtractLogic.TryParseOptions(
                "0", null, null, out var zero, out _));
            Assert.Equal(new SupplierExtractOptions(0m, 0m, 0m), zero);

            // أخطاء صريحة محددة الخانة
            Assert.False(SupplierExtractLogic.TryParseOptions(
                "", "0", "0", out _, out var emptyError));
            Assert.Contains("نسبة تعليق الضمان", emptyError);
            Assert.False(SupplierExtractLogic.TryParseOptions(
                "101", "0", "0", out _, out var rangeError));
            Assert.Contains("بين 0 و100", rangeError);
            Assert.False(SupplierExtractLogic.TryParseOptions(
                "5", "-100", "0", out _, out var advanceError));
            Assert.Contains("استرداد الدفعة المقدمة", advanceError);
            Assert.False(SupplierExtractLogic.TryParseOptions(
                "5", "0", "abc", out _, out var textError));
            Assert.Contains("الخصومات الأخرى", textError);
        }

        // ---------- بنية المستند المضغوط ----------

        [Fact]
        public void Document_Pi140Like_CompactOneTableSummaryApprovalOnePdfPage()
        {
            var lines = SupplierExtractLogic.BuildLines(
                new[] { Pi140Like() }, Array.Empty<SupplierPayment>());
            var document = Build(lines);

            Assert.Empty(document.Validate());
            Assert.True(document.CompactPortrait);
            Assert.Equal("مقاول تجريبي", document.Header.EntityName);
            Assert.Contains("2026-01-01", document.Header.PeriodText);
            Assert.Contains(document.Header.AppliedFilters,
                f => f.Contains("الفاتورة: PI-140"));
            Assert.Contains(document.Header.AppliedFilters,
                f => f.Contains("لا يرحّل قيودًا"));

            // بلا تكرار: جدول بنود واحد، خلاصة، اعتماد — لا ملخص
            // افتتاحي ولا جدول فواتير ولا مجموعات تفاصيل منفصلة.
            Assert.Equal(3, document.Sections.Count);
            Assert.IsType<TableSection>(document.Sections[0]);
            Assert.IsType<SummarySection>(document.Sections[1]);
            Assert.IsType<TextSection>(document.Sections[2]);
            Assert.Empty(document.Sections.OfType<GroupSection>());

            var table = (TableSection)document.Sections[0];
            // فاتورة واحدة: لا عمود فاتورة
            Assert.Equal(
                new[] { "البند العام", "الصنف/البند", "الوحدة", "الكمية", "السعر", "الإجمالي" },
                table.Columns.Select(c => c.Title).ToArray());
            var rows = table.Rows.Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal(5, rows.Count);
            Assert.All(rows, r => Assert.Equal("القواعد المسلحه", r.Cells[0].Text));
            Assert.Equal(78625m, rows[0].Cells[5].Number);
            var total = table.Rows.Single(r => r.Kind == ReportRowKind.Total);
            Assert.Equal("إجمالي قيمة البنود", total.Cells[1].Text);
            // خلية قابلة للجمع فارغة (SUM حية في Excel)
            Assert.Equal(ReportValueKind.Empty, total.Cells[5].Kind);
            Assert.Equal(117910m, table.SumDataRows(5));

            Assert.Equal(117910m, MetricValue(document, "إجمالي قيمة البنود"));
            Assert.Equal(-5895.50m, MetricValue(document, "تعليق ضمان أعمال بنسبة 5٪"));
            Assert.Equal(112014.50m, MetricValue(document, "الصافي بعد التعليق"));
            Assert.Equal(0m, MetricValue(document, "المدفوع سابقًا"));
            Assert.Equal(112014.50m, MetricValue(document, "المستحق صرفه الآن"));
            Assert.DoesNotContain(SummaryOf(document).Metrics,
                m => m.Label.Contains("استرداد") || m.Label.Contains("خصومات"));

            var approval = (TextSection)document.Sections[2];
            Assert.Equal("الاعتماد والتوقيعات", approval.Title);
            Assert.Contains(approval.Paragraphs, p => p.Contains("اعتماد المكتب"));
            Assert.Contains(approval.Paragraphs, p => p.Contains("توقيع المقاول"));

            var html = new HtmlReportWriter().BuildHtml(document);
            Assert.Contains("مستخلص القواعد المسلحه", html);
            Assert.Contains("مقاول تجريبي", html);

            // PDF فعلي بكاتب النواة: صفحة A4 عمودية واحدة
            using var stream = new MemoryStream();
            new PdfReportWriter().Write(document, stream);
            using var reader = new iTextSharp.text.pdf.PdfReader(stream.ToArray());
            Assert.Equal(1, reader.NumberOfPages);
            var pageSize = reader.GetPageSize(1);
            Assert.True(pageSize.Width < pageSize.Height,
                $"الصفحة ليست عمودية: {pageSize.Width}x{pageSize.Height}");
        }

        [Fact]
        public void Document_MultipleInvoices_InvoiceColumnAndPortraitDespiteSevenColumns()
        {
            var lines = SupplierExtractLogic.BuildLines(
                new[]
                {
                    Invoice(1, 1000m),
                    Invoice(2, 500m, PurchaseInvoicePayer.ClientDirectPayable),
                    Invoice(3, 250m) // غير مختار: لا يدخل المستخلص
                },
                new[] { Payment(11, 400m, 1) });
            lines[2].IsSelected = false;
            var document = Build(lines.Where(l => l.IsSelected).ToList());

            Assert.Empty(document.Validate());
            Assert.True(document.CompactPortrait);
            // سبعة أعمدة ومع ذلك عمودي افتراضيًا في الطباعة وPDF
            Assert.Equal(PrintOrientationChoice.Portrait,
                PrintOptions.PreferredOrientation(document));

            var table = document.Sections.OfType<TableSection>().Single();
            Assert.Equal(7, table.Columns.Count);
            Assert.Equal("الفاتورة", table.Columns[0].Title);
            var rows = table.Rows.Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal(2, rows.Count);
            Assert.Equal("PI-EXT-1", rows[0].Cells[0].Text);
            // فاتورة العميل المباشرة موسومة في عمودها ومفسّرة في الترويسة
            Assert.Contains("عميل مباشرة", rows[1].Cells[0].Text);
            Assert.Contains(document.Header.AppliedFilters,
                f => f.Contains("دفعها/سيدفعها العميل مباشرة"));
            Assert.Equal(1500m, table.SumDataRows(6));

            // قيمة 1500، تعليق 75، صافي 1425، مدفوع 400، مستحق 1025
            Assert.Equal(1500m, MetricValue(document, "إجمالي قيمة البنود"));
            Assert.Equal(-75m, MetricValue(document, "تعليق ضمان أعمال"));
            Assert.Equal(1425m, MetricValue(document, "الصافي بعد التعليق"));
            Assert.Equal(-400m, MetricValue(document, "المدفوع سابقًا"));
            Assert.Equal(1025m, MetricValue(document, "المستحق صرفه الآن"));

            using var stream = new MemoryStream();
            new PdfReportWriter().Write(document, stream);
            using var reader = new iTextSharp.text.pdf.PdfReader(stream.ToArray());
            var pageSize = reader.GetPageSize(1);
            Assert.True(pageSize.Width < pageSize.Height,
                $"الصفحة ليست عمودية: {pageSize.Width}x{pageSize.Height}");
        }

        [Fact]
        public void Document_ReconciliationWhenItemsDifferFromInvoiceTotal()
        {
            // بنود مسجلة 900 وإجمالي فاتورة معتمد 1000: تسوية +100
            // صريحة، وأساس التعليق الإجمالي المعتمد لا مجموع البنود.
            var invoice = InvoiceWithItems(1, 1000m,
                ("خرسانة", "بند أول", "م3", 2m, 300m),
                ("خرسانة", "بند ثانٍ", "م3", 1m, 300m));
            var lines = SupplierExtractLogic.BuildLines(
                new[] { invoice }, Array.Empty<SupplierPayment>());
            var document = Build(lines);

            var table = document.Sections.OfType<TableSection>().Single();
            Assert.Equal(900m, table.SumDataRows(5));
            var subtotal = table.Rows.Single(r => r.Kind == ReportRowKind.Subtotal);
            Assert.Equal("مجموع البنود المسجلة", subtotal.Cells[1].Text);
            Assert.Equal(ReportValueKind.Empty, subtotal.Cells[5].Kind);
            var reconciliation = table.Rows
                .Single(r => r.Kind == ReportRowKind.Reconciliation);
            Assert.Contains("تسوية فاتورة PI-EXT-1", reconciliation.Cells[1].Text);
            Assert.Equal(100m, reconciliation.Cells[5].Number);
            var total = table.Rows.Single(r => r.Kind == ReportRowKind.Total);
            Assert.Equal("إجمالي قيمة البنود (المعتمد)", total.Cells[1].Text);
            Assert.Equal(1000m, total.Cells[5].Number);
            Assert.Equal(-50m, MetricValue(document, "تعليق ضمان أعمال"));
            Assert.Equal(950m, MetricValue(document, "المستحق صرفه الآن"));
        }

        [Fact]
        public void Document_InvoiceWithoutItems_ApprovedTotalRowOnly()
        {
            var invoice = Invoice(1, 700m);
            invoice.Items = new List<PurchaseInvoiceItem>();
            invoice.Notes = "أعمال باليومية";
            var lines = SupplierExtractLogic.BuildLines(
                new[] { invoice }, Array.Empty<SupplierPayment>());
            var document = Build(lines);

            Assert.Equal("مستخلص أعمال", document.Header.Title);
            var table = document.Sections.OfType<TableSection>().Single();
            var row = table.Rows.Single(r => r.Kind == ReportRowKind.Data);
            Assert.Equal("أعمال باليومية", row.Cells[1].Text);
            Assert.Equal(700m, row.Cells[5].Number);
            Assert.DoesNotContain(table.Rows,
                r => r.Kind == ReportRowKind.Reconciliation);
        }

        [Fact]
        public void Document_NoSelectedLineIsExplicitError()
        {
            Assert.Throws<InvalidOperationException>(() =>
                SupplierExtractLogic.BuildDocument(
                    "مكتب", null, "مقاول", null, null, null,
                    new List<SupplierExtractLine>(),
                    DateTime.Now, null));
        }

        // ---------- فحص مصدر: الزر والاختيار ومسار الطباعة/التصدير ----------

        [Fact]
        public void StatementPage_ExtractButtonAndSelectionWindowWiring()
        {
            string xaml = ReadSource("SupplierAccountStatementContent.xaml");
            Assert.Contains("x:Name=\"ExtractButton\"", xaml);
            Assert.Contains("Content=\"مستخلص\"", xaml);
            Assert.Contains("Click=\"ExtractButton_Click\"", xaml);
            // قبل اختيار مورد الزر معطّل ومظهره رمادي باهت صريحًا
            // كزرَّي الطباعة/التصدير، لا أزرق يبدو مفعّلًا
            int extractStart = xaml.IndexOf(
                "x:Name=\"ExtractButton\"", StringComparison.Ordinal);
            int extractEnd = xaml.IndexOf(
                "</Button>", extractStart, StringComparison.Ordinal);
            Assert.True(extractStart >= 0 && extractEnd > extractStart);
            string extractButton = xaml[extractStart..extractEnd];
            Assert.Contains(
                "IsEnabled=\"{Binding SelectedSupplier", extractButton);
            Assert.Contains(
                "BasedOn=\"{StaticResource PrimaryButtonStyle}\"", extractButton);
            Assert.Contains(
                "<Trigger Property=\"IsEnabled\" Value=\"False\">", extractButton);
            Assert.Contains(
                "<Setter Property=\"Background\" Value=\"#9CA3AF\"/>", extractButton);
            Assert.Contains(
                "<Setter Property=\"Opacity\" Value=\"0.65\"/>", extractButton);
            // قائمة عملاء المورد فقط واسم العرض بالقطعة كما هما، بلا تراجع
            Assert.Contains("DisplayMemberPath=\"DisplayName\"", xaml);

            string page = ReadSource("SupplierAccountStatementContent.xaml.cs");
            Assert.Contains("ExtractButton_Click", page);
            // نفس لقطة الكشف لحظة الضغط (فترة وعميل/مشروع حاليان)
            Assert.Contains("var snapshot = CaptureSnapshot();", page);
            Assert.Contains("SupplierExtractSelectionWindow", page);
            Assert.Contains("SupplierExtractLogic.BuildDocument", page);
            // خيارات التعليق/الاستقطاعات من نافذة الاختيار للمستند
            Assert.Contains("selectionWindow.Options", page);
            // طباعة/تصدير بمسار نافذة الطباعة القائم وسياقَي التدقيق
            Assert.Contains("Views.PrintPreviewWindow", page);
            Assert.Contains("ExportAuditAction.Print", page);
            Assert.Contains("ExportAuditAction.Export", page);
            // قائمة عملاء المورد المتميزين باقية كما عدّلها الوكيل السابق
            Assert.Contains("DistinctStatementClientIds", page);

            string dialog = ReadSource(
                "Views", "SupplierExtractSelectionWindow.xaml");
            // التحديد الجماعي للمستحق فقط باسمه الصريح، لا
            // «تحديد الكل» يعيد إدخال المسدد/غير المعتمد صامتًا
            Assert.Contains("Content=\"تحديد المستحق فقط\"", dialog);
            Assert.DoesNotContain("Content=\"تحديد الكل\"", dialog);
            Assert.Contains("التحديد الافتراضي للمعتمد غير المسدد كليًا فقط", dialog);
            Assert.Contains("x:Name=\"SelectionWarningText\"", dialog);
            Assert.Contains("Content=\"إلغاء التحديد\"", dialog);
            Assert.Contains("IsChecked=\"{Binding IsSelected", dialog);
            Assert.Contains("Content=\"إصدار المستخلص\"", dialog);
            // خانات التعليق (افتراضي 5) والاستقطاعين الاختياريين
            Assert.Contains("x:Name=\"RetentionPercentBox\"", dialog);
            Assert.Contains("Text=\"5\"", dialog);
            Assert.Contains("x:Name=\"AdvanceRecoveryBox\"", dialog);
            Assert.Contains("x:Name=\"OtherDeductionsBox\"", dialog);

            string dialogCode = ReadSource(
                "Views", "SupplierExtractSelectionWindow.xaml.cs");
            Assert.Contains("TryParseOptions", dialogCode);
            Assert.Contains("Options = options;", dialogCode);
            // تنبيه لحظي عند إدخال بند خارج التحديد الافتراضي
            Assert.Contains("SelectionWarningText", dialogCode);
            Assert.Contains("!line.IsEligibleForDefaultSelection", dialogCode);
            Assert.Contains("أُدخل يدويًا", dialogCode);

            // نافذة الطباعة تحترم الوضع المضغوط الرأسي افتراضيًا
            string printWindow = ReadSource(
                "Views", "PrintPreviewWindow.xaml.cs");
            Assert.Contains("PrintOptions.PreferredOrientation(document)",
                printWindow);

            // المستخلص عرض/اعتماد فقط: منطقُه بلا قاعدة بيانات ولا حفظ
            string logic = ReadSource("Services", "SupplierExtractLogic.cs");
            Assert.DoesNotContain("SaveChanges", logic);
            Assert.DoesNotContain("AppDbContext", logic);
        }
    }
}
