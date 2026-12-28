
namespace SimpleAccountingAppNew.Services.Plan4.CodeHealth
{
    /// <summary>
    /// خطة 4 / موجة 3 تقليل الكود: كشف تكرار فعلي وخطة توحيد
    /// بلا حذف. هذه الموجة لا تحذف ولا تنقل سطرًا واحدًا من
    /// الكود القائم؛ ناتجها فقط: (1) كاشف كتل مكررة حرفيًا
    /// بعد التطبيع يعمل على DTO نصية (SourceFileDto) بلا قرص،
    /// و(2) كتالوج مرشحين مقاسين فعليًا في المستودع بتاريخ
    /// 2026-12-27 مع خطة توحيد مرحلية لكل مرشح، و(3) مدقق
    /// خطة يفرض: اختبار توصيف قبل أي استخراج، وترحيل نسخة
    /// واحدة أولًا، وحذف النسخ المكررة لا يتم إلا في موجة
    /// لاحقة باعتماد منفصل بعد إثبات التكافؤ.
    ///
    /// أرقام القياس الأساس (2026-12-27، استبعاد Migrations
    /// وobj/bin والاختبارات وInstaller/tools): 737 ملف .cs،
    /// 141,753 سطر كود بعد التطبيع (بلا فارغ/تعليق/قوس وحده)،
    /// و70 كتلة مكررة قصوى بطول 8 أسطر فأكثر بعد استبعاد
    /// ترويسات using/namespace، مجموع وفوراتها الخام نحو
    /// 1,305 أسطر. الوفورات الخام = (النسخ-1) × طول الكتلة،
    /// والصافية تقدير بعد كلفة المساعد المشترك ونداءاته.
    /// مرشحو الكتالوج متداخلون جزئيًا (كتل داخل مرشح أكبر)
    /// فمجموع وفوراتهم ليس رقمًا قابلًا للجمع المباشر.
    /// </summary>
    public enum DedupKind
    {
        /// <summary>كتلة أسطر متطابقة بعد التطبيع.</summary>
        ExactBlock,
        /// <summary>هيكل تفويض/دورة حياة منسوخ بين شاشات.</summary>
        StructuralBoilerplate,
        /// <summary>ترويسات using مكررة رغم ImplicitUsings.</summary>
        HeaderBoilerplate,
        /// <summary>شكل خصائص نموذج EF مكرر بين كيانات.</summary>
        ModelShape,
        /// <summary>نمط/مساعد صغير مكرر التعريف.</summary>
        RepeatedPattern,
    }

    public enum DedupRisk
    {
        Low,
        Medium,
        High,
    }

    /// <summary>موضع نسخة واحدة: ملف وسطر بداية (1-based).</summary>
    public sealed record DedupOccurrenceDto(string File, int StartLine);

    /// <summary>
    /// كتلة مكررة قصوى مكتشفة: لا تُبلَّغ كتلة جزئية محتواة
    /// داخل كتلة أكبر بنفس النسخ، حتى لا تتضخم الوفورات.
    /// </summary>
    public sealed record DedupBlockDto(
        int NormalizedLines,
        IReadOnlyList<DedupOccurrenceDto> Occurrences,
        string FirstLinePreview)
    {
        public int GrossSavingLines =>
            NormalizedLines * Math.Max(0, Occurrences.Count - 1);

        /// <summary>صافي تقديري بعد كلفة المساعد المشترك.</summary>
        public int NetSavingLines(int sharedHelperOverheadLines) =>
            Math.Max(0, GrossSavingLines - sharedHelperOverheadLines);
    }

    /// <summary>سطر مُطبَّع واحد يتكرر عبر ملفات كثيرة.</summary>
    public sealed record RepeatedLineDto(
        string Line, int Occurrences, int FileCount);

    /// <summary>
    /// مرشح توحيد مقاس فعليًا. لا حذف في هذه الموجة:
    /// RemovalRequiresSeparateApproval ثابتة true لكل مرشح،
    /// وDeferred تعني لا يُبدأ به قبل موجته الخاصة (هجرة EF
    /// أو توافق تجزئة مزامنة) مهما كانت وفوراته.
    /// </summary>
    public sealed record DedupCandidateDto(
        string Id,
        string TitleAr,
        DedupKind Kind,
        DedupRisk Risk,
        bool Deferred,
        int Occurrences,
        int BlockLines,
        int GrossSavingLines,
        int EstimatedNetSavingLines,
        IReadOnlyList<string> EvidenceFiles,
        string EvidenceNoteAr,
        string ProposedHomeAr,
        IReadOnlyList<string> PlanStepsAr,
        IReadOnlyList<string> GuardrailsAr)
    {
        public bool RemovalRequiresSeparateApproval => true;
        public bool ThisWaveDeletesNothing => true;
    }

