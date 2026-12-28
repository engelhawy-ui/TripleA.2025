using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Plan4.Hr;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 موجة 4 HR: محوّل قراءة فقط من الموظفين ورواتبهم
    /// القائمة إلى HR خطة 4 — نقل حرفي للمسجل، بلا معدلات أو
    /// بنود مخترعة، وبلا تعديل للمصدر، وبلا بيانات حساسة.
    /// </summary>
    public class Plan4HrAdapterTests
    {
        private static Employee Emp(
            int id, string name,
            decimal baseSalary = 10000m, decimal netSalary = 9200m,
            EmployeeStatus status = EmployeeStatus.Active) =>
            new()
            {
                Id = id,
                Name = name,
                JobTitle = "محاسب",
                BaseSalary = baseSalary,
                NetSalary = netSalary,
                HireDate = new DateTime(2024, 3, 1),
                Status = status,
                PhoneNumber = "01000000000",
                IdCardNumber = "29001010000000",
                InsuranceNumber = "INS-1",
                BankAccountNumber = "EG0000000000000000000000000",
                Email = "emp@example.com",
                Address = "عنوان خاص"
            };

        private static OfficeExpense Expense(
            int id, string category, string? receiver,
            decimal amount, DateTime? date = null) =>
            new()
            {
                ID = id,
                Category = category,
                Receiver = receiver,
                Amount = amount,
                Date = date ?? new DateTime(2026, 12, 1),
                Description = "راتب شهر 12",
                PaymentMethod = "كاش",
                ExpenseType = "مكتب"
            };

        [Fact]
        public void FromEmployee_PreservesRecordedSalariesVerbatim()
        {
            var snapshot = HrOperationalAdapter.FromEmployee(
                Emp(4, "  إسلام  ", 10000.125m, 9200.50m));

            Assert.Equal("4", snapshot.EmployeeId);
            Assert.Equal(4, snapshot.SourceEmployeeId);
            Assert.Equal("إسلام", snapshot.Name);
            Assert.Equal("نشط", snapshot.StatusLabel);
            Assert.True(snapshot.IsCurrent);
            Assert.Equal(new DateOnly(2024, 3, 1), snapshot.HireDate);
            // نقل حرفي بلا تقريب ولا إعادة حساب.
            Assert.Equal(10000.125m, snapshot.RecordedBaseSalary);
            Assert.Equal(9200.50m, snapshot.RecordedNetSalary);
            Assert.Equal(799.625m, snapshot.RecordedBaseMinusNet);
            Assert.True(snapshot.HasRecordedSalary);
        }

        [Fact]
        public void Snapshot_CarriesNoSensitiveEmployeeData()
        {
            var propertyNames = typeof(HrEmployeeSnapshot)
                .GetProperties().Select(p => p.Name).ToArray();
            foreach (var forbidden in new[]
                     {
                         "Phone", "IdCard", "National", "Insurance",
                         "Bank", "Email", "Address", "Photo",
                         "Permissions"
                     })
            {
                Assert.DoesNotContain(propertyNames,
                    name => name.Contains(
                        forbidden, StringComparison.OrdinalIgnoreCase));
            }
        }

        [Fact]
        public void ToPayrollInput_NoInventedLinesRatesOrDeductions()
        {
            var employee = Emp(4, "إسلام", 10000m, 9200m);
            var input = HrOperationalAdapter.ToPayrollInput(
                HrOperationalAdapter.FromEmployee(employee), "2026-12");

            Assert.Equal("4", input.EmployeeId);
            Assert.Equal("2026-12", input.PeriodLabel);
            Assert.Equal(10000m, input.BaseSalary);
            // الفرق 800 لا يتحول لاستقطاع، ولا أي نسبة مخترعة.
            Assert.Empty(input.Lines);

            var payslip = PayrollLogic.Calculate(input);
            Assert.Equal(10000m, payslip.GrossPay);
            Assert.Equal(0m, payslip.TotalDeductions);
            Assert.Equal(10000m, payslip.NetPay);
            Assert.Equal(0m, payslip.TotalEmployerCosts);
            // الصافي المسجل يبقى مرجعًا في اللقطة كما هو.
            Assert.Equal(9200m, HrOperationalAdapter
                .FromEmployee(employee).RecordedNetSalary);
        }

        [Fact]
        public void ToPayrollInputs_CurrentEmployeesOnly()
        {
            var inputs = HrOperationalAdapter.ToPayrollInputs(new[]
            {
                Emp(1, "نشط"),
                Emp(2, "إجازة", status: EmployeeStatus.OnLeave),
                Emp(3, "مستقيل", status: EmployeeStatus.Resigned),
                Emp(4, "منتهي", status: EmployeeStatus.Terminated),
                Emp(5, "متقاعد", status: EmployeeStatus.Retired)
            }, "2026-12");

            Assert.Equal(
                new[] { "1", "2" },
                inputs.Select(i => i.EmployeeId).OrderBy(x => x));
            Assert.All(inputs, i => Assert.Empty(i.Lines));
        }

        [Fact]
        public void Build_FiltersSalaryExpensesAndMatchesReceiver()
        {
            var employees = new[] { Emp(4, "إسلام"), Emp(7, "سارة") };
            var expenses = new[]
            {
                Expense(10, "رواتب الموظفين", "إسلام", 9200m,
                    new DateTime(2026, 12, 1)),
                // صيغة قديمة للفئة تلتقطها قاعدة البرنامج القائمة.
                Expense(11, "مرتبات", "سارة", 8000m,
                    new DateTime(2026, 11, 1)),
                Expense(12, "إيجار", "إسلام", 6000m),
                Expense(13, "رواتب الموظفين", "شخص غير مسجل", 5000m,
                    new DateTime(2026, 12, 2))
            };

            var snapshot = HrOperationalAdapter.Build(
                employees, expenses);

            Assert.Equal(2, snapshot.CurrentEmployeeCount);
            Assert.Equal(20000m,
                snapshot.TotalRecordedBaseSalaryCurrent);
            Assert.Equal(18400m,
                snapshot.TotalRecordedNetSalaryCurrent);
            Assert.Equal(3, snapshot.SalaryPayments.Count);
            Assert.Equal(17200m, snapshot.TotalSalaryPaidMatched);
            Assert.Equal(5000m, snapshot.TotalSalaryPaidUnmatched);
            var unmatched = Assert.Single(snapshot.SalaryPayments,
                p => !p.IsMatchedToEmployee);
            Assert.Equal(13, unmatched.SourceExpenseId);
            Assert.Contains(snapshot.Issues,
                i => i.Contains("بلا موظف مطابق"));
            // مرتبة بالتاريخ: نوفمبر قبل ديسمبر.
            Assert.Equal(11, snapshot.SalaryPayments[0].SourceExpenseId);
        }

        [Fact]
        public void SalaryPayments_DuplicateNamesAreAmbiguousNotGuessed()
        {
            var employees = new[] { Emp(1, "أحمد"), Emp(2, "أحمد") };
            var payments = HrOperationalAdapter.SalaryPayments(
                employees,
                new[] { Expense(10, "رواتب الموظفين", "أحمد", 9000m) });

            var payment = Assert.Single(payments);
            Assert.False(payment.IsMatchedToEmployee);
            Assert.Null(payment.EmployeeId);

            var snapshot = HrOperationalAdapter.Build(
                employees,
                new[] { Expense(10, "رواتب الموظفين", "أحمد", 9000m) });
            Assert.Contains(snapshot.Issues,
                i => i.Contains("اسم موظف مكرر"));
        }

        [Fact]
        public void TotalPaidTo_SumsRecordedPaymentsInPeriodOnly()
        {
            var employees = new[] { Emp(4, "إسلام") };
            var payments = HrOperationalAdapter.SalaryPayments(
                employees, new[]
                {
                    Expense(10, "رواتب الموظفين", "إسلام", 9200m,
                        new DateTime(2026, 11, 30)),
                    Expense(11, "رواتب الموظفين", "إسلام", 9200m,
                        new DateTime(2026, 12, 1)),
                    Expense(12, "رواتب الموظفين", "إسلام", 1000m,
                        new DateTime(2026, 12, 31)),
                    Expense(13, "رواتب الموظفين", "إسلام", 9200m,
                        new DateTime(2027, 1, 1))
                });

            Assert.Equal(10200m, HrOperationalAdapter.TotalPaidTo(
                "4", payments,
                new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)));
            Assert.Equal(0m, HrOperationalAdapter.TotalPaidTo(
                "99", payments,
                new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)));
        }

        [Fact]
        public void Build_ReportsDataIssuesWithoutFixingThem()
        {
            var employees = new[]
            {
                Emp(1, "بلا راتب", 0m, 0m),
                Emp(2, "سالب", -100m, -100m),
                Emp(3, "صافيه أكبر", 8000m, 8500m),
                Emp(4, "   ", 5000m, 5000m),
                Emp(4, "مكرر الرقم", 5000m, 5000m),
                // مستقيل بلا راتب: لا ملاحظة «بلا راتب مسجل».
                Emp(5, "مستقيل", 0m, 0m, EmployeeStatus.Resigned)
            };
            var snapshot = HrOperationalAdapter.Build(
                employees,
                new[] { Expense(10, "رواتب الموظفين", "سالب", 0m) });

            Assert.Contains(snapshot.Issues,
                i => i.Contains("بلا راتب مسجل"));
            Assert.Contains(snapshot.Issues,
                i => i.Contains("راتب مسجل سالب"));
            Assert.Contains(snapshot.Issues,
                i => i.Contains("لم يُستنتج أي بدل"));
            Assert.Contains(snapshot.Issues,
                i => i.Contains("موظف بلا اسم"));
            Assert.Contains(snapshot.Issues,
                i => i.Contains("رقم موظف مكرر"));
            Assert.Contains(snapshot.Issues,
                i => i.Contains("مبلغ غير موجب"));
            Assert.DoesNotContain(snapshot.Issues,
                i => i.Contains("مستقيل") && i.Contains("بلا راتب"));
            // القيم الشاذة منقولة كما هي لا مصححة.
            Assert.Equal(-100m, snapshot.Employees
                .Single(e => e.SourceEmployeeId == 2)
                .RecordedBaseSalary);
        }

        [Fact]
        public void Build_IsReadOnly_SourceUnchanged()
        {
            var employee = Emp(4, "إسلام", 10000m, 9200m);
            var expense = Expense(
                10, "رواتب الموظفين", "إسلام", 9200m);
            var employees = new List<Employee> { employee };
            var expenses = new List<OfficeExpense> { expense };

            var snapshot = HrOperationalAdapter.Build(
                employees, expenses);

            Assert.Single(employees);
            Assert.Single(expenses);
            Assert.Equal("إسلام", employee.Name);
            Assert.Equal(10000m, employee.BaseSalary);
            Assert.Equal(9200m, employee.NetSalary);
            Assert.Equal(EmployeeStatus.Active, employee.Status);
            Assert.Equal(9200m, expense.Amount);
            Assert.Equal("إسلام", expense.Receiver);
            Assert.Single(snapshot.Employees);
            Assert.Single(snapshot.SalaryPayments);
        }

        [Fact]
        public void UnknownStatus_IsShownAsUnknownNotActive()
        {
            var snapshot = HrOperationalAdapter.FromEmployee(
                Emp(9, "غامض", status: (EmployeeStatus)99));

            Assert.Equal("غير معروف (99)", snapshot.StatusLabel);
            Assert.False(snapshot.IsCurrent);
        }

        [Fact]
        public void EmptyInputs_EmptySnapshotAndNullsThrow()
        {
            var snapshot = HrOperationalAdapter.Build(
                Array.Empty<Employee>(), Array.Empty<OfficeExpense>());

            Assert.Empty(snapshot.Employees);
            Assert.Empty(snapshot.SalaryPayments);
            Assert.Empty(snapshot.Issues);
            Assert.Equal(0, snapshot.CurrentEmployeeCount);
            Assert.Equal(0m, snapshot.TotalRecordedNetSalaryCurrent);
            Assert.Equal(0m, snapshot.TotalSalaryPaidMatched);

            Assert.Throws<ArgumentNullException>(
                () => HrOperationalAdapter.FromEmployee(null!));
            Assert.Throws<ArgumentNullException>(
                () => HrOperationalAdapter.Build(null!, expenses: null!));
            Assert.Throws<ArgumentException>(() =>
                HrOperationalAdapter.ToPayrollInput(
                    HrOperationalAdapter.FromEmployee(Emp(1, "أ")), " "));
        }
    }
}
