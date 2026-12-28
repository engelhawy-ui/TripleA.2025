using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SimpleAccountingAppNew.Services.Plan4.Drawings;
using SimpleAccountingAppNew.Services.Plan4.Licenses;
using SimpleAccountingAppNew.Services.Plan4.SiteControl;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — صفحة ضبط الموقع
    /// (Views/Plan4/SiteControlContent): عربية RTL بثلاثة
    /// تبويبات (طلبات معلومات RFI وملاحظات موقع Punch،
    /// رسومات مضبوطة الإصدارات، معاملات تراخيص)، رموز ثيم
    /// فقط بلا ألوان صريحة وبلا تظليل، تنبيه صريح أن
    /// بنود RFI/Punch محفوظة دائمًا في كيانات Plan4 وتعود
    /// عند الفتح والمشروعات القائمة قراءة فقط، والرسومات
    /// والتراخيص وحدها ذاكرية، والتصعيد معاينة لا تُرسل
    /// وأن رسوم
    /// التراخيص صفر حتى التسعير القائم، ومربوطة بمنطق
    /// SiteControl/Drawings/Licenses نفسه لا بنسخة موازية.
    /// فحص مصدر للواجهة (نمط اختبارات الواجهة في المشروع)
    /// + سلوك المنطق الذي تستدعيه الصفحة بنفس تسلسلها
    /// وببيانات اصطناعية ووقت صريح فقط.
    /// </summary>
    public class Plan4SiteUiTests
    {
        private static readonly DateTimeOffset T0 =
            new(2026, 12, 27, 9, 0, 0, TimeSpan.FromHours(2));

        private static string Xaml() => File.ReadAllText(Path.Combine(
            FindRepoRoot(), "Views", "Plan4", "SiteControlContent.xaml"));

        // موجة 2: معالجات السلسلة/المنتقيات في جزئية
        // ChainAndLicenses؛ الفحص على الصفحة كلها.
        private static string Code() =>
            File.ReadAllText(Path.Combine(
                FindRepoRoot(), "Views", "Plan4",
                "SiteControlContent.xaml.cs"))
            + File.ReadAllText(Path.Combine(
                FindRepoRoot(), "Views", "Plan4",
                "SiteControlContent.ChainAndLicenses.cs"));

        [Fact]
        public void Page_IsArabicRtlThreeTabsWithPersistentSiteItemsWarning()
        {
            string xaml = Xaml();
            Assert.Contains(
                "x:Class=\"SimpleAccountingAppNew.Views.Plan4.SiteControlContent\"",
                xaml);
            Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
            Assert.Contains("طلبات المعلومات وملاحظات الموقع", xaml);
            Assert.Contains("الرسومات المضبوطة الإصدارات", xaml);
            Assert.Contains("معاملات التراخيص", xaml);
            // التنبيه الصريح: بنود الموقع محفوظة دائمًا
            // وتعود عند إعادة الفتح، والرسومات والتراخيص
            // محفوظة دائمًا (27/30)، وتصعيد لا يُرسل،
            // ورسوم صفر حتى التسعير القائم.
            Assert.Contains(
                "بنود ضبط الموقع (RFI/Punch) محفوظة دائمًا في كيانات Plan4",
                xaml);
            Assert.Contains("وتعود عند إعادة فتح الصفحة", xaml);
            Assert.Contains(
                "الرسومات المضبوطة الإصدارات ومعاملات التراخيص محفوظة دائمًا",
                xaml);
            Assert.Contains("إشعارات التصعيد معاينة فقط لا تُرسل", xaml);
            Assert.Contains("مبالغ رسوم التراخيص صفر", xaml);
            Assert.Contains("فلا رقم رسمي مخترع", xaml);
            // قواعد المنطق معلنة للمستخدم لا مخفية عنه.
            Assert.Contains("المحقّق مختلف عن المسؤول", xaml);
            Assert.Contains("لا يُنفَّذ قبل اعتماده بغير مُنشئه", xaml);
            Assert.Contains("الخطوة الإلزامية لا تُتخطى", xaml);
        }

        [Fact]
        public void Page_UsesThemeTokensOnly_NoHardcodedColorsNoShading()
        {
            string xaml = Xaml();
            foreach (string token in new[]
                     {
                         "UiContentBackgroundBrush", "UiSurfaceBrush",
                         "UiTextBrush", "UiTextSecondaryBrush",
                         "UiBorderBrush", "UiPrimaryBrush",
                         "UiOnColorBrush", "UiWarningBrush",
                         "UiDangerBrush", "UiDangerTextBrush",
                         "UiSuccessBrush", "UiNeutralButtonBrush"
                     })
                Assert.Contains(
                    "{DynamicResource " + token + "}", xaml);
            // بلا ألوان صريحة وبلا تظليل/ظلال إطلاقًا.
            Assert.DoesNotContain("=\"#", xaml);
            Assert.DoesNotContain("Color=\"", xaml);
            Assert.DoesNotContain("DropShadow", xaml);
            Assert.DoesNotContain("Effect", xaml);
            Assert.DoesNotContain("Shadow", xaml);
            Assert.DoesNotContain("AlternatingRowBackground", xaml);
            // كل لون معيّن في الصفحة رمز ثيم ديناميكي:
            // أي Background/Foreground/BorderBrush/RowBackground
            // إما خاصية أو Setter بقيمة DynamicResource Ui*Brush.
            foreach (Match match in Regex.Matches(xaml,
                         "(?:Background|Foreground|BorderBrush|" +
                         "RowBackground)=\"([^\"]+)\""))
                Assert.Matches(
                    @"^\{DynamicResource Ui[A-Za-z]+Brush\}$",
                    match.Groups[1].Value);
            foreach (Match match in Regex.Matches(xaml,
                         "Property=\"(?:Background|Foreground|" +
                         "BorderBrush|RowBackground)\" Value=\"([^\"]+)\""))
                Assert.Matches(
                    @"^\{DynamicResource Ui[A-Za-z]+Brush\}$",
                    match.Groups[1].Value);
        }

        [Fact]
        public void Page_IsWellFormedXml_HandlersAndBindingsExistInCode()
        {
            string xaml = Xaml();
            string code = Code();
            // XAML سليم البنية كـXML (بلا بناء في هذه المهمة).
            var document = XDocument.Parse(xaml);
            Assert.NotNull(document.Root);

            foreach (Match match in Regex.Matches(xaml,
                         "(?:Click|SelectionChanged)=\"([A-Za-z_]+)\""))
                Assert.Contains("void " + match.Groups[1].Value + "(", code);

            // كل مسار ربط في الشبكات خاصية في صفوف العرض.
            foreach (Match match in Regex.Matches(xaml,
                         "Binding=\"\\{Binding ([A-Za-z]+)\\}\""))
                Assert.Contains(match.Groups[1].Value, code);

            foreach (string name in new[]
                     {
                         "NewKindCombo", "NewProjectBox", "NewTitleBox",
                         "NewLocationBox", "NewRaisedByBox",
                         "NewResponsibleBox", "NewVerifierBox",
                         "NewDuePicker", "NewPriorityCombo",
                         "SiteSummaryText", "SiteKindFilterCombo",
                         "SiteStatusFilterCombo", "SiteOverdueOnlyCheck",
                         "SiteGrid", "SiteDetailText", "EscalationText",
                         "ActorBox", "ActionNoteBox", "EvidenceKindCombo",
                         "EvidenceRefBox", "ReassignBox", "ActionDuePicker",
                         "DocCodeBox", "DocTitleBox", "DocKindCombo",
                         "RevisionLabelBox", "DrawingContentBox",
                         "FingerprintBox", "ContentLengthBox",
                         "CreatedByBox", "ApproverBox", "DrawingReasonBox",
                         "PresentedContentBox", "DrawingSummaryText",
                         "DrawingGrid", "DrawingDetailText",
                         "TemplateCombo", "CaseRefBox", "CaseCombo",
                         "LicenseSummaryText", "StepsGrid", "FeesGrid",
                         "StepReasonBox", "FeeAmountBox", "StatusText"
                     })
                Assert.Contains("x:Name=\"" + name + "\"", xaml);
        }

        [Fact]
        public void CodeBehind_BindsToPlan4Logic_PersistsSiteItems_WithoutNetwork()
        {
            string code = Code();
            Assert.Contains(
                "using SimpleAccountingAppNew.Services.Plan4.SiteControl;",
                code);
            Assert.Contains(
                "using SimpleAccountingAppNew.Services.Plan4.Drawings;",
                code);
            Assert.Contains(
                "using SimpleAccountingAppNew.Services.Plan4.Licenses;",
                code);
            Assert.Contains("namespace SimpleAccountingAppNew.Views.Plan4",
                code);

            // دورة حياة RFI/Punch كاملة + ملخص وتصعيد معاينة.
            foreach (string call in new[]
                     {
                         "new SiteControlRegister", "_site.Create(",
                         "_site.Submit(", "_site.Start(",
                         "_site.AddEvidence(",
                         "_site.SubmitForVerification(", "_site.Close(",
                         "_site.RejectVerification(", "_site.Reassign(",
                         "_site.ExtendDueDate(", "_site.Cancel(",
                         "_site.Reopen(", "_site.List(", "_site.Summary(",
                         "_site.PeekEscalations(",
                         "SiteEscalationPolicy.LevelFor(",
                         "SiteControlLabels.KindArabic(",
                         "SiteControlLabels.StatusArabic("
                     })
                Assert.Contains(call, code);
            // المعاينة لا تستهلك الإشعارات: لا Collect من الواجهة.
            Assert.DoesNotContain("CollectEscalations", code);

            // الرسومات: تسجيل بمحتوى أو بصمة، اعتماد، استبدال
            // ذرّي، فحص تنفيذ، وثوابت السجل.
            foreach (string call in new[]
                     {
                         "new ControlledRevisionRegistry",
                         "_drawings.RegisterRevision(",
                         "_drawings.RegisterRevisionWithFingerprint(",
                         "_drawings.SubmitForReview(", "_drawings.Approve(",
                         "_drawings.Reject(", "_drawings.Cancel(",
                         "_drawings.ReplaceCurrent(",
                         "_drawings.ReplaceCurrentWithFingerprint(",
                         "_drawings.CheckExecutable(",
                         "_drawings.SnapshotAll(", "_drawings.ListCurrent(",
                         "_drawings.History(", "_drawings.GetCurrent(",
                         "_drawings.ValidateInvariants(",
                         "ControlledRevisionRegistry.StatusAr("
                     })
                Assert.Contains(call, code);

            // التراخيص: قوالب جاهزة ومعاملة وخطوات ورسوم وإغلاق.
            foreach (string call in new[]
                     {
                         "LicenseCaseTemplates.All(",
                         "new LicenseCaseInstance(",
                         ".NextAvailableSteps(", ".FeeSummary(",
                         ".AssessClose(", ".MandatoryProgressPercent",
                         ".StartStep(", ".CompleteStep(", ".SkipStep(",
                         ".BlockStep(", ".UnblockStep(",
                         ".RecordFeePayment(", ".WaiveFee(", ".TryClose(",
                         ".Cancel("
                     })
                Assert.Contains(call, code);

            // حفظ دائم حقيقي لبنود الموقع: قراءة وإعادة
            // تشغيل عند الفتح، وكتابة كل إنشاء/إجراء ناجح
            // في كيانات Plan4 بأدلتها وسجلها، والمشروعات
            // القائمة قراءة فقط عبر المحوّل.
            foreach (string persisted in new[]
                     {
                         "SiteOperationalAdapter.FromProjects",
                         "LoadOperationalSnapshot()",
                         "LoadPersistedSiteItems()",
                         "PersistSiteItemNote(", "PersistSiteItem(",
                         "Plan4SiteControlItemEntity",
                         "Plan4SiteControlEvidenceEntity",
                         "Plan4SiteControlHistoryEntity",
                         "AppDbContextFactory.Default.CreateDbContext()",
                         "SaveChanges"
                     })
                Assert.Contains(persisted, code);
            // لا ملفات ولا شبكة ولا حوارات من الصفحة:
            // الرسالة العربية من المنطق تظهر في شريط الحالة.
            foreach (string banned in new[]
                     {
                         "MessageBox", "HttpClient",
                         "File.", "Directory."
                     })
                Assert.DoesNotContain(banned, code);
        }

        [Fact]
        public void SiteFlow_PageSequence_RfiClosesOnlyWithQualifyingEvidence()
        {
            var register = new SiteControlRegister();
            var created = register.Create(new SiteControlCreateRequest(
                SiteItemKind.Rfi, "PRJ-UI", "توضيح تسليح قاعدة",
                null, null, "raiser", "resp", "verifier", "boss",
                new DateOnly(2026, 12, 30), SiteItemPriority.High), T0);
            Assert.True(created.Success, created.Message);
            var item = created.Value!;
            Assert.Equal("RFI-0001", item.Code);

            Assert.True(register.Submit(
                item.Id, "raiser", T0.AddHours(1)).Success);
            Assert.True(register.Start(
                item.Id, "resp", T0.AddHours(2)).Success);
            // صورة وحدها لا تؤهّل إغلاق طلب معلومات.
            Assert.True(register.AddEvidence(
                item.Id, "resp", SiteEvidenceKind.Photo,
                "evidence/photo", null, T0.AddHours(3)).Success);
            var premature = register.SubmitForVerification(
                item.Id, "resp", "أجبت", T0.AddHours(4));
            Assert.False(premature.Success);
            Assert.Equal(SiteControlError.EvidenceRequired,
                premature.Error);
            // رد مكتوب يؤهّل، والمحقّق وحده يغلق.
            Assert.True(register.AddEvidence(
                item.Id, "resp", SiteEvidenceKind.WrittenAnswer,
                "answer/1", null, T0.AddHours(5)).Success);
            Assert.True(register.SubmitForVerification(
                item.Id, "resp", "أجبت كتابة", T0.AddHours(6)).Success);
            Assert.False(register.Close(
                item.Id, "resp", "أغلق بنفسي", T0.AddHours(7)).Success);
            var closed = register.Close(
                item.Id, "verifier", "قبلت الرد", T0.AddHours(8));
            Assert.True(closed.Success, closed.Message);
            Assert.Equal(SiteItemStatus.Closed, closed.Value!.Status);
            Assert.Equal(1, register.Summary(
                new DateOnly(2026, 12, 27)).Closed);
        }

        [Fact]
        public void SiteFlow_OverduePunch_PeekEscalationDoesNotConsume()
        {
            var register = new SiteControlRegister();
            var created = register.Create(new SiteControlCreateRequest(
                SiteItemKind.Punch, "PRJ-UI", "دهان متشقق",
                null, "الدور الأرضي", "raiser", "resp", "verifier",
                "boss", new DateOnly(2026, 12, 27),
                SiteItemPriority.Critical), T0);
            Assert.True(created.Success, created.Message);
            var item = created.Value!;
            Assert.Equal("PCH-0001", item.Code);
            Assert.True(register.Submit(
                item.Id, "raiser", T0.AddHours(1)).Success);

            var later = new DateOnly(2027, 1, 1);
            var first = register.PeekEscalations(later);
            var second = register.PeekEscalations(later);
            Assert.Single(first);
            Assert.Single(second);
            Assert.Equal(SiteEscalationLevel.Management, first[0].Level);
            // سلسلة الإشعار: المسؤول ثم المحقّق ثم الرافع ثم
            // جهة التصعيد، والمستوى الثالث يصل ثالث السلسلة.
            Assert.Equal("raiser", first[0].NotifyPerson);
            Assert.Single(register.List(overdueOn: later));
        }

        [Fact]
        public void DrawingFlow_PageSequence_OnlyCurrentApprovedExecutes()
        {
            var registry = new ControlledRevisionRegistry();
            byte[] v1 = Encoding.UTF8.GetBytes("drawing-v1");
            byte[] v2 = Encoding.UTF8.GetBytes("drawing-v2");
            var registered = registry.RegisterRevision(
                "STR-01", "قواعد", ControlledDocumentKind.Drawing,
                "R0", v1, "creator", T0);
            Assert.True(registered.Success, registered.Message);
            var revision = registered.Value!;
            Assert.False(registry.CheckExecutable(revision.Id).Allowed);

            Assert.True(registry.SubmitForReview(
                revision.Id, "creator", T0.AddHours(1)).Success);
            // اعتماد ذاتي مرفوض، وبغير المُنشئ يصير الحالي.
            Assert.False(registry.Approve(
                revision.Id, "creator", T0.AddHours(2)).Success);
            Assert.True(registry.Approve(
                revision.Id, "approver", T0.AddHours(2)).Success);
            Assert.True(registry.CheckExecutable(revision.Id, v1).Allowed);
            Assert.False(registry.CheckExecutable(revision.Id, v2).Allowed);

            // استبدال ذرّي: القديم مستبدَل وممنوع تنفيذه.
            var replaced = registry.ReplaceCurrent(
                "STR-01", "R1", v2, "creator", "approver",
                T0.AddHours(3));
            Assert.True(replaced.Success, replaced.Message);
            Assert.True(replaced.Value!.IsCurrent);
            var oldDecision = registry.CheckExecutable(revision.Id, v1);
            Assert.False(oldDecision.Allowed);
            Assert.Equal(ExecutionBlockReason.Superseded,
                oldDecision.BlockReason);
            Assert.Equal("R1", registry.GetCurrent("STR-01")!.RevisionLabel);
            Assert.Single(registry.ListCurrent());
            Assert.Empty(registry.ValidateInvariants());
        }

        [Fact]
        public void LicenseFlow_PageSequence_MandatoryStepsBlockCloseFeesZero()
        {
            var template = LicenseCaseTemplates.BuildingLicense();
            var instance = new LicenseCaseInstance(
                template, "LIC-UI-1", T0);
            // رسوم القالب صفر حتى تُحقن من التسعير القائم.
            Assert.Equal(0m, instance.FeeSummary().Total);
            Assert.Contains(instance.NextAvailableSteps(),
                s => s.Code == "intake");

            var premature = instance.TryClose(T0.AddHours(1));
            Assert.False(premature.Success);
            Assert.Contains("intake",
                instance.AssessClose(T0).BlockingMandatoryStepCodes);

            Assert.True(instance.StartStep("intake", T0.AddHours(1)).Success);
            Assert.True(instance.CompleteStep(
                "intake", T0.AddHours(2)).Success);
            Assert.True(instance.MandatoryProgressPercent > 0m);
            // بعد الاستلام يتفعّل مسارا صلاحية الموقع والتربة.
            var next = instance.NextAvailableSteps()
                .Select(s => s.Code).ToList();
            Assert.Contains("site-validity", next);
            Assert.Contains("soil-report", next);
            // خطوة إلزامية لا تُتخطى.
            Assert.False(instance.SkipStep(
                "site-validity", "تجاوز", T0.AddHours(3)).Success);
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                       dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }
    }
}