    /// <summary>
    /// كاشف تكرار حرفي بعد التطبيع: قصّ الفراغات وتوحيدها،
    /// حذف الفارغ والتعليق والقوس وحده، واختياريًا حذف
    /// ترويسات using/namespace حتى لا تتصدر النتائجَ كتلُ
    /// الترويسات في الـpartials المرقّمة. التكرار الدلالي
    /// (نفس المنطق بأسماء مختلفة) لا يدّعيه هذا الكاشف؛
    /// مرشحوه في الكتالوج موثقون يدويًا بأدلتهم.
    /// </summary>
    public static class DedupBlockDetector
    {
        private sealed record NormLine(int Number, string Text);

        public static IReadOnlyList<DedupBlockDto> FindExactBlocks(
            IReadOnlyList<SourceFileDto> files,
            int minLines = 8,
            bool excludeHeaders = true)
        {
            if (files == null) throw new ArgumentNullException(nameof(files));
            if (minLines < 3)
                throw new ArgumentOutOfRangeException(nameof(minLines),
                    "حد أدنى 3 أسطر حتى لا تفيض النتائج بتطابقات تافهة");

            var parsed = new List<(string Path, List<NormLine> Lines)>();
            foreach (SourceFileDto file in files)
            {
                string path = LogicalUnitMeasurer.NormalizePath(file.RelativePath);
                parsed.Add((path, Normalize(file.Text, excludeHeaders)));
            }

            // بذور: كل نافذة بطول minLines مفتاحها نصها المُطبَّع.
            var seeds = new Dictionary<string, List<(int File, int Index)>>(
                StringComparer.Ordinal);
            for (int f = 0; f < parsed.Count; f++)
            {
                List<NormLine> lines = parsed[f].Lines;
                for (int i = 0; i + minLines <= lines.Count; i++)
                {
                    string key = string.Join("\n",
                        lines.Skip(i).Take(minLines).Select(l => l.Text));
                    if (!seeds.TryGetValue(key, out var list))
                        seeds[key] = list = new List<(int, int)>();
                    list.Add((f, i));
                }
            }

            var raw = new List<(int Length, List<(int File, int Index)> Occ)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (List<(int File, int Index)> occ in seeds.Values)
            {
                if (occ.Count < 2) continue;

                // تمديد أقصى للأمام والخلف ما دامت كل النسخ متفقة.
                int length = minLines;
                while (occ.All(o => o.Index + length < parsed[o.File].Lines.Count)
                       && occ.Select(o => parsed[o.File].Lines[o.Index + length].Text)
                             .Distinct(StringComparer.Ordinal).Count() == 1)
                    length++;
                int back = 0;
                while (occ.All(o => o.Index - back - 1 >= 0)
                       && occ.Select(o => parsed[o.File].Lines[o.Index - back - 1].Text)
                             .Distinct(StringComparer.Ordinal).Count() == 1)
                    back++;
                length += back;

                var starts = occ
                    .Select(o => (o.File, Index: o.Index - back))
                    .OrderBy(o => parsed[o.File].Path, StringComparer.Ordinal)
                    .ThenBy(o => o.Index)
                    .ToList();

                // نسخ متداخلة في نفس الملف لا تُحسب مرتين.
                var kept = new List<(int File, int Index)>();
                foreach (var s in starts)
                {
                    bool overlaps = kept.Any(k => k.File == s.File
                        && s.Index < k.Index + length
                        && k.Index < s.Index + length);
                    if (!overlaps) kept.Add(s);
                }
                if (kept.Count < 2) continue;

                string identity = length + "|" + string.Join(";",
                    kept.Select(k => parsed[k.File].Path + "@" + k.Index));
                if (!seen.Add(identity)) continue;

                raw.Add((length, kept));
            }

            // إسقاط أي كتلة محتواة بالكامل داخل كتلة أخرى
            // (بفهارس الأسطر المُطبَّعة لا أرقام الأسطر الأصلية):
            // كل نسخة منها تقع داخل مدى نسخة من الكبرى.
            var maximal = raw.Where(b => !raw.Any(other =>
                !ReferenceEquals(other.Occ, b.Occ)
                && other.Length > b.Length
                && b.Occ.All(o => other.Occ.Any(x =>
                    x.File == o.File
                    && x.Index <= o.Index
                    && o.Index + b.Length <= x.Index + other.Length))))
                .Select(b => new DedupBlockDto(
                    b.Length,
                    b.Occ.Select(k => new DedupOccurrenceDto(
                        parsed[k.File].Path,
                        parsed[k.File].Lines[k.Index].Number)).ToList(),
                    parsed[b.Occ[0].File].Lines[b.Occ[0].Index].Text))
                .ToList();

            return maximal
                .OrderByDescending(b => b.GrossSavingLines)
                .ThenByDescending(b => b.NormalizedLines)
                .ThenBy(b => b.Occurrences[0].File, StringComparer.Ordinal)
                .ThenBy(b => b.Occurrences[0].StartLine)
                .ToList();
        }

