using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Assistant;
using SimpleAccountingAppNew.Services.Plan4.Client360;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Views.Plan4;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهمة 36: ملف 360 بعقد موحد ومراحل فوترة في
    /// الواجهة (حالة/باقٍ مؤكد/مبلغ مجهول لا صفر/عيب عدم
    /// اتساق ظاهر)، ومهمة 44: مساعد سياقي بصلاحيات
    /// المستخدم مع اختبار تسرب: ما فوق الصلاحية أو خارج
    /// نطاق السجل أو من مكتب آخر أو مديول معطّل لا يظهر
    /// في نص السياق لا عنوانًا ولا قيمة ولا عددًا، وغياب
    /// الجلسة يحجب الكل. بيانات اصطناعية فقط.
    /// </summary>
    [Collection("PermissionService")]
    public class Plan4Task36_44Tests
    {
        private static readonly DateTime AsOf = new(2026, 12, 27);

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                       dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private static string Read(params string[] parts) =>
            File.ReadAllText(Path.Combine(
                new[] { RepoRoot() }.Concat(parts).ToArray()));

        // ---------- مهمة 36: مراحل فوترة العقد الموحد ----------

        private static Client360Profile ProfileWithPhases(
            IReadOnlyList<Client360BillingPhaseDto> phases,
            decimal total = 300_000m, decimal paid = 180_000m) =>
            Client360Aggregator.Build(new Client360Input
            {
                Client = new Client360ClientDto
                {
                    Id = "360", Code = "C-360", Name = "عميل تجريبي"
                },
                Contracts = new[]
                {
                    new Client360ContractDto
                    {
                        Id = "CON-1", Number = "عقد 1",
                        Title = "ترخيص وإشراف", Kind = "موحد",
                        TotalAmount = total, PaidAmount = paid,
                        Currency = "EGP", BillingPhases = phases
                    }
                }
            }, new Client360Options { AsOf = AsOf });

        [Fact]
        public void BillingPhases_StatusRemainingAndUnknownAmount()
        {
            var profile = ProfileWithPhases(new[]
            {
                new Client360BillingPhaseDto
                {
                    Id = "P1", Title = "دفعة أولى", Sequence = 1,
                    DueDate = AsOf.AddDays(-60),
                    Amount = 100_000m, PaidAmount = 100_000m
                },
                new Client360BillingPhaseDto
                {
                    Id = "P2", Title = "مرحلة رسومات", Sequence = 2,
                    DueDate = AsOf.AddDays(3),
                    Amount = 120_000m, PaidAmount = 80_000m
                },
                new Client360BillingPhaseDto
                {
                    Id = "P3", Title = "مرحلة إشراف", Sequence = 3,
                    DueDate = AsOf.AddDays(-2),
                    Amount = 80_000m, PaidAmount = 0m
                },
                new Client360BillingPhaseDto
                {
                    Id = "P4", Title = "جدول سداد نصي", Sequence = 4,
                    Source = "نص العقد",
                    Details = "الباقي عند الاستلام"
                }
            });

            var line = Assert.Single(profile.Contracts.Lines);
            Assert.Equal(4, profile.Contracts.BillingPhaseCount);
            Assert.Equal(300_000m, line.KnownBillingPhaseAmount);
            Assert.Equal(1, line.UnknownBillingPhaseCount);
            Assert.Equal(1, line.OverdueBillingPhaseCount);
            Assert.Equal(
                new[]
                {
                    Client360BillingPhaseStatus.Paid,
                    Client360BillingPhaseStatus.DueSoon,
                    Client360BillingPhaseStatus.Overdue,
                    Client360BillingPhaseStatus.UnknownAmount
                },
                line.BillingPhases.Select(p => p.Status).ToArray());
            Assert.Equal(40_000m,
                line.BillingPhases[1].RemainingAmount);
            // المجهول المبلغ باقيه غير مؤكد لا صفر.
            Assert.Null(line.BillingPhases[3].RemainingAmount);
            Assert.Empty(profile.DataIssues);
        }

        [Fact]
        public void BillingPhases_AccruedUnconfirmedPaid_NotOverdue()
        {
            var profile = ProfileWithPhases(new[]
            {
                new Client360BillingPhaseDto
                {
                    Id = "A1", Title = "استحقاق إشراف",
                    Sequence = 1, BilledDate = AsOf.AddDays(-90),
                    Amount = 50_000m, PaidAmount = null,
                    IsAccrued = true
                }
            }, total: 50_000m, paid: 50_000m);

            var phase = Assert.Single(
                Assert.Single(profile.Contracts.Lines)
                    .BillingPhases);
            Assert.Equal(Client360BillingPhaseStatus.Accrued,
                phase.Status);
            Assert.False(phase.IsOverdue);
            // مدفوع العقد الكلي لا يُنسب للمرحلة اختراعًا.
            Assert.Null(phase.RemainingAmount);
        }

        [Fact]
        public void BillingPhases_Mismatch_IsVisibleDataIssue()
        {
            var profile = ProfileWithPhases(new[]
            {
                new Client360BillingPhaseDto
                {
                    Id = "X1", Title = "مرحلة أكبر من العقد",
                    Sequence = 1, Amount = 400_000m,
                    PaidAmount = 450_000m
                }
            });

            Assert.Equal(2, profile.DataIssues.Count(i =>
                i.Kind
                    == Client360DataIssueKind.BillingPhaseMismatch));
        }

        [Fact]
        public void CrmUi_ShowsBillingPhasesAndContextualAssistant()
        {
            string xaml = Read("Views", "Plan4", "CrmContent.xaml");
            string code = Read(
                    "Views", "Plan4", "CrmContent.xaml.cs")
                + Read("Views", "Plan4",
                    "CrmContent.Assistant.cs");
            Assert.Contains("مراحل فوترة العقود الموحدة", xaml);
            Assert.Contains("BillingPhasesGrid", xaml);
            Assert.Contains("Plan4.Client360.BillingPhasesGrid",
                xaml);
            Assert.Contains("مساعد سياقي عن هذا العميل", xaml);
            Assert.Contains("AssistantQuestionBox", xaml);
            Assert.Contains("BuildAssistantContextFacts", code);
            Assert.Contains("AssistantContextCategory.Financial",
                code);

            var demo = Client360Aggregator.Build(
                CrmContent.CreateDemoClient360(
                    DateOnly.FromDateTime(AsOf)),
                new Client360Options { AsOf = AsOf });
            Assert.Equal(4, demo.Contracts.BillingPhaseCount);
            Assert.All(demo.Contracts.Lines, line =>
                Assert.Equal(
                    line.Contract.TotalAmount,
                    line.KnownBillingPhaseAmount));
        }

        // ---------- مهمة 44: سياق بلا تسرب فوق الصلاحية ----------

        private static RecordSubject Subject(
            UserRole role, string office = "assistant-office",
            RecordScope scope = RecordScope.Office,
            string userId = "user-1") =>
            RecordSubject.FromRole(userId, office, role, scope);

        private static AssistantContextFact[] SecretFacts() => new[]
        {
            new AssistantContextFact(
                "screen", "الشاشة الفرعية", "قائمة العملاء"),
            new AssistantContextFact(
                "balance", "رصيد العميل السري", "987654",
                AssistantContextCategory.Financial),
            new AssistantContextFact(
                "payroll", "راتب الموظف السري", "55555",
                AssistantContextCategory.Payroll),
            new AssistantContextFact(
                "partners", "توزيع الشركاء السري", "77777",
                AssistantContextCategory.Partners),
            new AssistantContextFact(
                "password", "كلمة المرور", "سر-لا-يظهر-أبدًا"),
            new AssistantContextFact(
                "national", "الرقم القومي", "29901010000000")
        };

        [Theory]
        [InlineData(UserRole.Employee)]
        [InlineData(UserRole.Viewer)]
        public void AssistantContext_BelowFinancial_NothingLeaks(
            UserRole role)
        {
            var result = ContextualAssistantContext.Build(
                Subject(role), "ملف العميل 360", SecretFacts());

            Assert.Contains("قائمة العملاء", result.PromptText);
            foreach (string secret in new[]
                     {
                         "987654", "55555", "77777",
                         "سر-لا-يظهر-أبدًا", "29901010000000",
                         "رصيد العميل السري", "راتب الموظف السري",
                         "توزيع الشركاء السري", "كلمة المرور",
                         "الرقم القومي"
                     })
                Assert.DoesNotContain(secret, result.PromptText);
            Assert.Single(result.IncludedFacts);
            Assert.Equal(5, result.WithheldCount);
            // عدد المحجوب نفسه لا يدخل المطالبة.
            Assert.DoesNotContain("5", result.PromptText);
        }

        [Fact]
        public void AssistantContext_AccountantFinancialOnly_ManagerPayroll()
        {
            var accountant = ContextualAssistantContext.Build(
                Subject(UserRole.Accountant),
                "ملف العميل 360", SecretFacts());
            Assert.Contains("987654", accountant.PromptText);
            Assert.DoesNotContain("55555", accountant.PromptText);
            Assert.DoesNotContain("77777", accountant.PromptText);
            Assert.DoesNotContain("سر-لا-يظهر-أبدًا",
                accountant.PromptText);

            var manager = ContextualAssistantContext.Build(
                Subject(UserRole.Manager),
                "ملف العميل 360", SecretFacts());
            Assert.Contains("987654", manager.PromptText);
            Assert.Contains("55555", manager.PromptText);
            Assert.Contains("77777", manager.PromptText);
            // الحساس دائمًا محجوب حتى عن المدير.
            Assert.DoesNotContain("سر-لا-يظهر-أبدًا",
                manager.PromptText);
            Assert.DoesNotContain("29901010000000",
                manager.PromptText);
        }

        [Fact]
        public void AssistantContext_NoSession_AllWithheld()
        {
            var result = ContextualAssistantContext.Build(
                null, "ملف العميل 360 — عميل سري", SecretFacts());
            Assert.Equal(string.Empty, result.PromptText);
            Assert.Empty(result.IncludedFacts);
            Assert.Equal(6, result.WithheldCount);
        }

        [Fact]
        public void AssistantContext_RecordScopeOfficeModule_Enforced()
        {
            string office = "assistant-record-office";
            var applied = ModuleShellGate.ApplyState(office,
                new Dictionary<string, bool>());
            Assert.True(applied.Success);

            AssistantContextFact RecordFact(
                string key, RecordDescriptor record) => new(
                    key, "حقيقة سجل " + key, "قيمة-" + key,
                    AssistantContextCategory.Financial,
                    Record: record);

            var facts = new[]
            {
                RecordFact("own", new RecordDescriptor(
                    "clients", "client:1", office,
                    OwnerUserId: "user-1")),
                RecordFact("other-owner", new RecordDescriptor(
                    "clients", "client:2", office,
                    OwnerUserId: "user-2")),
                RecordFact("other-office", new RecordDescriptor(
                    "clients", "client:3", "office-elsewhere",
                    OwnerUserId: "user-1"))
            };
            var ownOnly = ContextualAssistantContext.Build(
                Subject(UserRole.Accountant, office,
                    RecordScope.Own),
                "ملف العميل 360", facts);
            Assert.Contains("قيمة-own", ownOnly.PromptText);
            Assert.DoesNotContain("قيمة-other-owner",
                ownOnly.PromptText);
            Assert.DoesNotContain("قيمة-other-office",
                ownOnly.PromptText);

            // مديول معطّل لهذا المكتب يحجب حتى سجل صاحبه.
            string disabledOffice = "assistant-disabled-office";
            var disabled = ModuleShellGate.ApplyState(
                disabledOffice,
                new Dictionary<string, bool>
                {
                    ["clients"] = false
                });
            Assert.True(disabled.Success);
            var blocked = ContextualAssistantContext.Build(
                Subject(UserRole.Manager, disabledOffice),
                "ملف العميل 360",
                new[]
                {
                    RecordFact("disabled", new RecordDescriptor(
                        "clients", "client:1", disabledOffice,
                        OwnerUserId: "user-1"))
                });
            Assert.Equal(string.Empty, blocked.PromptText);
            Assert.DoesNotContain("قيمة-disabled",
                blocked.PromptText);
        }

        [Fact]
        public void AssistantContext_Client360Facts_FinancialGate()
        {
            var profile = ProfileWithPhases(new[]
            {
                new Client360BillingPhaseDto
                {
                    Id = "P1", Title = "دفعة أولى", Sequence = 1,
                    Amount = 100_000m, PaidAmount = 100_000m
                }
            });
            var facts = CrmContent.BuildAssistantContextFacts(profile);
            Assert.All(facts, f => Assert.Equal(
                AssistantContextCategory.Financial, f.Category));

            string office = "assistant-client360-office";
            Assert.True(ModuleShellGate.ApplyState(office,
                new Dictionary<string, bool>()).Success);
            // واصف السجل بمكتب الـShell الحالي؛ نعيد ربطه
            // بمكتب الاختبار حتى يُختبر النطاق لا المكتب.
            var rebound = facts.Select(f => f with
            {
                Record = f.Record is null
                    ? null
                    : f.Record with { OfficeId = office }
            }).ToArray();

            var employee = ContextualAssistantContext.Build(
                Subject(UserRole.Employee, office),
                "ملف العميل 360", rebound);
            Assert.Equal(string.Empty, employee.PromptText);
            Assert.DoesNotContain("عميل تجريبي",
                employee.PromptText);

            var accountant = ContextualAssistantContext.Build(
                Subject(UserRole.Accountant, office),
                "ملف العميل 360", rebound);
            Assert.Contains("عميل تجريبي", accountant.PromptText);
            Assert.Contains("مرحلة فوترة", accountant.PromptText);
        }

        [Fact]
        public void GeminiAsk_ContextFilteredAndNeverCached()
        {
            string ask = Read("Services", "GeminiAIService.Ask.cs");
            Assert.Contains(
                "ContextualAssistantContext.BuildForCurrentUser",
                ask);
            // لا أسئلة جاهزة ولا كاش قراءة/كتابة لسؤال سياقي.
            Assert.Contains("!hasContext && ReadyQuestions", ask);
            Assert.Contains("!hasAttachments && !hasContext", ask);
            Assert.Contains("contextPrompt", ask);
        }
    }
}
