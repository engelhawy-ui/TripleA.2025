using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>اختبارات نواة التصدير الموحدة (مرحلة 1) على بيانات اصطناعية فقط.</summary>
    public class ExportCoreTests
    {
        private static ReportDocument SampleStatement()
        {
            var doc = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = "مكتب تريبل إيه للاستشارات الهندسية",
                    ReportType = "كشف حساب عميل",
                    Title = "كشف حساب عميل",
                    EntityName = "عميل تجريبي <script>alert(1)</script>",
                    EntityCode = "C-999",
                    PeriodText = "01/01/2026 - 31/01/2026",
                    AppliedFilters = new List<string> { "الحالة: الكل" },
                    IssuedAt = new DateTime(2026, 1, 31, 10, 30, 0),
                    UserName = "مستخدم تجريبي"
                }
            };

            doc.Sections.Add(new SummarySection
            {
                Title = "ملخص الحساب",
                Metrics = new List<SummaryMetric>
                {
                    new("إجمالي الوارد", ReportValue.FromMoney(20000m), SummaryEmphasis.Income),
                    new("إجمالي المنصرف", ReportValue.FromMoney(3350m), SummaryEmphasis.Expense),
                    new("الرصيد المتبقي", ReportValue.FromMoney(16650m), SummaryEmphasis.Total)
                }
            });

            doc.Sections.Add(new TableSection
            {
                Title = "دفتر الحركات",
                SheetName = "دفتر الحركات",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("desc", "البيان", ReportValueKind.Text, 34),
                    new("ref", "المرجع", ReportValueKind.Text, 14, ReportAlignment.Center),
                    new("debit", "مدين", ReportValueKind.Money, 16, ReportAlignment.Center, isSummable: true),
                    new("credit", "دائن", ReportValueKind.Money, 16, ReportAlignment.Center, isSummable: true)
                },
                Rows = new List<ReportRow>
                {
                    ReportRow.Data(ReportValue.FromDate(new DateTime(2026, 1, 5)),
                        ReportValue.FromText("دفعة واردة"), ReportValue.FromText("PAY-1"),
                        ReportValue.FromMoney(20000m), ReportValue.FromMoney(0m)),
                    ReportRow.Data(ReportValue.FromDate(new DateTime(2026, 1, 10)),
                        ReportValue.FromText("فاتورة مشتريات"), ReportValue.FromText("PI-1"),
                        ReportValue.FromMoney(0m), ReportValue.FromMoney(1250m)),
                    ReportRow.Data(ReportValue.FromDate(new DateTime(2026, 1, 12)),
                        ReportValue.FromText("=SUM(A1:A2) وصف يبدأ بعلامة"), ReportValue.FromText("PI-2"),
                        ReportValue.FromMoney(0m), ReportValue.FromMoney(2100m)),
                    ReportRow.Total(ReportValue.Empty, ReportValue.FromText("الإجمالي"),
                        ReportValue.Empty, ReportValue.Empty, ReportValue.Empty)
                }
            });

            var invoice = new GroupSection
            {
                Title = "فاتورة PI-1 — مورد تجريبي",
                Subtitle = "تاريخ الفاتورة: 10/01/2026 — الإجمالي المعتمد: 1,250.00 ج.م",
                SheetName = "بنود الفواتير"
            };
            invoice.Children.Add(new TableSection
            {
                Title = "بنود فاتورة PI-1",
                Columns = new List<ReportColumn>
                {
                    new("item", "البند", ReportValueKind.Text, 30),
                    new("unit", "الوحدة", ReportValueKind.Text, 12, ReportAlignment.Center),
                    new("qty", "الكمية", ReportValueKind.Quantity, 12, ReportAlignment.Center),
                    new("price", "السعر", ReportValueKind.Money, 14, ReportAlignment.Center),
                    new("total", "إجمالي البند", ReportValueKind.Money, 16, ReportAlignment.Center, isSummable: true)
                },
                Rows = new List<ReportRow>
                {
                    ReportRow.Data(ReportValue.FromText("أسمنت"), ReportValue.FromText("طن"),
                        ReportValue.FromQuantity(2m), ReportValue.FromMoney(400m), ReportValue.FromMoney(800m)),
                    ReportRow.Data(ReportValue.FromText("رمل"), ReportValue.FromText("م3"),
                        ReportValue.FromQuantity(3m), ReportValue.FromMoney(100m), ReportValue.FromMoney(300m)),
                    ReportRow.Subtotal(ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromText("مجموع البنود"), ReportValue.Empty),
                    ReportRow.Reconciliation(ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromText("تسوية (خصم/ضريبة/فرق)"), ReportValue.FromMoney(150m)),
                    ReportRow.Total(ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromText("إجمالي الفاتورة"), ReportValue.FromMoney(1250m))
                }
            });
            doc.Sections.Add(invoice);

            doc.Sections.Add(new TableSection
            {
                Title = "جدول فارغ",
                Columns = new List<ReportColumn> { new("x", "بيان") },
                Rows = new List<ReportRow>()
            });

            return doc;
        }

        private static byte[] Generate(IReportWriter writer, ReportDocument doc)
        {
            using var stream = new MemoryStream();
            writer.Write(doc, stream);
            return stream.ToArray();
        }

        [Fact]
        public void Excel_TypedCellsLiveFormulasAndInvoiceDetail()
        {
            var bytes = Generate(new ExcelReportWriter(), SampleStatement());
            using var stream = new MemoryStream(bytes);
            using var workbook = new XLWorkbook(stream);

            Assert.Equal(4, workbook.Worksheets.Count); // ملخص + دفتر + بنود + جدول فارغ
            Assert.All(workbook.Worksheets, ws => Assert.True(ws.RightToLeft));
            Assert.DoesNotContain(workbook.Worksheets,
                ws => ws.Name.Contains("المباني") || ws.Name.Contains("الخرسانات"));

            var ledger = workbook.Worksheet("دفتر الحركات");
            // خلية تاريخ حقيقية وخلية مبلغ رقمية
            var dateCell = ledger.CellsUsed().First(c => c.DataType == XLDataType.DateTime);
            Assert.Equal(new DateTime(2026, 1, 5), dateCell.GetDateTime());
            Assert.Contains(ledger.CellsUsed(),
                c => c.DataType == XLDataType.Number && Math.Abs(c.GetDouble() - 20000d) < 0.001);
            // إجمالي بصيغة SUM حية لا قيمة ثابتة
            Assert.Contains(ledger.CellsUsed(),
                c => c.HasFormula && c.FormulaA1.Contains("SUM"));
            Assert.NotNull(ledger.AutoFilter);
            Assert.True(ledger.SheetView.SplitRow > 0); // تجميد رأس

            var items = workbook.Worksheet("بنود الفواتير");
            var allText = string.Join("|", items.CellsUsed().Select(c => c.GetString()));
            Assert.Contains("أسمنت", allText);
            Assert.Contains("تسوية", allText);
            Assert.Contains(items.CellsUsed(),
                c => c.HasFormula && c.FormulaA1.Contains("SUM")); // مجموع البنود حي
        }

        [Fact]
        public void Excel_StackedSummaryOverTable_HasNoDeepFreeze()
        {
            // ملخص مكدس فوق جدول في ورقة واحدة (كفاتورة الشراء):
            // تجميد كل الصفوف حتى رأس الجدول العميق كان يثبّت
            // أكثر من نصف الشاشة ويحرّك العرض مع كل سهم لأسفل.
            var doc = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = "مكتب تجريبي",
                    Title = "مستند مكدس تجريبي",
                    IssuedAt = new DateTime(2026, 1, 31, 10, 30, 0),
                    UserName = "مستخدم تجريبي"
                },
                Sections = new List<ReportSection>
                {
                    new SummarySection
                    {
                        Title = "بيانات تجريبية", SheetName = "ورقة واحدة",
                        Metrics = Enumerable.Range(1, 9).Select(i =>
                            new SummaryMetric($"بيان {i}",
                                ReportValue.FromText($"قيمة {i}"))).ToList()
                    },
                    new TableSection
                    {
                        Title = "بنود تجريبية", SheetName = "ورقة واحدة",
                        Columns = new List<ReportColumn>
                        {
                            new("item", "البند", ReportValueKind.Text, 30),
                            new("total", "الإجمالي", ReportValueKind.Money, 16,
                                isSummable: true)
                        },
                        Rows = new List<ReportRow>
                        {
                            ReportRow.Data(ReportValue.FromText("بند"),
                                ReportValue.FromMoney(100m)),
                            ReportRow.Total(ReportValue.Empty,
                                ReportValue.Empty)
                        }
                    }
                }
            };

            var bytes = Generate(new ExcelReportWriter(), doc);
            using var stream = new MemoryStream(bytes);
            using var workbook = new XLWorkbook(stream);
            var sheet = workbook.Worksheet("ورقة واحدة");
            Assert.Equal(0, sheet.SheetView.SplitRow); // بلا تجميد عميق
            Assert.NotNull(sheet.AutoFilter);          // الفلتر باقٍ
            Assert.Contains(sheet.CellsUsed(), c => c.HasFormula);
            // تذييل الطباعة خارج منطقة المحتوى لا راكبًا عليها.
            Assert.True(sheet.PageSetup.Margins.Footer
                < sheet.PageSetup.Margins.Bottom);
        }

        [Fact]
        public void Html_EscapesEverythingAndShowsSameContent()
        {
            var html = new HtmlReportWriter().BuildHtml(SampleStatement());
            Assert.Contains("dir=\"rtl\"", html);
            Assert.Contains("&lt;script&gt;", html);
            Assert.DoesNotContain("<script>alert", html);
            Assert.Contains("كشف حساب عميل", html);
            Assert.Contains("فاتورة PI-1", html);
            Assert.Contains("أسمنت", html);
            Assert.Contains("16,650.00", html);   // المتبقي
            Assert.Contains("3,350.00", html);    // إجمالي الدائن محسوب من الصفوف
            Assert.Contains("لا توجد بيانات", html); // حالة فارغة صريحة
            Assert.Contains("@page", html);
            // الفاصلة المنقوطة والمسافة قبلها تميّز الخاصية القياسية عن
            // -webkit-print-color-adjust فلا يمر الاختبار بها وحدها.
            Assert.Contains("; print-color-adjust: exact;", html);
        }

        [Fact]
        public void Csv_BomFormulaInjectionAndRawNumbers()
        {
            var bytes = Generate(new CsvReportWriter(), SampleStatement());
            Assert.Equal(0xEF, bytes[0]);
            Assert.Equal(0xBB, bytes[1]);
            Assert.Equal(0xBF, bytes[2]);
            var text = Encoding.UTF8.GetString(bytes);
            Assert.Contains("'=SUM(A1:A2)", text);       // حقن صيغة معادَل
            Assert.Contains("20000.00", text);           // رقم خام بثقافة ثابتة
            Assert.DoesNotContain("20,000.00", text);
            Assert.Contains("3350.00", text);            // إجمالي محسوب
            Assert.Equal("'@cmd", CsvReportWriter.EscapeCell("@cmd"));
            Assert.Equal("\"a,\"\"b\"\"\"", CsvReportWriter.EscapeCell("a,\"b\""));
        }

        [Fact]
        public void Pdf_GeneratesValidPdfBytes()
        {
            var bytes = Generate(new PdfReportWriter(), SampleStatement());
            Assert.True(bytes.Length > 1000, $"PDF صغير جدًا: {bytes.Length} بايت");
            Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
        }

        [Fact]
        public void Pdf_LongTableSpansPagesWithExtractableContent()
        {
            var doc = SampleStatement();
            var table = new TableSection
            {
                Title = "جدول طويل",
                Columns = new List<ReportColumn>
                {
                    new("desc", "البيان", ReportValueKind.Text, 40),
                    new("amount", "المبلغ", ReportValueKind.Money, 16, ReportAlignment.Center, isSummable: true)
                }
            };
            for (var i = 1; i <= 120; i++)
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText($"حركة تجريبية رقم {i}"), ReportValue.FromMoney(i)));
            doc.Sections.Add(table);

            var bytes = Generate(new PdfReportWriter(), doc);
            using var reader = new iTextSharp.text.pdf.PdfReader(bytes);
            Assert.True(reader.NumberOfPages >= 3, $"صفحات أقل من المتوقع: {reader.NumberOfPages}");
            // لا مستخرج نص في iTextSharp LGPL؛ نفحص محتوى الصفحات المفكوك
            var content = string.Join("\n", Enumerable.Range(1, reader.NumberOfPages)
                .Select(p => Encoding.Latin1.GetString(reader.GetPageContent(p))));
            Assert.Contains("Tj", content); // محتوى نصي مرسوم فعلًا (الحروف مشفرة بمعرفات الخط)
        }

        [Fact]
        public void Pdf_EmptyTableSectionDoesNotCrash()
        {
            var doc = new ReportDocument
            {
                Header = new ReportHeader { Title = "تقرير فارغ", OfficeName = "مكتب تجريبي" }
            };
            doc.Sections.Add(new TableSection
            {
                Title = "بلا بيانات",
                Columns = new List<ReportColumn> { new("desc", "البيان") }
            });
            var bytes = Generate(new PdfReportWriter(), doc);
            Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
            using var reader = new iTextSharp.text.pdf.PdfReader(bytes);
            Assert.Equal(1, reader.NumberOfPages);
        }

        [Fact]
        public void Pdf_ManyMetaLines_AllDrawnHeaderExpandsNoTableOverlap()
        {
            // انحدار: الترويسة كانت ترسم 5 أسطر بيانات كحد أقصى
            // (Take(5)) وتسقط الباقي صامتًا، والهامش مقصوص عندها.
            // مستند بـ10 أسطر بيانات: تواصل + جهة + فترة + 6 فلاتر + إصدار.
            ReportDocument Doc(int filterCount)
            {
                var doc = new ReportDocument
                {
                    Header = new ReportHeader
                    {
                        OfficeName = "مكتب تجريبي",
                        OfficeWhatsApp = "01000000000",
                        OfficeWebsite = "example.invalid",
                        Title = "كشف تجريبي بترويسة طويلة",
                        EntityName = "جهة تجريبية",
                        EntityCode = "T-001",
                        PeriodText = "01/01/2026 - 31/12/2026",
                        AppliedFilters = Enumerable.Range(1, filterCount)
                            .Select(i => $"فلتر تجريبي رقم {i}").ToList(),
                        IssuedAt = new DateTime(2026, 12, 14, 19, 30, 0),
                        UserName = "مستخدم تجريبي"
                    }
                };
                doc.Sections.Add(new TableSection
                {
                    Title = "حركات تجريبية",
                    Columns = new List<ReportColumn>
                    {
                        new("desc", "البيان", ReportValueKind.Text, 40),
                        new("amount", "المبلغ", ReportValueKind.Money, 16,
                            ReportAlignment.Center, isSummable: true)
                    },
                    Rows = new List<ReportRow>
                    {
                        ReportRow.Data(ReportValue.FromText("حركة تجريبية"),
                            ReportValue.FromMoney(100m)),
                        ReportRow.Total(ReportValue.FromText("الإجمالي"),
                            ReportValue.Empty)
                    }
                });
                return doc;
            }

            // ارتفاع الترويسة يطابق عدد الأسطر بلا سقف، ويصغر عند
            // الكثرة الشديدة بدل تجاوز نصف الصفحة.
            Assert.Equal(60f, ITextPdfBuilder.MetaHeaderHeight(5, false));
            Assert.Equal(120f, ITextPdfBuilder.MetaHeaderHeight(10, false));
            Assert.True(ITextPdfBuilder.MetaHeaderHeight(30, false) < 30 * 12f);

            var inv = System.Globalization.CultureInfo.InvariantCulture;
            (double DividerY, List<double> Baselines, double MaxRectTop) Analyze(byte[] pdf)
            {
                using var reader = new iTextSharp.text.pdf.PdfReader(pdf);
                var content = Encoding.Latin1.GetString(reader.GetPageContent(1));
                var dividerY = double.NaN;
                foreach (System.Text.RegularExpressions.Match m in
                         System.Text.RegularExpressions.Regex.Matches(content,
                             @"([\d.]+) ([\d.]+) m\s+([\d.]+) ([\d.]+) l\s+S"))
                {
                    var y1 = double.Parse(m.Groups[2].Value, inv);
                    var y2 = double.Parse(m.Groups[4].Value, inv);
                    var width = Math.Abs(double.Parse(m.Groups[3].Value, inv)
                                         - double.Parse(m.Groups[1].Value, inv));
                    if (Math.Abs(y1 - y2) < 0.01 && width > 400)
                        dividerY = y1;
                }
                var baselines = System.Text.RegularExpressions.Regex
                    .Matches(content, @"1 0 0 1 ([\d.-]+) ([\d.-]+) Tm")
                    .Select(m => double.Parse(m.Groups[2].Value, inv)).ToList();
                var maxRectTop = System.Text.RegularExpressions.Regex
                    .Matches(content, @"([\d.-]+) ([\d.-]+) ([\d.-]+) ([\d.-]+) re")
                    .Select(m => double.Parse(m.Groups[2].Value, inv)
                                 + double.Parse(m.Groups[4].Value, inv))
                    .DefaultIfEmpty(double.NaN).Max();
                return (dividerY, baselines, maxRectTop);
            }

            var five = Analyze(Generate(new PdfReportWriter(), Doc(1)));   // 5 أسطر
            var ten = Analyze(Generate(new PdfReportWriter(), Doc(6)));    // 10 أسطر

            Assert.False(double.IsNaN(ten.DividerY), "خط فصل الترويسة غير موجود");
            // الترويسة اتسعت بمقدار الأسطر الخمسة الإضافية بالضبط.
            Assert.Equal(60d, five.DividerY - ten.DividerY, precision: 1);
            // عشرة خطوط أساس متميزة لأسطر البيانات فوق خط الفصل.
            var metaBaselines = ten.Baselines
                .Where(y => y > ten.DividerY && y < ten.DividerY + 10 * 12)
                .Select(y => Math.Round(y, 1)).Distinct().Count();
            Assert.Equal(10, metaBaselines);
            // لا تداخل: أعلى محتوى الجدول/القسم أسفل خط الفصل.
            Assert.True(ten.MaxRectTop < ten.DividerY,
                $"المحتوى يركب على الترويسة: أعلى مستطيل {ten.MaxRectTop} وخط الفصل {ten.DividerY}");
        }

        [Fact]
        public void FileName_SanitizedAndUnified()
        {
            var doc = SampleStatement();
            doc.Header.EntityName = "عميل/تجريبي: الأول";
            var service = new ExportService();
            var name = service.BuildFileName(doc, ExportFormat.Excel);
            Assert.EndsWith(".xlsx", name);
            Assert.DoesNotContain("/", name);
            Assert.DoesNotContain(":", name);
            Assert.DoesNotContain(" ", name);
            Assert.Equal("أ_ب", ExportService.SanitizeFileNamePart(" أ / ب "));
            Assert.Equal(string.Empty, ExportService.SanitizeFileNamePart("///"));
        }

        [Fact]
        public async Task GenerateAsync_ForcesExtensionAtomicallyAndLeavesNoTemp()
        {
            var dir = Path.Combine(Path.GetTempPath(), "TripleA_ExportTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var service = new ExportService();
                // المستخدم كتب امتدادًا خاطئًا: المحتوى Excel والامتداد يُفرض xlsx
                var result = await service.GenerateAsync(
                    SampleStatement(), ExportFormat.Excel, Path.Combine(dir, "كشف.html"));
                Assert.True(result.Success, result.ErrorMessage);
                Assert.EndsWith(".xlsx", result.FilePath);
                Assert.True(File.Exists(result.FilePath));
                Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
                // الملف XLSX حقيقي (ZIP)
                var head = File.ReadAllBytes(result.FilePath!).Take(2).ToArray();
                Assert.Equal(new byte[] { (byte)'P', (byte)'K' }, head);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public async Task GenerateAsync_InvalidDocumentFailsInArabic()
        {
            var service = new ExportService();
            var empty = new ReportDocument();
            var dir = Path.Combine(Path.GetTempPath(), "TripleA_ExportTests_" + Guid.NewGuid().ToString("N"));
            var result = await service.GenerateAsync(empty, ExportFormat.Html, Path.Combine(dir, "x.html"));
            Assert.False(result.Success);
            // رسالة التحقق العربية تمر كما هي لا خطأ عامًا
            Assert.Contains("لا يمكن تصدير التقرير:", result.ErrorMessage);
            Assert.DoesNotContain("حدث خطأ غير متوقع", result.ErrorMessage);
        }

        [Fact]
        public void AllFormats_CarrySameCoreContent()
        {
            var doc = SampleStatement();
            var html = new HtmlReportWriter().BuildHtml(doc);
            var csv = Encoding.UTF8.GetString(Generate(new CsvReportWriter(), doc));
            foreach (var token in new[] { "كشف حساب عميل", "PI-1", "أسمنت", "تسوية" })
            {
                Assert.Contains(token, html);
                Assert.Contains(token, csv);
            }
            var excel = Generate(new ExcelReportWriter(), doc);
            using var workbook = new XLWorkbook(new MemoryStream(excel));
            var allText = string.Join("|", workbook.Worksheets
                .SelectMany(ws => ws.CellsUsed()).Select(c => c.GetString()));
            foreach (var token in new[] { "كشف حساب عميل", "PI-1", "أسمنت", "تسوية" })
                Assert.Contains(token, allText);
        }
        [Fact]
        public void Excel_ManyStackedInvoiceTablesInOneSheetDoesNotOverflowFooter()
        {
            // انحدار بيانات حقيقية 2026-12-14: كشف عميل بعشرات الفواتير
            // المكدسة في ورقة «بنود الفواتير» كان يفشل Excel لأن تذييل
            // الصفحة يُضاف بعد كل جدول حتى يتجاوز حد 255 حرفًا.
            var doc = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = "مكتب تجريبي",
                    Title = "كشف حساب عميل",
                    IssuedAt = new DateTime(2026, 1, 31)
                }
            };
            for (var i = 1; i <= 40; i++)
            {
                var group = new GroupSection
                {
                    Title = $"فاتورة PI-{i}",
                    SheetName = "بنود الفواتير"
                };
                group.Children.Add(new TableSection
                {
                    Title = "بنود الفاتورة",
                    SheetName = "بنود الفواتير",
                    Columns = new List<ReportColumn>
                    {
                        new("item", "البند", ReportValueKind.Text, 30),
                        new("total", "الإجمالي", ReportValueKind.Money, 16,
                            ReportAlignment.Center, isSummable: true)
                    },
                    Rows = new List<ReportRow>
                    {
                        ReportRow.Data(ReportValue.FromText("بند تجريبي"),
                            ReportValue.FromMoney(100m)),
                        ReportRow.Total(ReportValue.FromText("الإجمالي"),
                            ReportValue.Empty)
                    }
                });
                doc.Sections.Add(group);
            }

            var excel = Generate(new ExcelReportWriter(), doc);
            using var workbook = new XLWorkbook(new MemoryStream(excel));
            var sheet = workbook.Worksheet("بنود الفواتير");
            // AddText(AllPages) يكتب النص في odd/even/firstFooter معًا،
            // لكن GetText(AllPages) بعد إعادة الفتح يرجع فارغًا في
            // ClosedXML (AllPages للكتابة المجمعة لا مخزن قراءة)،
            // فتُفحص المواضع الثلاثة الفعلية كلٌّ على حدة.
            foreach (var occurrence in new[]
            {
                XLHFOccurrence.OddPages,
                XLHFOccurrence.EvenPages,
                XLHFOccurrence.FirstPage
            })
            {
                var footer = sheet.PageSetup.Footer.Center.GetText(occurrence);
                Assert.True(footer.Length <= 255,
                    $"تذييل {occurrence} تجاوز 255 حرفًا: {footer.Length}");
                Assert.Contains("صفحة", footer);
            }
        }

    }
}