        /// <summary>
        /// أسطر مفردة تتكرر عبر ملفات كثيرة (أنماط صغيرة لا
        /// تبلغ طول كتلة): يستبعد التافه والقصير والترويسات.
        /// </summary>
        public static IReadOnlyList<RepeatedLineDto> FindRepeatedLines(
            IReadOnlyList<SourceFileDto> files, int minFiles = 5)
        {
            if (files == null) throw new ArgumentNullException(nameof(files));
            if (minFiles < 2)
                throw new ArgumentOutOfRangeException(nameof(minFiles));

            var counts = new Dictionary<string, (int Occ, HashSet<string> Files)>(
                StringComparer.Ordinal);
            foreach (SourceFileDto file in files)
            {
                string path = LogicalUnitMeasurer.NormalizePath(file.RelativePath);
                foreach (NormLine line in Normalize(file.Text, excludeHeaders: true))
                {
                    if (line.Text.Length < 16 || IsTrivial(line.Text)) continue;
                    if (!counts.TryGetValue(line.Text, out var entry))
                        entry = (0, new HashSet<string>(StringComparer.Ordinal));
                    entry.Occ++;
                    entry.Files.Add(path);
                    counts[line.Text] = entry;
                }
            }

            return counts
                .Where(kv => kv.Value.Files.Count >= minFiles)
                .Select(kv => new RepeatedLineDto(
                    kv.Key, kv.Value.Occ, kv.Value.Files.Count))
                .OrderByDescending(r => r.FileCount)
                .ThenByDescending(r => r.Occurrences)
                .ThenBy(r => r.Line, StringComparer.Ordinal)
                .ToList();
        }

        private static bool IsTrivial(string line) =>
            line.StartsWith("return ", StringComparison.Ordinal)
            || line.StartsWith("return;", StringComparison.Ordinal)
            || line is "else" or "break;" or "continue;" or "get;" or "set;";

