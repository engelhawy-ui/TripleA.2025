using System.Globalization;
using System.IO;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>
    /// جدول واحد ملتقط من شاشة قسم كما هو معروض فيها حرفيًا
    /// (عناوين الأعمدة وقيم الخلايا بصيغة عرضها)، بلا إعادة
    /// حساب من مصدر آخر — فمجاميع التقرير تطابق الشاشة لأنها
    /// مجموع صفوفها المعروضة نفسها. الأعمدة القابلة للجمع
    /// معلنة بالاسم في الكتالوج، وقيمها تُقرأ أرقامًا مضبوطة
    /// عند بناء المستند؛ غيرها يبقى نصًا كما عُرض (أكواد
    /// وتواريخ وحالات لا تتحول أرقامًا).
    /// </summary>
    public sealed class SectionReportTable
    {
        public string Title { get; init; } = string.Empty;
        public IReadOnlyList<string> Columns { get; init; } =
            Array.Empty<string>();
        public IReadOnlyList<IReadOnlyList<string>> Rows { get; init; } =
            Array.Empty<IReadOnlyList<string>>();

        /// <summary>عمود قابل للجمع بعنوانه؛ IsMoney يفرّق
        /// مالًا (جنيه) عن عدد صحيح (مسارات/صلاحيات).</summary>
        public IReadOnlyList<(string Header, bool IsMoney)>
            SummableColumns { get; init; } =
            Array.Empty<(string, bool)>();
    }

    /// <summary>بيانات تقرير قسم واحدة تغذّي الطباعة والتصدير معًا.</summary>
    public sealed class SectionReportData
    {
        public string SectionKey { get; init; } = string.Empty;
        public string SectionTitle { get; init; } = string.Empty;
        public string ReportTitle { get; init; } = string.Empty;

        /// <summary>الجهة المختارة على الشاشة (اتحاد/عميل) إن وُجدت.</summary>
        public string? EntityName { get; init; }
        public string? PeriodText { get; init; }

        /// <summary>ختم صريح يظهر في الترويسة والملاحظات
        /// (مسودة ETA مثلًا) — لا تقرير بلا سياقه.</summary>
        public string? Stamp { get; init; }

        public IReadOnlyList<SectionReportTable> Tables { get; init; } =
            Array.Empty<SectionReportTable>();
        public IReadOnlyList<string> Notes { get; init; } =
            Array.Empty<string>();

        /// <summary>هل في أي جدول صف بيانات واحد على الأقل؟</summary>
        public bool HasData => Tables.Any(t => t.Rows.Count > 0);

        public int TotalRows => Tables.Sum(t => t.Rows.Count);
    }

    /// <summary>تعريف جدول شاشة داخل تقرير قسمه في الكتالوج.</summary>
    public sealed class SectionReportTableSpec
    {
        public string GridName { get; }
        public string TableTitle { get; }
        public IReadOnlyList<(string Header, bool IsMoney)>
            SummableColumns { get; }

        public SectionReportTableSpec(
            string gridName, string tableTitle,
            params (string Header, bool IsMoney)[] summableColumns)
        {
            GridName = gridName;
            TableTitle = tableTitle;
            SummableColumns = summableColumns;
        }
    }

    /// <summary>تعريف تقرير قسم واحد في الكتالوج الموحد.</summary>
    public sealed class SectionReportSpec
    {
        public string RouteKey { get; }
        public string SectionTitle { get; }
        public string ReportTitle { get; }
        public string? Stamp { get; }

        /// <summary>صلاحية قسم إضافية فوق Print/Export
        /// للبيانات الحساسة (رواتب)؛ null = لا إضافية.</summary>
        public AppPermission? RequiredPermission { get; }

        public IReadOnlyList<SectionReportTableSpec> Tables { get; }
        public IReadOnlyList<string> Notes { get; }

        public SectionReportSpec(
            string routeKey, string sectionTitle, string reportTitle,
            IReadOnlyList<SectionReportTableSpec> tables,
            string? stamp = null,
            AppPermission? requiredPermission = null,
            IReadOnlyList<string>? notes = null)
        {
            RouteKey = routeKey;
            SectionTitle = sectionTitle;
            ReportTitle = reportTitle;
            Tables = tables;
            Stamp = stamp;
            RequiredPermission = requiredPermission;
            Notes = notes ?? Array.Empty<string>();
        }
    }

    /// <summary>
    /// كتالوج تقارير أقسام خطة 4 التسعة (نقطة 11) + تبويب
    /// تشغيل اتحاد الملاك: لكل قسم تقرير واحد موحد يلتقط
    /// جداوله الرئيسية المعروضة بموجات الوثيقة (اتحاد وGL
    /// أولًا ثم الرقابة والموارد ثم CRM والموقع وETA ثم
    /// الموديولات وPostgreSQL)، وكلها موصولة بشريط واحد في
    /// الشاشة نفسها — لا خدمة يتيمة. مفاتيح المسارات نصوص
    /// ثابتة هنا حتى لا تعتمد طبقة التصدير على التنقّل.
    /// </summary>
    public static class SectionReportCatalog
    {
        public const string OwnersOperationsKey = "owners-union";
        public const string OwnersGovernanceKey = "plan4-owners-union";

        private static (string, bool) Money(string header) =>
            (header, true);
        private static (string, bool) Count(string header) =>
            (header, false);

        public static readonly IReadOnlyList<SectionReportSpec> All =
            new[]
            {
                // موجة 1 — اتحاد الملاك (حوكمة) وGL
                new SectionReportSpec(
                    OwnersGovernanceKey,
                    "اتحاد الملاك — الصناديق والحوكمة",
                    "ميزان صناديق الاتحاد وإيصالاته وأعمار متأخراته",
                    new[]
                    {
                        new SectionReportTableSpec(
                            "FundsGrid",
                            "أرصدة الصناديق (تصنيف فوق رصيد الاتحاد القائم)",
                            Money("افتتاحي"), Money("إيصالات واردة"),
                            Money("عكوس صادرة"),
                            Money("تحويلات واردة"),
                            Money("تحويلات صادرة"), Money("مصروفات"),
                            Money("ردود دفع مقدم"), Money("الرصيد")),
                        new SectionReportTableSpec(
                            "ReceiptsGrid", "إيصالات التحصيل",
                            Money("المبلغ")),
                        new SectionReportTableSpec(
                            "AgingGrid", "أعمار المتأخرات",
                            Money("غير مستحق بعد"),
                            Money("متأخر 1–30 يومًا"),
                            Money("متأخر 31–60 يومًا"),
                            Money("متأخر 61–90 يومًا"),
                            Money("متأخر أكثر من 90 يومًا"),
                            Money("إجمالي المتبقي"),
                            Money("إجمالي المتأخر")),
                    },
                    notes: new[]
                    {
                        "مجموع أرصدة الصناديق يساوي رصيد صندوق " +
                        "الاتحاد في تبويب «التشغيل والمال»؛ الصناديق " +
                        "تصنيف فوق المال القائم لا مال ثانٍ."
                    }),
                new SectionReportSpec(
                    "plan4-gl", "المحاسبة العامة GL",
                    "ميزان المراجعة والقيود المرحّلة",
                    new[]
                    {
                        new SectionReportTableSpec(
                            "TrialGrid", "ميزان المراجعة",
                            Money("حركة مدين"), Money("حركة دائن"),
                            Money("رصيد مدين"), Money("رصيد دائن")),
                        new SectionReportTableSpec(
                            "PostedGrid", "القيود المرحّلة",
                            Money("مدين"), Money("دائن")),
                    },
                    notes: new[]
                    {
                        "دفتر ظلّي (Shadow) — لا يمس الأرقام " +
                        "الرسمية القائمة حتى قرار التفعيل."
                    }),
                // موجة 2 — الرقابة المالية والموارد والشركاء
                new SectionReportSpec(
                    "plan4-finance-control",
                    "الرقابة المالية والتسوية",
                    "أعمار الالتزامات والالتزامات وتسوية البنك",
                    new[]
                    {
                        new SectionReportTableSpec(
                            "AgingPartiesGrid",
                            "أعمار الالتزامات والمستحقات بالطرف",
                            Money("إجمالي المفتوح"),
                            Money("المتأخر")),
                        new SectionReportTableSpec(
                            "CommitmentsGrid", "الالتزامات",
                            Money("الملتزم به"), Money("المفوتر"),
                            Money("المدفوع"), Money("غير مفوتر"),
                            Money("مفوتر غير مسدد"), Money("مقدمة"),
                            Money("فوترة زائدة"), Money("المتبقي")),
                        new SectionReportTableSpec(
                            "ReconScopesGrid", "تسوية البنك بالنطاق",
                            Money("مجموع الدليل"),
                            Money("مجموع الدفتر"), Money("الفرق")),
                    }),
                new SectionReportSpec(
                    "plan4-hr-partners",
                    "الموارد البشرية والشركاء",
                    "ملخص الرواتب والشركاء وتوزيع الأرباح",
                    new[]
                    {
                        // بنود المسير بلا سطر إجمالي: إشارة
                        // الاستقطاعات في العرض غير محسومة،
                        // فلا مجموع مخترع فوقها.
                        new SectionReportTableSpec(
                            "PayrollLinesGrid",
                            "بنود مسير الرواتب المعروض"),
                        new SectionReportTableSpec(
                            "PartnersGrid", "الشركاء",
                            Money("رأس مال افتتاحي"),
                            Money("جارٍ افتتاحي")),
                        new SectionReportTableSpec(
                            "DistributionGrid", "توزيع الأرباح",
                            Money("النصيب بالقرش")),
                    },
                    requiredPermission:
                        AppPermission.ManageEmployees,
                    notes: new[]
                    {
                        "بيانات حساسة (رواتب وشركاء): الإخراج " +
                        "بصلاحية القسم وصلاحية الطباعة/التصدير معًا."
                    }),
                // موجة 3 — CRM وضبط الموقع وETA
                new SectionReportSpec(
                    "plan4-crm", "CRM وعميل 360",
                    "الفرص والمتابعات المتأخرة",
                    new[]
                    {
                        new SectionReportTableSpec(
                            "OpportunitiesGrid", "الفرص",
                            Money("القيمة التقديرية"),
                            Money("القيمة المرجحة")),
                        new SectionReportTableSpec(
                            "OverdueTasksGrid", "متابعات متأخرة"),
                    }),
                new SectionReportSpec(
                    "plan4-site-control",
                    "ضبط الموقع والرسومات",
                    "يومية الموقع والرسومات وإصداراتها",
                    new[]
                    {
                        new SectionReportTableSpec(
                            "SiteGrid",
                            "بنود ضبط الموقع (RFI وملاحظات مفتوحة)"),
                        new SectionReportTableSpec(
                            "DrawingGrid", "الرسومات وإصداراتها"),
                    }),
                new SectionReportSpec(
                    "plan4-compliance", "الامتثال ETA والضرائب",
                    "مسودات مستندات ETA والملخص الضريبي",
                    new[]
                    {
                        new SectionReportTableSpec(
                            "EtaDocumentsGrid", "مستندات ETA",
                            Money("الإجمالي")),
                        new SectionReportTableSpec(
                            "ReportGroupsGrid",
                            "ملخص ضريبي بالكود",
                            Money("مجموع الأساس"),
                            Money("مجموع الضريبة/الخصم")),
                    },
                    stamp: "مسودة — لم تُرسل للضرائب"),
                // موجة 4 — الموديولات وPostgreSQL
                new SectionReportSpec(
                    "plan4-modules", "المديولات والطرف الموحد",
                    "صحة المديولات وقائمة الأطراف الموحدة",
                    new[]
                    {
                        new SectionReportTableSpec(
                            "ModulesGrid", "المديولات",
                            Count("مسارات"), Count("صلاحيات"),
                            Count("بحث")),
                        new SectionReportTableSpec(
                            "PartiesGrid", "الأطراف الموحدة"),
                    }),
                new SectionReportSpec(
                    "plan4-postgres", "PostgreSQL والترحيل",
                    "جاهزية الترحيل ونتائج تدقيق النموذج والمطابقة",
                    new[]
                    {
                        new SectionReportTableSpec(
                            "FindingsGrid", "نتائج تدقيق النموذج"),
                        new SectionReportTableSpec(
                            "MappingsGrid",
                            "خريطة أنواع الأعمدة إلى PostgreSQL"),
                        new SectionReportTableSpec(
                            "ReconciliationGrid",
                            "مطابقة المصدر والهدف"),
                    },
                    notes: new[]
                    {
                        "لا أسرار اتصال في هذا التقرير: جداول " +
                        "تدقيق ومطابقة معروضة على الشاشة فقط."
                    }),
                // تبويب تشغيل اتحاد الملاك (شريك الحوكمة في
                // الشاشة الموحدة) — كشف وحدة وتنبيهات.
                new SectionReportSpec(
                    OwnersOperationsKey,
                    "اتحاد الملاك — التشغيل والمال",
                    "كشف موقف الوحدات وتنبيهات الاستحقاق",
                    new[]
                    {
                        new SectionReportTableSpec(
                            "UnitBalancesGrid", "موقف كل وحدة",
                            Money("إجمالي المطالبات"),
                            Money("المسدد"), Money("المتبقي"),
                            Money("المتأخر"),
                            Money("مبلغه المتبقي")),
                        new SectionReportTableSpec(
                            "DueAlertsGrid",
                            "أقساط متأخرة أو قريبة الاستحقاق",
                            Money("المتبقي")),
                    },
                    notes: new[]
                    {
                        "المال هنا من جداول الاتحاد القائمة " +
                        "مصدرًا وحيدًا؛ صناديق تبويب الحوكمة " +
                        "تصنيف فوق رصيده لا مال ثانٍ."
                    }),
            };

        /// <summary>مفاتيح أقسام خطة 4 التسعة بترتيب موجاتها.</summary>
        public static readonly IReadOnlyList<string> Plan4RouteKeys =
            new[]
            {
                OwnersGovernanceKey, "plan4-gl",
                "plan4-finance-control", "plan4-hr-partners",
                "plan4-crm", "plan4-site-control",
                "plan4-compliance", "plan4-modules",
                "plan4-postgres"
            };

        public static SectionReportSpec? Find(string? routeKey) =>
            routeKey == null
                ? null
                : All.FirstOrDefault(s => string.Equals(
                    s.RouteKey, routeKey, StringComparison.Ordinal));
    }

    /// <summary>
    /// بناء مستند التقرير الموحد من بيانات قسم ملتقطة: ترويسة
    /// مكتب وقسم وتقرير وجهة وختم وتاريخ ومستخدم، وجداول
    /// بقيم مكتوبة النوع وسطر إجمالي للأعمدة المعلنة قابلة
    /// للجمع (خلية الإجمالي فارغة في المستند فيبني Excel
    /// صيغة SUM حية وتعرض باقي الصيغ مجموع صفوف البيانات
    /// نفسه)، وجدول فارغ بنص صريح لا صامت. منطق نقي بلا
    /// واجهة — يختبر دون WPF.
    /// </summary>
    public static class SectionReportBuilder
    {
        public const string EmptyReportMessage =
            "لا بيانات للفلاتر المختارة في هذا القسم — " +
            "لم يُنشأ ملف ولم تُرسل طباعة.";

        public static ReportDocument Build(
            SectionReportData data, string? officeName,
            string? userName, DateTime issuedAt)
        {
            var filters = new List<string>
            {
                $"القسم: {data.SectionTitle}",
                "المصدر: جداول الشاشة كما هي معروضة لحظة الإخراج"
            };
            if (!string.IsNullOrWhiteSpace(data.Stamp))
                filters.Add(data.Stamp!);

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    ReportType = data.ReportTitle,
                    Title = $"{data.SectionTitle} — {data.ReportTitle}",
                    EntityName = data.EntityName,
                    PeriodText = data.PeriodText,
                    AppliedFilters = filters,
                    IssuedAt = issuedAt,
                    UserName = userName
                }
            };

            foreach (var table in data.Tables)
            {
                // جدول لم يُلتقط من الشاشة (بلا أعمدة): قسم
                // نصي صريح بعنوانه، لا جدول مكسور التحقق.
                document.Sections.Add(table.Columns.Count == 0
                    ? new TextSection
                    {
                        Title = table.Title,
                        Paragraphs = new List<string>
                        {
                            "لا بيانات للفلاتر المختارة في هذا الجدول."
                        }
                    }
                    : BuildTable(table));
            }

            var notes = new List<string>();
            if (!string.IsNullOrWhiteSpace(data.Stamp))
                notes.Add(data.Stamp!);
            notes.AddRange(data.Notes);
            if (notes.Count > 0)
            {
                document.Sections.Add(new TextSection
                {
                    Title = "ملاحظات",
                    Paragraphs = notes
                });
            }
            document.ThrowIfInvalid();
            return document;
        }

        private static TableSection BuildTable(SectionReportTable table)
        {
            var summable = new Dictionary<int, bool>();
            for (int i = 0; i < table.Columns.Count; i++)
            {
                var spec = table.SummableColumns.FirstOrDefault(
                    s => string.Equals(s.Header, table.Columns[i],
                        StringComparison.Ordinal));
                if (spec.Header != null)
                    summable[i] = spec.IsMoney;
            }

            var section = new TableSection
            {
                Title = table.Title,
                EmptyText =
                    "لا بيانات للفلاتر المختارة في هذا الجدول.",
                Columns = table.Columns.Select((header, i) =>
                    new ReportColumn(
                        $"c{i}", header,
                        summable.TryGetValue(i, out bool isMoney)
                            ? (isMoney
                                ? ReportValueKind.Money
                                : ReportValueKind.Number)
                            : ReportValueKind.Text,
                        width: 18,
                        isSummable: summable.ContainsKey(i)))
                    .ToList()
            };

            foreach (var row in table.Rows)
            {
                var cells = new List<ReportValue>();
                for (int i = 0; i < table.Columns.Count; i++)
                {
                    string text = i < row.Count ? row[i] ?? "" : "";
                    if (summable.TryGetValue(i, out bool isMoney)
                        && TryParseNumber(text, out decimal value))
                    {
                        cells.Add(isMoney
                            ? ReportValue.FromMoney(value)
                            : ReportValue.FromNumber(value));
                    }
                    else
                    {
                        cells.Add(ReportValue.FromText(
                            string.IsNullOrWhiteSpace(text)
                                ? null : text.Trim()));
                    }
                }
                section.Rows.Add(ReportRow.Data(cells.ToArray()));
            }

            if (summable.Count > 0 && table.Rows.Count > 0)
            {
                var totalCells = new List<ReportValue>();
                bool labelPlaced = false;
                for (int i = 0; i < table.Columns.Count; i++)
                {
                    if (summable.ContainsKey(i))
                    {
                        // فارغة قصدًا: Excel يبني SUM حية
                        // وباقي الصيغ تعرض مجموع البيانات.
                        totalCells.Add(ReportValue.Empty);
                    }
                    else if (!labelPlaced)
                    {
                        totalCells.Add(
                            ReportValue.FromText("الإجمالي"));
                        labelPlaced = true;
                    }
                    else
                    {
                        totalCells.Add(ReportValue.Empty);
                    }
                }
                section.Rows.Add(
                    ReportRow.Total(totalCells.ToArray()));
            }
            return section;
        }

        /// <summary>
        /// قراءة رقم معروض (فواصل آلاف، سالب بقوسين أو شرطة،
        /// أرقام عربية مشرقية) قيمةً مضبوطة. ما لا يُقرأ رقمًا
        /// يبقى نصًا في خليته ولا يدخل المجموع.
        /// </summary>
        public static bool TryParseNumber(
            string? text, out decimal value)
        {
            value = 0m;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string cleaned = text.Trim()
                .Replace(",", string.Empty)
                .Replace("٬", string.Empty)
                .Replace("٫", ".")
                .Replace("−", "-")
                .Replace("%", string.Empty)
                .Replace("٪", string.Empty)
                .Trim();
            // أرقام عربية مشرقية إلى غربية
            cleaned = new string(cleaned.Select(c =>
                c >= '٠' && c <= '٩' ? (char)('0' + (c - '٠')) : c)
                .ToArray());
            bool parenthesized = cleaned.StartsWith("(")
                && cleaned.EndsWith(")");
            if (parenthesized)
                cleaned = "-" + cleaned[1..^1].Trim();
            if (cleaned is "-" or "—" or "–") return false;
            return decimal.TryParse(cleaned,
                NumberStyles.Number | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out value);
        }
    }

    /// <summary>نتيجة إخراج تقرير قسم (طباعة).</summary>
    public sealed class SectionReportOutputResult
    {
        public bool Success { get; init; }
        public string? ErrorMessage { get; init; }

        public static SectionReportOutputResult Ok() =>
            new() { Success = true };
        public static SectionReportOutputResult Fail(string message) =>
            new() { Success = false, ErrorMessage = message };
    }

    /// <summary>
    /// خدمة طباعة/تصدير أقسام خطة 4 الموحدة (نقطة 11): قاعدة
    /// واحدة لكل قسم — فحص بيانات فارغة وصلاحية قسم حساسة
    /// هنا، وصلاحيتا Print/Export وتدقيق الإخراج مركزيًا في
    /// ExportService/ShellPrintService القائمتين، بلا مسار
    /// طباعة جانبي. حوار الحفظ والرسائل في شريط الواجهة
    /// (Views) حتى تبقى الخدمة بلا WPF.
    /// </summary>
    public static class SectionReportService
    {
        /// <summary>رسالة رفض عربية أو null إن جاز الإخراج.</summary>
        public static string? ValidateForOutput(
            SectionReportData data, SectionReportSpec spec)
        {
            if (!data.HasData)
                return SectionReportBuilder.EmptyReportMessage;
            if (spec.RequiredPermission is AppPermission required
                && !PermissionService.CanCurrentUser(required))
            {
                return PermissionService.DeniedMessage(
                    PermissionService.CurrentRole, required);
            }
            return null;
        }

        /// <summary>مستند التقرير جاهزًا لحوار تصدير الواجهة.</summary>
        public static ReportDocument BuildDocument(
            SectionReportData data) =>
            SectionReportBuilder.Build(
                data, CompanyInfoService.CompanyName,
                CurrentUser.LoggedInUser?.Username, DateTime.Now);

        /// <summary>
        /// طباعة التقرير: توليد PDF مؤقت بسياق طباعة مدقّق ثم
        /// إرساله للطابعة الافتراضية عبر ShellPrintService
        /// (فحص Print وتدقيق النتيجة عنده)، وحذف المؤقت بعدها.
        /// </summary>
        public static async Task<SectionReportOutputResult>
            PrintAsync(SectionReportData data, SectionReportSpec spec)
        {
            if (ValidateForOutput(data, spec) is string denied)
                return SectionReportOutputResult.Fail(denied);
            if (!PermissionService.CanCurrentUser(AppPermission.Print))
            {
                return SectionReportOutputResult.Fail(
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole,
                        AppPermission.Print));
            }

            ReportDocument document = BuildDocument(data);
            var audit = new ExportAuditContext(
                ExportAuditAction.Print, data.ReportTitle,
                document.Header.Title, data.EntityName,
                periodText: data.PeriodText);
            string directory = Path.Combine(
                AppProfile.TempRoot, "section-reports");
            string target = Path.Combine(directory,
                $"{spec.RouteKey}-{Guid.NewGuid():N}.pdf");
            try
            {
                var generated = await new ExportService()
                    .GenerateAsync(document, ExportFormat.Pdf, target,
                        auditContext: audit)
                    .ConfigureAwait(false);
                if (!generated.Success
                    || string.IsNullOrWhiteSpace(generated.FilePath))
                {
                    return SectionReportOutputResult.Fail(
                        generated.ErrorMessage
                        ?? "تعذر توليد ملف الطباعة.");
                }
                ShellPrintService.PrintFile(
                    generated.FilePath, copies: 1,
                    auditContext: audit);
                return SectionReportOutputResult.Ok();
            }
            catch (Exception ex)
            {
                return SectionReportOutputResult.Fail(
                    "تعذرت الطباعة: " + ex.Message);
            }
            finally
            {
                try
                {
                    if (File.Exists(target)) File.Delete(target);
                }
                catch
                {
                    // مؤقت يتيم أفضل من إخفاء نتيجة الطباعة.
                }
            }
        }
    }
}
