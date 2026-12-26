using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات جولة التجربة: مستحق الموردين الفعلي شاملًا دفعات
    /// على الحساب، أولوية العقود المنتهية وتكرار عنوان إشعار
    /// المورد، فتح حسابات العملاء بلا عميل عشوائي ومدينة «0»،
    /// افتراضي مصروفات المكتب بلا خلط شخصي وتصنيف غير المحدد،
    /// ومدة مشروع متقدم بلا تاريخ بدء. بيانات اصطناعية فقط.
    /// </summary>
    public class TourPriorityFixes21817Tests
    {
        private static readonly DateTime Today = new(2026, 12, 19);

        // ---------- 1) مستحق الموردين الفعلي ----------

        [Fact]
        public void SupplierDue_IncludesOnAccountPayments_MatchesTrueDue()
        {
            // سيناريو الجولة: بواقي الفواتير بالمرتبط فقط
            // 4,996,753.24 والمستحق الفعلي 333,818.59 بعد
            // خصم دفعات على الحساب 4,662,934.65
            var invoices = new[]
            {
                new PurchaseInvoice { ID = 1, SupplierOrContractorId = 7, TotalAmount = 5_000_000m },
                new PurchaseInvoice { ID = 2, SupplierOrContractorId = 8, TotalAmount = 100_000m }
            };
            var paidByInvoice = new Dictionary<int, decimal>
            {
                [1] = 3_246.76m,
                [2] = 100_000m
            };
            var onAccount = new[]
            {
                new SupplierPayment
                {
                    SupplierOrContractorId = 7, Amount = 4_662_934.65m,
                    PaymentDate = Today, PurchaseInvoiceId = null
                },
                // مرتبطة بفاتورة: مدفوعها داخل البواقي أصلًا،
                // لا تُخصم ثانية هنا
                new SupplierPayment
                {
                    SupplierOrContractorId = 7, Amount = 3_246.76m,
                    PaymentDate = Today, PurchaseInvoiceId = 1
                }
            };

            Assert.Equal(4_996_753.24m,
                FinancialSummaryService.SupplierInvoicesOutstandingTotal(
                    invoices, paidByInvoice));
            Assert.Equal(333_818.59m,
                FinancialSummaryService.SupplierFilteredOutstandingTotal(
                    invoices, paidByInvoice, onAccount,
                    supplierId: null, clientId: null,
                    fromDate: null, toDate: null));
        }

        [Fact]
        public void SupplierDue_OnAccountRespectsSupplierClientAndPeriod()
        {
            var invoices = new[]
            {
                new PurchaseInvoice { ID = 1, SupplierOrContractorId = 7, ClientId = 3, TotalAmount = 10_000m }
            };
            var paid = new Dictionary<int, decimal>();
            SupplierPayment OnAccount(int supplier, int? client, decimal amount, DateTime date) => new()
            {
                SupplierOrContractorId = supplier, CustomerId = client,
                Amount = amount, PaymentDate = date, PurchaseInvoiceId = null
            };
            var payments = new[]
            {
                OnAccount(7, 3, 4_000m, Today),                 // مطابقة
                OnAccount(8, 3, 1_000m, Today),                 // مورد آخر
                OnAccount(7, 4, 1_000m, Today),                 // عميل آخر
                OnAccount(7, null, 1_000m, Today),              // بلا عميل: لا تُنسب لعميل
                OnAccount(7, 3, 1_000m, Today.AddDays(-40))     // خارج الفترة
            };

            // فلتر مورد+عميل+فترة: المطابقة وحدها تخصم
            Assert.Equal(6_000m,
                FinancialSummaryService.SupplierFilteredOutstandingTotal(
                    invoices, paid, payments,
                    supplierId: 7, clientId: 3,
                    fromDate: Today.AddDays(-30), toDate: Today));
            // بلا فلاتر: دفعات كل مورد تخصم من مستحقه وحده،
            // ففائض مورد آخر (1,000) لا يخفي مستحق هذا المورد:
            // 10,000 - 7,000 = 3,000
            Assert.Equal(3_000m,
                FinancialSummaryService.SupplierFilteredOutstandingTotal(
                    invoices, paid, payments,
                    supplierId: null, clientId: null,
                    fromDate: null, toDate: null));
        }

        // ---------- 2) أولوية العقود المنتهية + تكرار العنوان ----------

        [Fact]
        public void ContractExpiringToday_IsCritical_ExpiredIsNot()
        {
            var alerts = SmartAlertsBuilder.Build(
                new List<ClientBalanceInput>(),
                new List<SupervisionReceivableInput>(),
                new List<ContractExpiryInput>
                {
                    new("عقد ترخيص", 1, "LIC-T-1", "عميل تجريبي", Today),
                    new("عقد إشراف", 2, "SUP-T-2", "عميل تجريبي", Today.AddDays(-10))
                },
                new List<LicenseWorkflowInput>(),
                Today);

            var expiringToday = alerts.Single(a => a.Title.Contains("LIC-T-1"));
            Assert.Equal(NotificationPriority.Critical, expiringToday.Priority);
            var expired = alerts.Single(a => a.Title.Contains("SUP-T-2"));
            Assert.Equal(NotificationPriority.Medium, expired.Priority);
            Assert.NotEqual("عاجل جدًا", expired.PriorityLabel);
        }

        [Fact]
        public void SupplierNotification_TypeLineHiddenWhenItDuplicatesTitle()
        {
            var duplicated = new NotificationViewModel(new Notification
            {
                Title = "رصيد مستحق للمورد",
                Message = "المورد تجريبي لديه رصيد مستحق",
                Type = NotificationType.SupplierOverdue,
                Priority = NotificationPriority.High,
                CreatedAt = Today
            });
            Assert.Equal("رصيد مستحق للمورد", duplicated.TypeName);
            Assert.Equal(Visibility.Collapsed, duplicated.TypeNameVisibility);

            var distinct = new NotificationViewModel(new Notification
            {
                Title = "انتهاء رصيد العميل",
                Message = "رصيد العميل تجريبي سالب",
                Type = NotificationType.BalanceExhausted,
                Priority = NotificationPriority.High,
                CreatedAt = Today
            });
            Assert.Equal(Visibility.Visible, distinct.TypeNameVisibility);
        }

        // ---------- 3) حسابات العملاء ----------

        [Fact]
        public void ClientAccounts_NoDefaultClient_OnlyExplicitPreselection()
        {
            var clients = new List<Client>
            {
                new() { ID = 1, OwnerName = "عميل أول تجريبي" },
                new() { ID = 2, OwnerName = "عميل ثانٍ تجريبي" }
            };
            Assert.Null(AccountsContent.InitialClientSelection(clients, null));
            Assert.Null(AccountsContent.InitialClientSelection(clients, 99));
            Assert.Equal(2,
                AccountsContent.InitialClientSelection(clients, 2)?.ID);
            Assert.Contains("اختر العميل", AccountsContent.ChooseClientPrompt);
        }

        [Theory]
        [InlineData("0", "غير محددة")]
        [InlineData(" ٠ ", "غير محددة")]
        [InlineData("", "غير محددة")]
        [InlineData(null, "غير محددة")]
        [InlineData(" العاشر من رمضان ", "العاشر من رمضان")]
        public void ClientAccounts_CityZeroIsUnspecified(
            string? city, string expected) =>
            Assert.Equal(expected, AccountsContent.CityDisplay(city));

        [Fact]
        public void ClientAccounts_DatePickerLocalizedOnThisPageOnly()
        {
            var xaml = File.ReadAllText(Path.Combine(
                RepoRoot(), "AccountsContent.xaml"));
            Assert.Contains("Language=\"ar-EG\"", xaml);
            Assert.Contains("يوم/شهر/سنة", xaml);
            Assert.DoesNotContain("Enter text here", xaml);
        }

        // ---------- 4) مصروفات المكتب ----------

        [Fact]
        public void OfficeExpenses_DefaultIsOfficeOnly_NeverMixed()
        {
            Assert.Equal("مكتب", OfficeAccountsContent.DefaultExpenseTypeFilter);
            // بلا اختيار صريح: مكتب فقط لمالك السجلات وغيره
            Assert.Equal("مكتب", OfficeAccountsContent.EffectiveExpenseTypeFilter(
                UserRole.Manager, null));
            Assert.Equal("مكتب", OfficeAccountsContent.EffectiveExpenseTypeFilter(
                UserRole.Accountant, null));
            Assert.Equal("مكتب", OfficeAccountsContent.EffectiveExpenseTypeFilter(
                UserRole.Employee, "الكل"));
            // «الكل»/«شخصي» اختيار صريح من المالك وحده
            Assert.Equal("الكل", OfficeAccountsContent.EffectiveExpenseTypeFilter(
                UserRole.Manager, "الكل"));
            Assert.Equal("شخصي", OfficeAccountsContent.EffectiveExpenseTypeFilter(
                UserRole.Manager, "شخصي"));
            // لقطة افتراضية بلا فلتر مضبوط: مكتب فقط
            Assert.Equal("مكتب",
                new OfficeExpensesFilterSnapshot().ExpenseTypeFilter);
        }

        [Theory]
        [InlineData("مكتب", "مكتب")]
        [InlineData(" شخصي ", "شخصي")]
        [InlineData("", "غير محدد النوع")]
        [InlineData(null, "غير محدد النوع")]
        [InlineData("قديم", "غير محدد النوع (قديم)")]
        public void OfficeExpenses_UnspecifiedTypeClassifiedWithoutDataChange(
            string? type, string expected)
        {
            var expense = new OfficeExpense { ExpenseType = type! };
            Assert.Equal(expected, expense.DisplayExpenseType);
            // العرض لا يغيّر القيمة المخزّنة
            Assert.Equal(type, expense.ExpenseType);
        }

        // ---------- 5) مدة المشروع الفعلية ----------

        private static SiteProjectStage Stage(
            string status, decimal progress, DateTime? actualStart = null) => new()
            {
                StageName = "مرحلة تجريبية",
                Status = status,
                ProgressPercentage = progress,
                ActualStartDate = actualStart
            };

        [Fact]
        public void ProjectDuration_Progress875WithoutStartDate_IsNotNotStarted()
        {
            // 7 مراحل مكتملة من 8 بلا تواريخ بدء فعلية
            var stages = Enumerable.Range(0, 7)
                .Select(_ => Stage("مكتملة", 100m))
                .Append(Stage("لم تبدأ", 0m))
                .ToList();
            var text = SiteProjectDurationLogic.ActualDurationText(
                87.5m, "قيد التنفيذ", stages, null, Today);
            Assert.Equal("بدأ — تاريخ البدء الفعلي غير مسجل", text);
            Assert.NotEqual("لم يبدأ بعد", text);
        }

        [Fact]
        public void ProjectDuration_StatesAndRecordedStart()
        {
            // لم يبدأ فعلًا: صفر ومراحل لم تبدأ
            Assert.Equal("لم يبدأ بعد",
                SiteProjectDurationLogic.ActualDurationText(
                    0m, "لم تبدأ",
                    new[] { Stage("لم تبدأ", 0m) }, null, Today));
            // مكتمل بلا تاريخ بدء
            Assert.Equal("اكتمل — تاريخ البدء الفعلي غير مسجل",
                SiteProjectDurationLogic.ActualDurationText(
                    100m, "مكتملة",
                    new[] { Stage("مكتملة", 100m) }, Today, Today));
            // تقدم مرحلة وحده يكفي لإثبات البدء ولو صفر المشروع
            Assert.Equal("بدأ — تاريخ البدء الفعلي غير مسجل",
                SiteProjectDurationLogic.ActualDurationText(
                    0m, "لم تبدأ",
                    new[] { Stage("قيد التنفيذ", 20m) }, null, Today));
            // تاريخ بدء مسجل: مدة بالأيام كما كانت
            Assert.Equal("10 يوم",
                SiteProjectDurationLogic.ActualDurationText(
                    50m, "قيد التنفيذ",
                    new[] { Stage("قيد التنفيذ", 50m, Today.AddDays(-10)) },
                    null, Today));
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                   && !File.Exists(Path.Combine(dir.FullName, "AccountsContent.xaml")))
                dir = dir.Parent;
            return dir?.FullName
                   ?? throw new DirectoryNotFoundException("جذر المشروع غير موجود");
        }
    }
}