        private static List<NormLine> Normalize(string text, bool excludeHeaders)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            var result = new List<NormLine>();
            bool inBlockComment = false;
            string[] rawLines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < rawLines.Length; i++)
            {
                string s = rawLines[i].Trim();
                if (inBlockComment)
                {
                    int end = s.IndexOf("*/", StringComparison.Ordinal);
                    if (end < 0) continue;
                    s = s.Substring(end + 2).Trim();
                    inBlockComment = false;
                }
                if (s.StartsWith("/*", StringComparison.Ordinal))
                {
                    int end = s.IndexOf("*/", 2, StringComparison.Ordinal);
                    if (end < 0) { inBlockComment = true; continue; }
                    s = s.Substring(end + 2).Trim();
                }
                // تعليق ذيلي: لا نقصّ داخل نص مقتبس.
                int comment = s.IndexOf("//", StringComparison.Ordinal);
                if (comment >= 0
                    && s.Take(comment).Count(c => c == '"') % 2 == 0)
                    s = s.Substring(0, comment).Trim();

                s = string.Join(" ",
                    s.Split(new[] { ' ', '\t' },
                        StringSplitOptions.RemoveEmptyEntries));
                if (s.Length == 0 || s is "{" or "}" or "};" or "{ }")
                    continue;
                if (excludeHeaders && IsHeader(s)) continue;
                result.Add(new NormLine(i + 1, s));
            }
            return result;
        }

        private static bool IsHeader(string line) =>
            line.StartsWith("using ", StringComparison.Ordinal)
            || line.StartsWith("namespace ", StringComparison.Ordinal)
            || line.StartsWith("[assembly", StringComparison.Ordinal)
            || line.StartsWith("#region", StringComparison.Ordinal)
            || line.StartsWith("#endregion", StringComparison.Ordinal)
            || line.StartsWith("#nullable", StringComparison.Ordinal);
    }

    /// <summary>
    /// كتالوج المرشحين المقاسين وخطة التوحيد المرحلية.
    /// ترتيب التنفيذ المقترح: الأقل مخاطرة أولًا ثم الأعلى
    /// صافي وفورات، والمؤجَّل (Deferred) في الآخر دائمًا.
    /// </summary>
    public static class DedupCandidates
    {
        /// <summary>تاريخ قياس الكتالوج على المستودع الفعلي.</summary>
        public const string MeasuredOn = "2026-12-27";
        public const int MeasuredFileCount = 737;
        public const int MeasuredNormalizedLines = 141753;
        public const int MeasuredMaximalBlocksAtLeast8 = 70;
        public const int MeasuredGrossSavingLines = 1305;

        private static IReadOnlyList<string> Steps(string homeAr) => new[]
        {
            "1) اختبار توصيف يثبّت سلوك النسخ الحالية كما هو قبل أي لمس",
            "2) استخراج النسخة المشتركة في " + homeAr
                + " بجوار القديم دون حذف أي نسخة",
            "3) ترحيل نسخة واحدة فقط وإثبات التكافؤ (بناء + اختبارات + راتشت)",
            "4) ترحيل باقي النسخ واحدة واحدة بنفس الإثبات",
            "5) حذف النسخ المكررة في موجة لاحقة باعتماد منفصل فقط",
        };

        public static IReadOnlyList<DedupCandidateDto> ActualCandidates { get; } =
            new List<DedupCandidateDto>
            {
                new("DEDUP-01", "تفويض استضافة Shell في شاشات المحتوى",
                    DedupKind.StructuralBoilerplate, DedupRisk.Medium, false,
                    Occurrences: 9, BlockLines: 30,
                    GrossSavingLines: 240, EstimatedNetSavingLines: 190,
                    EvidenceFiles: new[]
                    {
                        "AccountsContent.Shell.cs", "OfficeAccountsContent.Shell.cs",
                        "PartnersContent.Shell.cs", "PurchaseInvoicesContent.Shell.cs",
                        "SupplierAccountStatementContent.Shell.cs",
                        "SupplierPaymentsContent.Shell.cs", "SuppliersContent.Shell.cs",
                        "TreasuryHistoryContent.Shell.cs", "TreasuryPage.Shell.cs",
                    },
                    EvidenceNoteAr: "كتل مقاسة: 11 سطرًا×9 نسخ و17×5 و11×6 "
                        + "(متداخلة) حول AccountsShellHostingBehavior: حدث "
                        + "RouteRequested وRequestRoute ودورة OnShellInitialize/Refresh؛ "
                        + "يختلف بين الشاشات فقط ApplyPermissionGates وApplyShellParameters",
                    ProposedHomeAr: "قاعدة UserControl مستضافة نظيرة ShellHostedPage "
                        + "القائمة (Views/ShellHostedPage.cs) تحتضن التفويض، "
                        + "والشاشة تزوّد البوابات والمعاملات فقط",
                    PlanStepsAr: Steps("قاعدة الاستضافة الجديدة"),
                    GuardrailsAr: new[]
                    {
                        "جذر XAML لكل شاشة يتغير مع قاعدتها في نفس الخطوة (درس CS0263 الموثق)",
                        "شاشة واحدة في كل مرة مع تجربة استضافة فعلية قبل التعميم",
                        "لا تغيير في دلالات IsHostedInShell ولا ترتيب البوابات/المعاملات",
                    }),
                new("DEDUP-02", "حارس مغادرة ونية مؤجلة في Site/Workflow",
                    DedupKind.StructuralBoilerplate, DedupRisk.Medium, false,
                    Occurrences: 6, BlockLines: 33,
                    GrossSavingLines: 150, EstimatedNetSavingLines: 105,
                    EvidenceFiles: new[]
                    {
                        "Views/SiteManagement/SiteManagementContent.xaml.cs",
                        "Views/SiteManagement/SiteReportsContent.xaml.cs",
                        "Views/SiteManagement/SiteTemplatesContent.xaml.cs",
                        "Views/SiteManagement/SiteProjectDetailsContent.xaml.cs",
                        "Views/Workflow/WorkflowDashboardContent.xaml.cs",
                        "Views/Workflow/WorkflowDetailsContent.xaml.cs",
                    },
                    EvidenceNoteAr: "كتلة 33 سطرًا×3 و15×4 و9×5 (متداخلة): "
                        + "SaveUnsavedChangesAsync/Discard/ConfirmLeaveAsync "
                        + "بحقل _leavePrompting وRunPendingIntentAsync؛ "
                        + "W4LeaveGuard القائم يُستدعى من داخل النسخ لا يلغيها",
                    ProposedHomeAr: "سلوك/قاعدة محتوى W4 مشتركة تستضيف الحارس "
                        + "والنية المؤجلة، والشاشة تزوّد RefreshAsync فقط",
                    PlanStepsAr: Steps("سلوك W4 المشترك"),
                    GuardrailsAr: new[]
                    {
                        "توصيف منع الازدواج أثناء الحوار (_leavePrompting) قبل النقل",
                        "لا تغيير في نصوص تأكيد المغادرة ولا في ترتيب التحديث/النية",
                    }),
                new("DEDUP-03", "ترويسات using رغم ImplicitUsings",
                    DedupKind.HeaderBoilerplate, DedupRisk.Medium, false,
                    Occurrences: 638, BlockLines: 1,
                    GrossSavingLines: 2090, EstimatedNetSavingLines: 1900,
                    EvidenceFiles: new[] { "SimpleAccountingAppNew.csproj" },
                    EvidenceNoteAr: "5,572 سطر using إجمالًا؛ منها System×638 "
                        + "وCollections.Generic×516 وLinq×496 وIO×247 "
                        + "وThreading.Tasks×193 وهي ضمن ImplicitUsings المفعّلة "
                        + "أصلًا في csproj؛ Occurrences هنا عدد ملفات System",
                    ProposedHomeAr: "لا بيت جديد: حذف مرحلي للتكرار الضمني فقط، "
                        + "وGlobalUsings لاحقًا لفضاءات المشروع المتكررة "
                        + "(Services×241 وModels×240) بعد حسم الالتباسات",
                    PlanStepsAr: Steps("إعدادات البناء الضمنية/GlobalUsings"),
                    GuardrailsAr: new[]
                    {
                        "فضاء أسماء واحد في كل خطوة مع بناء كامل؛ أي التباس اسم يوقف الفضاء",
                        "لا تُلمس using ذات alias أو static أو شرطية",
                        "يُنفَّذ في موجة هادئة بلا موجات متوازية لتفادي تعارضات الدمج",
                    }),
                new("DEDUP-04", "زوج نماذج العقود: حفظ وتهيئة وأرقام عربية",
                    DedupKind.ExactBlock, DedupRisk.Medium, false,
                    Occurrences: 2, BlockLines: 35,
                    GrossSavingLines: 70, EstimatedNetSavingLines: 55,
                    EvidenceFiles: new[]
                    {
                        "LicenseContractForm.xaml.cs",
                        "SupervisionContractForm.xaml.cs",
                    },
                    EvidenceNoteAr: "كتل منفصلة: SaveContractAsync ‏23 سطرًا×2، "
                        + "وتفويض عناصر التحكم 21×2، وInitializeData ‏13×2، "
                        + "وتطبيع الأرقام العربية 13×2",
                    ProposedHomeAr: "القاعدة القائمة Views/ContractFormShared.cs: "
                        + "رفع الحارس/التهيئة/التطبيع إليها والفروق في خطافات",
                    PlanStepsAr: Steps("ContractFormShared"),
                    GuardrailsAr: new[]
                    {
                        "مسار حفظ مالي: توصيف منع الحفظ المزدوج وتعطيل الزر قبل النقل",
                        "تطبيع الأرقام العربية يُختبر بجدول حالات قبل التوحيد",
                    }),
                new("DEDUP-05", "اختيار ملفات تدوير النسخ الاحتياطي",
                    DedupKind.ExactBlock, DedupRisk.Low, false,
                    Occurrences: 3, BlockLines: 12,
                    GrossSavingLines: 24, EstimatedNetSavingLines: 18,
                    EvidenceFiles: new[]
                    {
                        "Services/BackupFileStore.Rotation.cs",
                        "Services/BackupFileStore.cs",
                    },
                    EvidenceNoteAr: "كتلة 12 سطرًا×3: ترتيب FileInfo بالأحدث "
                        + "ثم الاسم وتخطي keep؛ مرتان داخل Rotation نفسه",
                    ProposedHomeAr: "دالة خاصة واحدة داخل BackupFileStore "
                        + "(نفس الكلاس الجزئي، بلا ملف جديد)",
                    PlanStepsAr: Steps("BackupFileStore نفسه"),
                    GuardrailsAr: new[]
                    {
                        "توصيف كسر التعادل بالاسم وعدد المحفوظ قبل الاستخراج",
                        "لا تغيير في ما يُحذف فعليًا من ملفات النسخ",
                    }),
                new("DEDUP-06", "إضافة سجل تدقيق موقع SiteAuditLog",
                    DedupKind.ExactBlock, DedupRisk.Low, false,
                    Occurrences: 3, BlockLines: 10,
                    GrossSavingLines: 20, EstimatedNetSavingLines: 15,
                    EvidenceFiles: new[]
                    {
                        "Services/SiteManagement/SiteAttachmentService.cs",
                        "Services/SiteManagement/SiteDailyLogService.cs",
                        "Services/SiteManagement/SiteProjectService.cs",
                    },
                    EvidenceNoteAr: "AddAuditLogAsync ‏10 أسطر×3 متطابقة "
                        + "(ورابعة قريبة في SiteStageService.cs)",
                    ProposedHomeAr: "مصنع/مساعد سجل تدقيق موقع واحد يأخذ "
                        + "نفس DbContext حتى يبقى في نفس المعاملة",
                    PlanStepsAr: Steps("مساعد سجل تدقيق الموقع"),
                    GuardrailsAr: new[]
                    {
                        "نفس السياق والمعاملة: لا حفظ مستقل داخل المساعد",
                        "توصيف حقول الحدث/الفاعل كما تُكتب اليوم",
                    }),
                new("DEDUP-07", "شكل حدث/فاعل مكرر في نماذج EF",
                    DedupKind.ModelShape, DedupRisk.High, true,
                    Occurrences: 5, BlockLines: 8,
                    GrossSavingLines: 32, EstimatedNetSavingLines: 20,
                    EvidenceFiles: new[]
                    {
                        "Models/DocumentExpiry.cs",
                        "Models/SiteManagement/ChangeOrder.cs",
                        "Models/SiteManagement/ContractorBoq.cs",
                        "Models/SiteManagement/SiteNoteEvent.cs",
                        "Models/SupplierQuote.cs",
                    },
                    EvidenceNoteAr: "كتلة 8 أسطر×5: OccurredAtUtc وActorUserKey/"
                        + "Username/Role بنفس MaxLength",
                    ProposedHomeAr: "قاعدة مجردة أو Owned Type — مؤجَّل لموجة "
                        + "هجرة EF خاصة، لا يُبدأ به في موجة تقليل كود",
                    PlanStepsAr: Steps("قاعدة نموذج الحدث (في موجة الهجرة)"),
                    GuardrailsAr: new[]
                    {
                        "أي توحيد يمس المخطط/الهجرات: نسخة احتياطية وتجربة ترقية أولًا",
                        "لا تغيير أسماء أعمدة ولا MaxLength أثناء التوحيد",
                    }),
                new("DEDUP-08", "ترميز القيمة القانوني لبصمة المزامنة",
                    DedupKind.ExactBlock, DedupRisk.High, true,
                    Occurrences: 2, BlockLines: 20,
                    GrossSavingLines: 20, EstimatedNetSavingLines: 14,
                    EvidenceFiles: new[]
                    {
                        "Services/SyncUploadGuard.cs",
                        "Services/ThreeWayMergeService.ForeignKeys.cs",
                    },
                    EvidenceNoteAr: "كتلة 20 سطرًا×2: ترميز long/double وغيرهما "
                        + "ببادئات I/R وInvariantCulture لبصمة المقارنة",
                    ProposedHomeAr: "مرمّز قانوني واحد في Services — مؤجَّل "
                        + "حتى تُبنى اختبارات ذهبية بايت-ببايت",
                    PlanStepsAr: Steps("المرمّز القانوني المشترك"),
                    GuardrailsAr: new[]
                    {
                        "اختبارات ذهبية تثبّت مخرجات كل نوع قبل أي توحيد",
                        "أي اختلاف بايت واحد يكسر توافق بصمات المزامنة القائمة",
                    }),
                new("DEDUP-09", "أسماء عرض نوع المعاملة مكررة",
                    DedupKind.ExactBlock, DedupRisk.Low, false,
                    Occurrences: 2, BlockLines: 14,
                    GrossSavingLines: 14, EstimatedNetSavingLines: 10,
                    EvidenceFiles: new[]
                    {
                        "AccountsContent.06StatementReport.cs",
                        "AccountsContent.Converters.cs",
                    },
                    EvidenceNoteAr: "خريطة TransactionType→عربي 14 سطرًا×2 "
                        + "(وارد/مصروف/تكلفة مشتريات/تحويل خزينة/عهدة/إيداع)",
                    ProposedHomeAr: "مصدر أسماء عرض واحد يستخدمه المحوّل "
                        + "وتقرير الكشف معًا",
                    PlanStepsAr: Steps("مصدر أسماء العرض الواحد"),
                    GuardrailsAr: new[]
                    {
                        "نفس النصوص العربية حرفيًا في الشاشة والمطبوع",
                    }),
                new("DEDUP-10", "مساعدات صغيرة مكررة التعريف",
                    DedupKind.RepeatedPattern, DedupRisk.Low, false,
                    Occurrences: 9, BlockLines: 3,
                    GrossSavingLines: 25, EstimatedNetSavingLines: 18,
                    EvidenceFiles: new[]
                    {
                        "Views/OwnersUnion/OwnersUnionContent.xaml.cs",
                        "Views/ServiceProviders/ServiceProviderContent.xaml.cs",
                        "Views/Plan4/ComplianceContent.xaml.cs",
                        "Views/Plan4/ModulesContent.xaml.cs",
                        "Views/Plan4/FinanceControlContent.xaml.cs",
                    },
                    EvidenceNoteAr: "NullIfBlank في 9 ملفات (48 ظهورًا تعريفًا "
                        + "واستدعاءً) وRequire(AppPermission) كتلة 15 سطرًا×2 "
                        + "في OwnersUnion/ServiceProvider",
                    ProposedHomeAr: "مساعد نصوص/صلاحية قائم إن وجد "
                        + "(ArabicTextNormalizer/PermissionService) لا ملف جديد",
                    PlanStepsAr: Steps("المساعد القائم"),
                    GuardrailsAr: new[]
                    {
                        "توصيف دلالة الفراغ (null/مسافات) ورسالة الرفض قبل النقل",
                    }),
                new("DEDUP-11", "إنشاء نافذة معاينة الطباعة",
                    DedupKind.ExactBlock, DedupRisk.Low, false,
                    Occurrences: 3, BlockLines: 9,
                    GrossSavingLines: 18, EstimatedNetSavingLines: 12,
                    EvidenceFiles: new[]
                    {
                        "ClientsSummaryPageContent.xaml.cs",
                        "SupplierAccountStatementContent.02ExportPrintExtract.cs",
                    },
                    EvidenceNoteAr: "كتلة 9 أسطر×3: new PrintPreviewWindow مع "
                        + "ExportAuditRecorder للطباعة/التصدير وباني عام",
                    ProposedHomeAr: "مصنع معاينة طباعة واحد بجوار PrintPreviewWindow",
                    PlanStepsAr: Steps("مصنع معاينة الطباعة"),
                    GuardrailsAr: new[]
                    {
                        "نفس إجراءات تدقيق الطباعة/التصدير وعنوان النافذة",
                    }),
                new("DEDUP-12", "أعمدة جدول أتعاب التقارير",
                    DedupKind.ExactBlock, DedupRisk.Low, false,
                    Occurrences: 2, BlockLines: 22,
                    GrossSavingLines: 22, EstimatedNetSavingLines: 16,
                    EvidenceFiles: new[]
                    {
                        "Services/SiteManagement/ClientProjectReportBuilder.Appendix.cs",
                        "Services/SiteManagement/SiteReportDocumentBuilder.Financial.cs",
                    },
                    EvidenceNoteAr: "كتلة 22 سطرًا×2: أعمدة بند الأتعاب/النسبة/"
                        + "مستحق بنفس العروض والمحاذاة ونص الفراغ",
                    ProposedHomeAr: "تعريف أعمدة أتعاب مشترك في بناة تقارير الموقع",
                    PlanStepsAr: Steps("تعريف الأعمدة المشترك"),
                    GuardrailsAr: new[]
                    {
                        "لا تغيير عروض/محاذاة/نصوص: المطبوع يقارَن قبل وبعد",
                    }),
            };

        /// <summary>
        /// ترتيب تنفيذ مقترح: غير المؤجَّل أولًا، ثم الأقل
        /// مخاطرة، ثم الأعلى صافي وفورات، ثم المعرف للثبات.
        /// </summary>
        public static IReadOnlyList<DedupCandidateDto> OrderedPlan(
            IReadOnlyList<DedupCandidateDto> candidates)
        {
            if (candidates == null)
                throw new ArgumentNullException(nameof(candidates));
            return candidates
                .OrderBy(c => c.Deferred)
                .ThenBy(c => c.Risk)
                .ThenByDescending(c => c.EstimatedNetSavingLines)
                .ThenBy(c => c.Id, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// تدقيق خطة: يعيد قائمة مشاكل (فارغة = سليمة). يفرض
        /// ثوابت الموجة: لا حذف فيها، توصيف أولًا، حذف النسخ
        /// باعتماد منفصل أخيرًا، وأرقام وفورات متسقة.
        /// </summary>
        public static IReadOnlyList<string> ValidatePlan(
            IReadOnlyList<DedupCandidateDto> candidates)
        {
            if (candidates == null)
                throw new ArgumentNullException(nameof(candidates));
            var problems = new List<string>();

            foreach (var dup in candidates.GroupBy(c => c.Id)
                         .Where(g => g.Count() > 1))
                problems.Add("معرف مكرر: " + dup.Key);

            foreach (DedupCandidateDto c in candidates)
            {
                if (string.IsNullOrWhiteSpace(c.Id))
                    problems.Add("مرشح بلا معرف");
                if (c.Occurrences < 2)
                    problems.Add(c.Id + ": نسخ أقل من 2 فلا تكرار");
                if (c.GrossSavingLines <= 0
                    || c.EstimatedNetSavingLines <= 0
                    || c.EstimatedNetSavingLines > c.GrossSavingLines)
                    problems.Add(c.Id + ": وفورات غير متسقة (صافي ≤ خام وموجب)");
                if (c.EvidenceFiles.Count == 0
                    || string.IsNullOrWhiteSpace(c.EvidenceNoteAr))
                    problems.Add(c.Id + ": بلا دليل مقاس");
                if (string.IsNullOrWhiteSpace(c.ProposedHomeAr))
                    problems.Add(c.Id + ": بلا بيت مقترح للتوحيد");
                if (c.GuardrailsAr.Count == 0)
                    problems.Add(c.Id + ": بلا ضمانات");
                if (c.PlanStepsAr.Count < 3
                    || !c.PlanStepsAr[0].Contains("توصيف"))
                    problems.Add(c.Id + ": أول خطوة يجب أن تكون اختبار توصيف");
                if (c.PlanStepsAr.Count == 0
                    || !c.PlanStepsAr[c.PlanStepsAr.Count - 1]
                        .Contains("اعتماد منفصل"))
                    problems.Add(c.Id
                        + ": حذف النسخ يجب أن يكون آخر خطوة وباعتماد منفصل");
                if (c.Deferred && c.Risk != DedupRisk.High)
                    problems.Add(c.Id + ": المؤجَّل يجب أن يكون عالي المخاطرة");
            }
            return problems;
        }
    }
}
