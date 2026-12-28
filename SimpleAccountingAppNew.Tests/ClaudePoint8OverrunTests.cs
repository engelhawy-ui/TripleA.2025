using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// نقطة 8 (مراجعة Claude): تجاوز دفع مورد/سحب/تحويل فوق
    /// المتاح لم يعد تحذير متابعة — صلاحية اعتماد للمسؤول
    /// والمدير فقط، سبب مصنّف ومكتوب إلزامي، حد سالب صلب لا
    /// يتجاوزه حتى المسؤول، ودفع المورد يُفحص على رصيد
    /// الخزينة أيضًا والدفعة غير المرتبطة على رصيد المورد
    /// المفتوح. كل الأرقام وهمية من سيناريوهات
    /// docs/CLAUDE-FIX-SCENARIOS-8-9-11.md (8-1…8-8).
    /// </summary>
    public class ClaudePoint8OverrunTests
    {
        private const string Category = "دفعة مقدمة متفق عليها";
        private const string Reason =
            "اتفاق مكتوب مع المورد على دفعة مقدمة هذا الأسبوع";

        private static OverrunDecision Evaluate(
            IReadOnlyList<OverrunCheck> checks, UserRole? role,
            string? category = Category, string? reason = Reason) =>
            OverrunPolicyService.Evaluate(
                checks, role, "مستخدم وهمي", category, reason,
                "دفعة المورد");

        // 8-1: فاتورة 10,000 مدفوع 7,000 متبقٍّ 3,000، دفعة
        // 5,000 من كاش 20,000 — المحاسب يُرفض بالأرقام.
        [Fact]
        public void InvoiceOverrun_Accountant_RejectedNoPermission()
        {
            var checks = new[]
            {
                OverrunPolicyService.InvoiceCheck(
                    "INV-وهمية", 10000m, 3000m, 5000m),
                OverrunPolicyService.TreasuryCheck(
                    "كاش", 20000m, 5000m,
                    OverrunPolicyService.DefaultTreasuryHardFloor)
            };
            var decision = Evaluate(checks, UserRole.Accountant);
            Assert.Equal(
                OverrunOutcome.RejectedNoPermission, decision.Outcome);
            Assert.False(decision.CanProceed);
            Assert.Contains("2,000", decision.Message);
            Assert.Null(decision.AuditReason);
        }

        // 8-1 بعد: المدير بسبب مصنّف ومكتوب يعتمد، والسجل
        // يحمل الرقمين والمعتمد وأنه المُدخل نفسه.
        [Fact]
        public void InvoiceOverrun_ManagerWithReason_ApprovedAndAudited()
        {
            var checks = new[]
            {
                OverrunPolicyService.InvoiceCheck(
                    "INV-وهمية", 10000m, 3000m, 5000m),
                OverrunPolicyService.TreasuryCheck(
                    "كاش", 20000m, 5000m,
                    OverrunPolicyService.DefaultTreasuryHardFloor)
            };
            var decision = Evaluate(checks, UserRole.Manager);
            Assert.Equal(OverrunOutcome.Approved, decision.Outcome);
            Assert.True(decision.CanProceed);
            Assert.NotNull(decision.AuditReason);
            Assert.Contains("تجاوز 2,000", decision.AuditReason);
            Assert.Contains(Category, decision.AuditReason);
            Assert.Contains("المعتمد هو المُدخل نفسه",
                decision.AuditReason);
            Assert.True(decision.AuditReason!.Length <= 480);
        }

        [Fact]
        public void Overrun_ManagerWithoutOrShortReason_Rejected()
        {
            var checks = new[]
            {
                OverrunPolicyService.TreasuryCheck(
                    "كاش", 3000m, 5000m,
                    OverrunPolicyService.DefaultTreasuryHardFloor)
            };
            Assert.Equal(
                OverrunOutcome.RejectedMissingReason,
                Evaluate(checks, UserRole.Manager, null, null).Outcome);
            Assert.Equal(
                OverrunOutcome.RejectedMissingReason,
                Evaluate(checks, UserRole.Manager, Category, "قصير")
                    .Outcome);
            Assert.Equal(
                OverrunOutcome.RejectedMissingReason,
                Evaluate(checks, UserRole.Manager, "تصنيف مخترع", Reason)
                    .Outcome);
        }

        // 8-4: سحب 20,000 من كاش 3,000 ناتجه ‎-17,000 تحت
        // الحد ‎-10,000 — رفض حتى على المسؤول وبسبب كامل.
        [Fact]
        public void HardLimit_EvenAdminWithReason_Rejected()
        {
            var checks = new[]
            {
                OverrunPolicyService.TreasuryCheck(
                    "كاش", 3000m, 20000m,
                    OverrunPolicyService.DefaultTreasuryHardFloor)
            };
            var decision = Evaluate(checks, UserRole.Admin);
            Assert.Equal(
                OverrunOutcome.RejectedHardLimit, decision.Outcome);
            Assert.False(decision.CanProceed);
            Assert.Contains("-17,000", decision.Message);
        }

        // 8-3: سحب 5,000 من كاش 3,000 داخل الحد باعتماد وسبب.
        [Fact]
        public void WithdrawalWithinHardLimit_ManagerApproved()
        {
            var checks = new[]
            {
                OverrunPolicyService.TreasuryCheck(
                    "كاش", 3000m, 5000m,
                    OverrunPolicyService.DefaultTreasuryHardFloor)
            };
            var decision = Evaluate(
                checks, UserRole.Manager, "سحب مالك",
                "سحب مالك متفق عليه لتغطية التزام شخصي عاجل");
            Assert.Equal(OverrunOutcome.Approved, decision.Outcome);
            Assert.Equal(2000m, checks[0].OverrunAmount);
            Assert.Equal(-2000m, checks[0].ResultingBalance);
        }

        // 8-5: دفع مورد على متبقي فاتورة كافٍ لكن المحفظة
        // 1,000 والدفعة 5,000 — تجاوز خزينة 4,000 يحتاج اعتمادًا.
        [Fact]
        public void SupplierPayment_TreasuryOverrunOnly_NeedsApproval()
        {
            var checks = new[]
            {
                OverrunPolicyService.InvoiceCheck(
                    "INV-وهمية", 5000m, 5000m, 5000m),
                OverrunPolicyService.TreasuryCheck(
                    "محفظة", 1000m, 5000m,
                    OverrunPolicyService.DefaultTreasuryHardFloor)
            };
            Assert.False(checks[0].IsOverrun);
            Assert.Equal(4000m, checks[1].OverrunAmount);
            Assert.Equal(
                OverrunOutcome.RejectedNoPermission,
                Evaluate(checks, UserRole.Employee).Outcome);
            Assert.Equal(
                OverrunOutcome.Approved,
                Evaluate(checks, UserRole.Manager).Outcome);
        }

        // 8-2: دفعة غير مرتبطة 5,000 ورصيد المورد المفتوح
        // 3,000 — مقدمة متجاوزة 2,000 بنفس الحكم؛ ومورد بلا
        // فواتير رصيده صفر فالدفعة كلها مقدمة.
        [Fact]
        public void UnlinkedPayment_OverSupplierOpenBalance_NeedsApproval()
        {
            var checks = new[]
            {
                OverrunPolicyService.SupplierOpenBalanceCheck(
                    "مورد وهمي", 3000m, 5000m),
                OverrunPolicyService.TreasuryCheck(
                    "كاش", 20000m, 5000m,
                    OverrunPolicyService.DefaultTreasuryHardFloor)
            };
            Assert.Equal(2000m, checks[0].OverrunAmount);
            Assert.Equal(
                OverrunOutcome.RejectedNoPermission,
                Evaluate(checks, UserRole.Accountant).Outcome);
            Assert.Equal(
                OverrunOutcome.Approved,
                Evaluate(checks, UserRole.Admin).Outcome);

            var noInvoices = OverrunPolicyService
                .SupplierOpenBalanceCheck("مورد وهمي", 0m, 5000m);
            Assert.Equal(5000m, noInvoices.OverrunAmount);
        }

        // 8-7: حساب سالب أصلًا ‎-2,000 وخروج صغير 500 تجاوز
        // ناتجه ‎-2,500 يحتاج اعتمادًا ولو صغُر.
        [Fact]
        public void AlreadyNegative_SmallOutflow_StillOverrun()
        {
            var check = OverrunPolicyService.TreasuryCheck(
                "كاش", -2000m, 500m,
                OverrunPolicyService.DefaultTreasuryHardFloor);
            Assert.True(check.IsOverrun);
            Assert.Equal(2500m, check.OverrunAmount);
            Assert.Equal(
                OverrunOutcome.RejectedNoPermission,
                Evaluate(new[] { check }, UserRole.Accountant).Outcome);
        }

        // 8-8: تحويل من بنك صفر 4,000 تجاوز باعتماد؛ وعهدة
        // حدّها الصلب صفر فأي سالب مرفوض حتى باعتماد.
        [Fact]
        public void TransferAndCustodyFloor()
        {
            var bank = OverrunPolicyService.TreasuryCheck(
                "حساب بنكي", 0m, 4000m,
                OverrunPolicyService.TreasuryHardFloor("حساب بنكي"));
            Assert.Equal(4000m, bank.OverrunAmount);
            Assert.Equal(
                OverrunOutcome.Approved,
                Evaluate(new[] { bank }, UserRole.Manager).Outcome);

            Assert.Equal(0m, OverrunPolicyService
                .TreasuryHardFloor("عهدة موظف وهمي"));
            var custody = OverrunPolicyService.TreasuryCheck(
                "عهدة موظف وهمي", 1000m, 1500m,
                OverrunPolicyService.TreasuryHardFloor(
                    "عهدة موظف وهمي"));
            Assert.Equal(
                OverrunOutcome.RejectedHardLimit,
                Evaluate(new[] { custody }, UserRole.Admin).Outcome);
        }

        // سقف الفاتورة: مدفوع كلي لا يتجاوز ضعف إجماليها —
        // فاتورة 10,000 متبقيها 3,000 ودفعة 15,000 ناتجها
        // ‎-12,000 تحت سالب الإجمالي فرفض صلب حتى باعتماد.
        [Fact]
        public void InvoiceCap_DoubleTotal_HardRejected()
        {
            var check = OverrunPolicyService.InvoiceCheck(
                "INV-وهمية", 10000m, 3000m, 15000m);
            Assert.True(check.BreachesHardFloor);
            Assert.Equal(
                OverrunOutcome.RejectedHardLimit,
                Evaluate(new[] { check }, UserRole.Admin).Outcome);
        }

        // لا تجاوز أصلًا: مرور بلا اعتماد ولا سبب ولا تدقيق.
        [Fact]
        public void NoOverrun_ProceedsWithoutApproval()
        {
            var checks = new[]
            {
                OverrunPolicyService.InvoiceCheck(
                    "INV-وهمية", 10000m, 3000m, 3000m),
                OverrunPolicyService.TreasuryCheck(
                    "كاش", 20000m, 3000m,
                    OverrunPolicyService.DefaultTreasuryHardFloor)
            };
            var decision = Evaluate(
                checks, UserRole.Accountant, null, null);
            Assert.Equal(OverrunOutcome.NoOverrun, decision.Outcome);
            Assert.True(decision.CanProceed);
            Assert.Null(decision.AuditReason);
        }

        // الصلاحية في المصفوفة: مسؤول ومدير فقط.
        [Fact]
        public void PermissionMatrix_AdminAndManagerOnly()
        {
            Assert.True(PermissionService.Can(
                UserRole.Admin, AppPermission.ApproveBalanceOverrun));
            Assert.True(PermissionService.Can(
                UserRole.Manager, AppPermission.ApproveBalanceOverrun));
            Assert.False(PermissionService.Can(
                UserRole.Accountant,
                AppPermission.ApproveBalanceOverrun));
            Assert.False(PermissionService.Can(
                UserRole.Employee, AppPermission.ApproveBalanceOverrun));
            Assert.False(PermissionService.Can(
                UserRole.Viewer, AppPermission.ApproveBalanceOverrun));
            Assert.False(PermissionService.Can(
                UserRole.BoardMember,
                AppPermission.ApproveBalanceOverrun));
            Assert.False(PermissionService.Can(
                null, AppPermission.ApproveBalanceOverrun));
            Assert.False(PermissionService.IsAdminOnlyPermission(
                AppPermission.ApproveBalanceOverrun));
        }

        // 8-6 وإعادة الحساب داخل المعاملة: اعتماد تجاوز 2,000
        // لا يغطي تجاوزًا صار 3,500، ويغطي نقصانه أو زواله.
        [Fact]
        public void ApprovalStillCovers_OnlyUpToApprovedOverrun()
        {
            var approved = new[]
            {
                OverrunPolicyService.InvoiceCheck(
                    "INV-وهمية", 10000m, 3000m, 5000m)
            };
            var increased = new[]
            {
                OverrunPolicyService.InvoiceCheck(
                    "INV-وهمية", 10000m, 3000m, 6500m)
            };
            var decreased = new[]
            {
                OverrunPolicyService.InvoiceCheck(
                    "INV-وهمية", 10000m, 3000m, 3000m)
            };
            Assert.False(OverrunPolicyService.ApprovalStillCovers(
                approved, increased));
            Assert.True(OverrunPolicyService.ApprovalStillCovers(
                approved, decreased));
            Assert.True(OverrunPolicyService.ApprovalStillCovers(
                approved, approved));
        }

        // حدود مضبوطة موجبة بالخطأ تُحصَر عند صفر.
        [Fact]
        public void ConfiguredPositiveFloor_ClampedToZero()
        {
            Assert.Equal(0m, OverrunPolicyService.TreasuryHardFloor(
                "كاش", configuredFloor: 5000m));
            Assert.Equal(-20000m, OverrunPolicyService
                .TreasuryHardFloor("كاش", configuredFloor: -20000m));
        }
    }
}
