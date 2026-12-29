using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.OwnersGovernance;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;

// جزء من OwnersUnionSectionContent (تقسيم ملف عملاق، خطة 4 مهمة 79) — أعضاء منقولة حرفيًا.
namespace SimpleAccountingAppNew.Views.Plan4
{
    public partial class OwnersUnionSectionContent
    {
        private void SavePolicyButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("حفظ سياسة التحصيل"))
                return;
            try
            {
                var policy = new Plan4OwnersCollectionPolicy
                {
                    AssociationId = _plan4AssociationId!.Value,
                    EffectiveFrom = DateOnly.FromDateTime(
                        DateTime.Today),
                    GraceDays = ParseDays(
                        PolicyGraceBox.Text, "أيام السماح"),
                    FirstReminderDays = ParseDays(
                        PolicyFirstBox.Text, "الإنذار الأول"),
                    SecondReminderDays = ParseOptionalDays(
                        PolicySecondBox.Text, "الإنذار الثاني"),
                    EscalationDays = ParseOptionalDays(
                        PolicyEscalationBox.Text, "التصعيد"),
                    LegalReferralDays = ParseOptionalDays(
                        PolicyLegalBox.Text, "الإحالة القانونية"),
                    LateFeePercent =
                        string.IsNullOrWhiteSpace(
                            PolicyLateFeeBox.Text)
                            ? null
                            : ParseAmount(PolicyLateFeeBox.Text,
                                "نسبة غرامة التأخير"),
                    ApprovalLimitAmount =
                        string.IsNullOrWhiteSpace(
                            PolicyApprovalLimitBox.Text)
                            ? null
                            : ParseAmount(
                                PolicyApprovalLimitBox.Text,
                                "حد اعتماد الصرف"),
                    Notes = "سياسة تحصيل من قسم اتحاد الملاك خطة 4"
                };
                _ = RunOperationalActionAsync("حفظ سياسة التحصيل",
                    async () =>
                {
                    using var context = AppDbContextFactory
                        .Default.CreateDbContext();
                    var money = new OwnersSectionMoneyService(
                        context);
                    await money.SavePolicyAsync(policy);
                    return "حُفظت سياسة الإنذار والتصعيد من " +
                        "اليوم بقيمها المدخلة — تظهر مرحلة كل " +
                        "وحدة في جدول الأعمار.";
                });
            }
            catch (Exception ex)
            {
                ActionStatusText.Text = ex.Message;
            }
        }

        private void CreateInstallmentButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("إنشاء اتفاق تقسيط"))
                return;
            if (ReceiptUnitCombo.SelectedValue is not string unitKey
                || !unitKey.StartsWith("U-",
                    StringComparison.Ordinal)
                || !int.TryParse(unitKey[2..], out int unitId))
            {
                ActionStatusText.Text =
                    "اختر الوحدة من تبويب الإيصالات أولًا " +
                    "لاتفاق التقسيط.";
                return;
            }
            long plan4UnitId = _existingUnitIdByPlan4UnitId
                .Where(pair => pair.Value == unitId)
                .Select(pair => pair.Key).FirstOrDefault();
            if (plan4UnitId == 0)
            {
                ActionStatusText.Text =
                    "وحدة التقسيط بلا مرآة Plan4 بعد.";
                return;
            }
            try
            {
                var plan = new Plan4OwnersInstallmentPlan
                {
                    AssociationId = _plan4AssociationId!.Value,
                    UnitId = plan4UnitId,
                    Title = InstallmentTitleBox.Text.Trim(),
                    TotalAmount = ParseAmount(
                        InstallmentTotalBox.Text, "إجمالي التقسيط"),
                    InstallmentCount = ParseDays(
                        InstallmentCountBox.Text, "عدد الأقساط"),
                    FirstDueDate = InstallmentFirstDuePicker
                            .SelectedDate is { } firstDue
                        ? DateOnly.FromDateTime(firstDue)
                        : throw new OwnersUnionFundException(
                            "أول استحقاق للتقسيط مطلوب."),
                    IntervalMonths = 1,
                    GraceDays = ParseOptionalDays(
                        InstallmentGraceBox.Text, "سماح التقسيط")
                        ?? 0
                };
                if (plan.InstallmentCount < 1)
                    throw new OwnersUnionFundException(
                        "عدد الأقساط واحد على الأقل.");
                _ = RunOperationalActionAsync("إنشاء اتفاق تقسيط",
                    async () =>
                {
                    using var context = AppDbContextFactory
                        .Default.CreateDbContext();
                    var money = new OwnersSectionMoneyService(
                        context);
                    var saved = await money
                        .AddInstallmentPlanAsync(plan);
                    OwnersTabs.SelectedIndex = 3;
                    return $"أُنشئ اتفاق تقسيط محفوظ «{saved.Title}»" +
                        $" بإجمالي {Money(saved.TotalAmount)} على " +
                        $"{saved.InstallmentCount} قسطًا شهريًا.";
                });
            }
            catch (Exception ex)
            {
                ActionStatusText.Text = ex.Message;
            }
        }

        // ---------- مهمة 58: ميزانية وموردون ----------

        private void SaveBudgetButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("حفظ الميزانية"))
                return;
            string title = BudgetTitleBox.Text.Trim();
            if (title.Length == 0)
                title = $"ميزانية {DateTime.Today.Year}";
            _ = RunOperationalActionAsync("حفظ الميزانية",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var service = new OwnersSectionBudgetService(
                    context);
                var budget = await service.SaveBudgetAsync(
                    _plan4AssociationId!.Value, DateTime.Today.Year,
                    title);
                return $"حُفظت ميزانية {budget.Year} «{budget.Title}»" +
                    " — أضف سطورها ثم اعتمدها.";
            });
        }

        private void AddBudgetLineButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("إضافة سطر ميزانية"))
                return;
            if (_budget == null)
            {
                ActionStatusText.Text =
                    "أنشئ ميزانية السنة أولًا ثم أضف سطورها.";
                return;
            }
            try
            {
                var kind = BudgetLineKindCombo.SelectedIndex == 0
                    ? OwnersBudgetLineKind.Income
                    : OwnersBudgetLineKind.Expense;
                string category = BudgetCategoryBox.Text.Trim();
                decimal planned = ParseAmount(
                    BudgetPlannedBox.Text, "المبلغ المخطط");
                var fund = SelectedFund(BudgetFundCombo);
                _ = RunOperationalActionAsync("إضافة سطر ميزانية",
                    async () =>
                {
                    using var context = AppDbContextFactory
                        .Default.CreateDbContext();
                    var service = new OwnersSectionBudgetService(
                        context);
                    await service.SaveBudgetLineAsync(
                        _budget.Id, kind, category, fund, planned,
                        null);
                    return $"حُفظ سطر ميزانية «{category}» " +
                        $"({fund.ArabicName()}) بمخطط " +
                        $"{Money(planned)} جنيه.";
                });
            }
            catch (Exception ex)
            {
                ActionStatusText.Text = ex.Message;
            }
        }

        private void ApproveBudgetButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("اعتماد الميزانية"))
                return;
            if (_budget == null)
            {
                ActionStatusText.Text =
                    "لا ميزانية للسنة لاعتمادها.";
                return;
            }
            string approvedBy = BudgetApprovedByBox.Text.Trim();
            if (approvedBy.Length == 0)
            {
                ActionStatusText.Text =
                    "اسم معتمد الميزانية مطلوب.";
                return;
            }
            _ = RunOperationalActionAsync("اعتماد الميزانية",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var service = new OwnersSectionBudgetService(
                    context);
                var budget = await service.ApproveBudgetAsync(
                    _budget.Id, approvedBy,
                    DateOnly.FromDateTime(DateTime.Today),
                    BudgetResolutionBox.Text.Trim());
                return $"اعتُمدت ميزانية {budget.Year} من " +
                    $"{budget.ApprovedBy} — محفوظة.";
            });
        }

        private void AddVendorButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("إضافة مورد"))
                return;
            string name = VendorNameBox.Text.Trim();
            if (name.Length == 0)
            {
                ActionStatusText.Text = "اسم المورد مطلوب.";
                return;
            }
            _ = RunOperationalActionAsync("إضافة مورد", async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var service = new OwnersSectionBudgetService(
                    context);
                var vendor = await service.AddVendorAsync(
                    new Plan4OwnersVendor
                    {
                        AssociationId = _plan4AssociationId!.Value,
                        Name = name,
                        Phone = VendorPhoneBox.Text.Trim(),
                        IsActive = true
                    });
                return $"أُضيف مورد محفوظ «{vendor.Name}».";
            });
        }

        private void AddContractButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("إضافة عقد مورد"))
                return;
            if (ContractVendorCombo.SelectedValue is not long vendorId)
            {
                ActionStatusText.Text =
                    "اختر مورد العقد أولًا (أضف موردًا إن لا يوجد).";
                return;
            }
            try
            {
                var contract = new Plan4OwnersVendorContract
                {
                    AssociationId = _plan4AssociationId!.Value,
                    VendorId = vendorId,
                    Title = ContractTitleBox.Text.Trim(),
                    Category = ContractCategoryBox.Text.Trim(),
                    FundKind = (Plan4OwnersFundKind)SelectedFund(
                        ContractFundCombo),
                    TotalAmount = ParseAmount(
                        ContractTotalBox.Text, "سقف العقد"),
                    StartDate = ContractStartPicker.SelectedDate
                            is { } start
                        ? DateOnly.FromDateTime(start)
                        : DateOnly.FromDateTime(DateTime.Today),
                    Status = Plan4OwnersVendorContractStatus.Active
                };
                _ = RunOperationalActionAsync("إضافة عقد مورد",
                    async () =>
                {
                    using var context = AppDbContextFactory
                        .Default.CreateDbContext();
                    var service = new OwnersSectionBudgetService(
                        context);
                    var saved = await service
                        .AddVendorContractAsync(contract);
                    return $"أُضيف عقد مورد محفوظ «{saved.Title}»" +
                        $" بسقف {Money(saved.TotalAmount)} جنيه.";
                });
            }
            catch (Exception ex)
            {
                ActionStatusText.Text = ex.Message;
            }
        }

        private void AddInvoiceButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("تسجيل فاتورة مورد"))
                return;
            if (VendorCombo.SelectedValue is not long vendorId)
            {
                ActionStatusText.Text =
                    "اختر مورد الفاتورة أولًا.";
                return;
            }
            try
            {
                var invoice = new Plan4OwnersVendorInvoice
                {
                    AssociationId = _plan4AssociationId!.Value,
                    VendorId = vendorId,
                    ContractId = InvoiceContractCombo.SelectedValue
                        is long contractId && contractId > 0
                        ? contractId : null,
                    InvoiceNumber = InvoiceNumberBox.Text.Trim(),
                    Category = InvoiceCategoryBox.Text.Trim(),
                    FundKind = (Plan4OwnersFundKind)SelectedFund(
                        InvoiceFundCombo),
                    Amount = ParseAmount(
                        InvoiceAmountBox.Text, "مبلغ الفاتورة"),
                    InvoiceDate = InvoiceDatePicker.SelectedDate
                            is { } invoiceDate
                        ? DateOnly.FromDateTime(invoiceDate)
                        : DateOnly.FromDateTime(DateTime.Today),
                    DueDate = InvoiceDuePicker.SelectedDate
                            is { } dueDate
                        ? DateOnly.FromDateTime(dueDate)
                        : DateOnly.FromDateTime(
                            DateTime.Today.AddDays(30)),
                    RecordedBy = "قسم اتحاد الملاك خطة 4"
                };
                _ = RunOperationalActionAsync("تسجيل فاتورة مورد",
                    async () =>
                {
                    using var context = AppDbContextFactory
                        .Default.CreateDbContext();
                    var service = new OwnersSectionBudgetService(
                        context);
                    var saved = await service
                        .AddVendorInvoiceAsync(invoice);
                    return $"سُجلت فاتورة مورد {saved.InvoiceNumber}" +
                        $" بمبلغ {Money(saved.Amount)} مستلمة " +
                        "بانتظار الاعتماد — لا سداد قبل اعتمادها.";
                });
            }
            catch (Exception ex)
            {
                ActionStatusText.Text = ex.Message;
            }
        }

        private void ApproveInvoiceButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("اعتماد فاتورة مورد"))
                return;
            if (VendorInvoicesGrid.SelectedItem
                is not VendorInvoiceRow row)
            {
                ActionStatusText.Text =
                    "اختر فاتورة مورد من الجدول لاعتمادها.";
                return;
            }
            string approvedBy = InvoiceApprovedByBox.Text.Trim();
            if (approvedBy.Length == 0)
            {
                ActionStatusText.Text =
                    "اسم معتمد الفاتورة مطلوب.";
                return;
            }
            _ = RunOperationalActionAsync("اعتماد فاتورة مورد",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var service = new OwnersSectionBudgetService(
                    context);
                var invoice = await service
                    .ApproveVendorInvoiceAsync(row.Invoice.Id,
                        approvedBy,
                        DateOnly.FromDateTime(DateTime.Today));
                return $"اعتُمدت فاتورة المورد " +
                    $"{invoice.InvoiceNumber} من {approvedBy} — " +
                    "جاهزة للسداد بمرجع.";
            });
        }

        private void PayInvoiceButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("سداد فاتورة مورد"))
                return;
            if (VendorInvoicesGrid.SelectedItem
                is not VendorInvoiceRow row)
            {
                ActionStatusText.Text =
                    "اختر فاتورة مورد معتمدة من الجدول لسدادها.";
                return;
            }
            string reference = InvoicePaymentRefBox.Text.Trim();
            if (reference.Length == 0)
            {
                ActionStatusText.Text =
                    "مرجع سداد الفاتورة مطلوب (إيصال/تحويل).";
                return;
            }
            _ = RunOperationalActionAsync("سداد فاتورة مورد",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var service = new OwnersSectionBudgetService(
                    context);
                var invoice = await service.PayVendorInvoiceAsync(
                    row.Invoice.Id, _existingAssociationId!.Value,
                    DateOnly.FromDateTime(DateTime.Today),
                    reference, null);
                return $"سُددت فاتورة المورد " +
                    $"{invoice.InvoiceNumber} بمبلغ " +
                    $"{Money(invoice.Amount)} وسُجلت مصروفًا في " +
                    "جداول الاتحاد القائمة بمرجعها.";
            });
        }

        private void RejectInvoiceButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("رفض فاتورة مورد"))
                return;
            if (VendorInvoicesGrid.SelectedItem
                is not VendorInvoiceRow row)
            {
                ActionStatusText.Text =
                    "اختر فاتورة مورد من الجدول لرفضها.";
                return;
            }
            string reason = InvoicePaymentRefBox.Text.Trim();
            if (reason.Length == 0)
            {
                ActionStatusText.Text =
                    "سبب رفض الفاتورة إلزامي (خانة المرجع/السبب).";
                return;
            }
            _ = RunOperationalActionAsync("رفض فاتورة مورد",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var service = new OwnersSectionBudgetService(
                    context);
                var invoice = await service
                    .RejectVendorInvoiceAsync(row.Invoice.Id, reason);
                return $"رُفضت فاتورة المورد " +
                    $"{invoice.InvoiceNumber} بسبب موثق.";
            });
        }

        // ---------- مهمة 58: بنك وإقفال ----------

        private void AddBankAccountButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("إضافة حساب بنكي"))
                return;
            try
            {
                decimal opening =
                    string.IsNullOrWhiteSpace(BankOpeningBox.Text)
                        ? 0m
                        : ParseSignedAmount(BankOpeningBox.Text,
                            "الرصيد الافتتاحي");
                var account = new Plan4OwnersBankAccount
                {
                    AssociationId = _plan4AssociationId!.Value,
                    Name = BankAccountNameBox.Text.Trim(),
                    BankName = BankNameBox.Text.Trim(),
                    AccountReference = BankRefBox.Text.Trim(),
                    FundKind = (Plan4OwnersFundKind)SelectedFund(
                        BankFundCombo),
                    OpeningBalance = opening,
                    OpeningDate = BankOpeningDatePicker.SelectedDate
                            is { } openingDate
                        ? DateOnly.FromDateTime(openingDate)
                        : DateOnly.FromDateTime(DateTime.Today),
                    IsActive = true
                };
                _ = RunOperationalActionAsync("إضافة حساب بنكي",
                    async () =>
                {
                    using var context = AppDbContextFactory
                        .Default.CreateDbContext();
                    var service = new OwnersSectionBudgetService(
                        context);
                    var saved = await service
                        .AddBankAccountAsync(account);
                    return $"أُضيف حساب بنكي محفوظ «{saved.Name}»" +
                        $" بافتتاحي {Money(saved.OpeningBalance)}.";
                });
            }
            catch (Exception ex)
            {
                ActionStatusText.Text = ex.Message;
            }
        }

        private static decimal ParseSignedAmount(
            string text, string label)
        {
            string cleaned = (text ?? string.Empty).Trim()
                .Replace("٫", ".").Replace(",", string.Empty);
            if (!decimal.TryParse(cleaned, NumberStyles.Number,
                    CultureInfo.InvariantCulture, out decimal amount)
                || amount == 0m
                || Math.Round(amount, 2) != amount)
                throw new OwnersUnionFundException(
                    $"{label} يجب أن يكون مبلغًا موقّعًا غير " +
                    "صفري بقرشين، مثل -1250.50 للصادر.");
            return amount;
        }

        private void AddBankLineButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("إضافة سطر كشف بنك"))
                return;
            var account = _bankAccounts.FirstOrDefault(a => a.IsActive)
                ?? _bankAccounts.FirstOrDefault();
            if (account == null)
            {
                ActionStatusText.Text =
                    "أضف حسابًا بنكيًا أولًا ثم سطور كشفه.";
                return;
            }
            try
            {
                var line = new Plan4OwnersBankStatementLine
                {
                    AssociationId = _plan4AssociationId!.Value,
                    BankAccountId = account.Id,
                    LineDate = BankLineDatePicker.SelectedDate
                            is { } lineDate
                        ? DateOnly.FromDateTime(lineDate)
                        : DateOnly.FromDateTime(DateTime.Today),
                    Description = BankLineDescBox.Text.Trim(),
                    Amount = ParseSignedAmount(
                        BankLineAmountBox.Text, "مبلغ سطر الكشف"),
                    Reference = BankLineRefBox.Text.Trim()
                };
                _ = RunOperationalActionAsync("إضافة سطر كشف بنك",
                    async () =>
                {
                    using var context = AppDbContextFactory
                        .Default.CreateDbContext();
                    var service = new OwnersSectionBudgetService(
                        context);
                    await service.AddBankStatementLineAsync(line);
                    return "أُضيف سطر كشف بنك محفوظ غير مطابَق " +
                        "بعد — شغّل المطابقة.";
                });
            }
            catch (Exception ex)
            {
                ActionStatusText.Text = ex.Message;
            }
        }

        private void ReconcileBankButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("المطابقة البنكية"))
                return;
            var account = _bankAccounts.FirstOrDefault(a => a.IsActive)
                ?? _bankAccounts.FirstOrDefault();
            if (account == null)
            {
                ActionStatusText.Text =
                    "لا حساب بنكي لمطابقته.";
                return;
            }
            _ = RunOperationalActionAsync("المطابقة البنكية",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var service = new OwnersSectionBudgetService(
                    context);
                var result = await service
                    .ReconcileBankAccountAsync(account.Id,
                        _existingAssociationId!.Value);
                return $"مطابقة «{account.Name}»: أزواج جديدة " +
                    $"{result.Matches.Count}، فرق " +
                    $"{Money(result.Difference)} جنيه، سطور " +
                    "غير مطابَقة " +
                    $"{result.UnmatchedStatementLines.Count}، " +
                    "حركات دفترية غير مطابَقة " +
                    $"{result.UnmatchedBookMovements.Count}." +
                    (result.IsFullyReconciled
                        ? " مطابقة تامة."
                        : " الفرق وغير المطابَق ظاهران للمتابعة.");
            });
        }

        private void IgnoreBankLineButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("تجاهل سطر كشف"))
                return;
            if (BankLinesGrid.SelectedItem is not BankLineRow row)
            {
                ActionStatusText.Text =
                    "اختر سطر كشف من الجدول لتجاهله بسبب.";
                return;
            }
            string reason = BankLineRefBox.Text.Trim();
            if (reason.Length == 0)
            {
                ActionStatusText.Text =
                    "سبب تجاهل سطر الكشف إلزامي (خانة المرجع/السبب).";
                return;
            }
            _ = RunOperationalActionAsync("تجاهل سطر كشف",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var service = new OwnersSectionBudgetService(
                    context);
                await service.IgnoreBankStatementLineAsync(
                    row.Line.Id, reason);
                return "تُجاهل سطر الكشف بسبب موثق وبقي ظاهرًا.";
            });
        }

        private (int Year, int Month) SelectedClosePeriod()
        {
            int year = int.TryParse(CloseYearBox.Text.Trim(),
                    out int parsedYear)
                ? parsedYear : DateTime.Today.Year;
            int month = int.TryParse(CloseMonthBox.Text.Trim(),
                    out int parsedMonth)
                ? parsedMonth : DateTime.Today.Month;
            return (year, month);
        }

        private void ClosePeriodButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("إقفال الشهر"))
                return;
            var (year, month) = SelectedClosePeriod();
            string closedBy = CloseByBox.Text.Trim();
            if (closedBy.Length == 0)
            {
                ActionStatusText.Text = "اسم من يقفل الشهر مطلوب.";
                return;
            }
            string? overrideReason =
                string.IsNullOrWhiteSpace(CloseOverrideBox.Text)
                    ? null : CloseOverrideBox.Text.Trim();
            var sum = _snapshot!.Summary;
            decimal allocatedPlan4 = _mirrorClaims
                .Sum(c => c.Allocated);
            var aging = OwnersArrearsAgingBuilder.Build(
                _mirrorClaims, DateTime.Today);
            var snapshot = new OwnersPeriodCloseSnapshotInput(
                sum.TotalCharged,
                sum.TotalCollected + allocatedPlan4,
                sum.TotalExpenses,
                sum.FundBalance + _netReceiptCash,
                aging.TotalOverdue,
                BuildBoardPackText());
            _ = RunOperationalActionAsync("إقفال الشهر",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var service = new OwnersSectionBudgetService(
                    context);
                var close = await service.ClosePeriodAsync(
                    _plan4AssociationId!.Value,
                    _existingAssociationId!.Value, year, month,
                    closedBy, overrideReason, snapshot);
                return $"أُقفل شهر {close.Month}/{close.Year} " +
                    $"بلقطة أرقام وبصمة {close.SnapshotHash?[..12]}…" +
                    " — لا حركات مؤرخة فيه حتى إعادة فتح موثقة.";
            });
        }

        private void ReopenPeriodButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("إعادة فتح الشهر"))
                return;
            var (year, month) = SelectedClosePeriod();
            string reopenedBy = CloseByBox.Text.Trim();
            string reason = CloseOverrideBox.Text.Trim();
            if (reopenedBy.Length == 0 || reason.Length == 0)
            {
                ActionStatusText.Text =
                    "إعادة الفتح تحتاج اسمًا وسببًا مكتوبًا.";
                return;
            }
            _ = RunOperationalActionAsync("إعادة فتح الشهر",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var service = new OwnersSectionBudgetService(
                    context);
                var close = await service.ReopenPeriodAsync(
                    _plan4AssociationId!.Value, year, month,
                    reopenedBy, reason);
                return $"أُعيد فتح شهر {close.Month}/{close.Year} " +
                    "بسبب موثق — لقطة إقفاله السابقة باقية.";
            });
        }

        private void ReceiptsGrid_SelectionChanged(object sender,
            SelectionChangedEventArgs e)
        {
            if (ReceiptsGrid.SelectedItem is ReceiptRow row)
                ShowReceiptPreview(row.Receipt);
        }

        private void ShowReceiptPreview(
            OwnersReceiptSnapshot receipt) =>
            ReceiptPreviewBox.Text =
                (_snapshot != null
                    && !_receiptIdByNumber.ContainsKey(
                        receipt.Number)
                    ? "سداد فعلي — PAY-… معرّف مصدري لا رقم " +
                      "إيصال مرقّم:\n"
                    : _receiptIdByNumber.ContainsKey(receipt.Number)
                        ? "إيصال Plan4 مرقم محفوظ:\n"
                        : "") +
                OwnersUnionReceiptText.Format(
                receipt,
                _snapshot?.AssociationName ?? DemoAssociationName,
                UnitLabel(receipt.UnitId));

        // طباعة/تصدير إيصال مفرد مرقّم من لقطته نفسها عبر
        // محرك الطباعة الموحد (صلاحية وتدقيق مركزيان).
        // التجريبي وسداد PAY القائم يخرجان بختمهما الصريح
        // حتى لا يُقرأ أيٌّ منهما إيصالًا رسميًا محفوظًا.
        private ReportDocument? SelectedReceiptDocument()
        {
            if (ReceiptsGrid.SelectedItem is not ReceiptRow row)
            {
                ActionStatusText.Text =
                    "اختر إيصالًا من الجدول لطباعته أو تصديره.";
                return null;
            }
            string? stamp = _demo
                ? "بيانات تجريبية موسومة — في الذاكرة فقط، " +
                  "لا يُحفظ ولا يُعتمد."
                : _snapshot != null
                    && !_receiptIdByNumber.ContainsKey(row.Receipt.Number)
                    ? "سداد فعلي — PAY-… معرّف مصدري لا رقم " +
                      "إيصال مرقّم محفوظ."
                    : null;
            return OwnersSingleReportOutput.ReceiptDocument(
                row.Receipt,
                _snapshot?.AssociationName ?? DemoAssociationName,
                UnitLabel(row.Receipt.UnitId), stamp);
        }

        private void PrintReceiptButton_Click(
            object sender, RoutedEventArgs e) =>
            SafeWindowOps.Observe(
                PrintReceiptButton_ClickAsync(),
                nameof(PrintReceiptButton_Click));

        private async Task PrintReceiptButton_ClickAsync()
        {
            try
            {
                if (SelectedReceiptDocument() is not ReportDocument doc)
                    return;
                var result = await OwnersSingleReportOutput.PrintAsync(
                    doc, "إيصال تحصيل اتحاد ملاك",
                    doc.Header.EntityCode);
                ActionStatusText.Text = result.Success
                    ? $"أُرسل الإيصال {doc.Header.EntityCode} للطباعة."
                    : result.ErrorMessage ?? "تعذرت طباعة الإيصال.";
            }
            catch (Exception ex)
            {
                ActionStatusText.Text =
                    "تعذرت طباعة الإيصال: " + ex.Message;
            }
        }

        private void ExportReceiptButton_Click(
            object sender, RoutedEventArgs e) =>
            SafeWindowOps.Observe(
                ExportReceiptButton_ClickAsync(),
                nameof(ExportReceiptButton_Click));

        private async Task ExportReceiptButton_ClickAsync()
        {
            try
            {
                if (SelectedReceiptDocument() is not ReportDocument doc)
                    return;
                var result = await OwnersSingleReportOutput.ExportAsync(
                    doc, "إيصال تحصيل اتحاد ملاك",
                    Window.GetWindow(this), doc.Header.EntityCode);
                if (!result.Success)
                    ActionStatusText.Text =
                        result.ErrorMessage ?? "تعذر تصدير الإيصال.";
            }
            catch (Exception ex)
            {
                ActionStatusText.Text =
                    "تعذر تصدير الإيصال: " + ex.Message;
            }
        }

        // مدخلات الإجراءات تعمل في الفعلي المحفوظ
        // والتجريبي الموسوم؛ الفارغ بلا بيانات يحرّكها.
        private void SetActionInputsEnabled(bool enabled)
        {
            foreach (var control in new Control[]
            {
                ExpenseFundCombo, ExpenseTitleBox,
                ExpenseAmountBox, TransferFromCombo,
                TransferToCombo, TransferAmountBox,
                TransferReasonBox, ReceiptUnitCombo,
                ReceiptAmountBox, ReceiptAdvanceFundCombo,
                ReverseReasonBox
            })
                control.IsEnabled = enabled;
        }

        // ---------- مساعدات عرض ----------
        private string UnitLabel(string unitId) =>
            _unitLabels.TryGetValue(unitId, out var label)
                ? label : unitId;

        private static OwnersFundKind SelectedFund(ComboBox combo) =>
            combo.SelectedValue is OwnersFundKind kind
                ? kind : OwnersFundKind.Operating;

        private static decimal ParseAmount(string text, string label)
        {
            string cleaned = (text ?? "").Trim()
                .Replace("٫", ".").Replace(",", "");
            if (!decimal.TryParse(cleaned, NumberStyles.Number,
                    CultureInfo.InvariantCulture, out decimal amount)
                || amount <= 0m)
                throw new OwnersUnionFundException(
                    $"{label} يجب أن يكون مبلغًا موجبًا بقرشين " +
                    "على الأكثر، مثل 1250.50.");
            return amount;
        }

        private static string Money(decimal value) =>
            value.ToString("#,##0.00",
                CultureInfo.InvariantCulture);

        private static string FrequencyUnitText(
            MaintenanceFrequencyUnit unit) => unit switch
        {
            MaintenanceFrequencyUnit.Days => "يوم",
            MaintenanceFrequencyUnit.Weeks => "أسبوع",
            MaintenanceFrequencyUnit.Months => "شهر",
            MaintenanceFrequencyUnit.Years => "سنة",
            _ => unit.ToString()
        };

        private static string DueStatusText(
            MaintenanceDueStatus status) => status switch
        {
            MaintenanceDueStatus.Inactive => "غير مفعّلة",
            MaintenanceDueStatus.Upcoming => "قادمة",
            MaintenanceDueStatus.DueSoon => "قريبة الاستحقاق",
            MaintenanceDueStatus.DueToday => "مستحقة اليوم",
            MaintenanceDueStatus.InGracePeriod =>
                "فات موعدها داخل السماح",
            MaintenanceDueStatus.Overdue => "متأخرة",
            _ => status.ToString()
        };

        private static string MeetingStatusText(
            OwnersMeetingStatus status) => status switch
        {
            OwnersMeetingStatus.Draft => "مسودة",
            OwnersMeetingStatus.NoticeSent => "أُرسل الإخطار",
            OwnersMeetingStatus.Held => "انعقد",
            OwnersMeetingStatus.Postponed => "مؤجل",
            OwnersMeetingStatus.Cancelled => "ملغي",
            _ => status.ToString()
        };

        private static string ResolutionStatusText(
            OwnersResolutionStatus status) => status switch
        {
            OwnersResolutionStatus.Draft => "مسودة",
            OwnersResolutionStatus.Proposed => "مطروح",
            OwnersResolutionStatus.Adopted => "معتمد",
            OwnersResolutionStatus.Rejected => "مرفوض",
            OwnersResolutionStatus.Deferred => "مؤجل",
            OwnersResolutionStatus.Cancelled => "ملغي",
            _ => status.ToString()
        };

        private static string OutcomeText(
            ResolutionOutcome outcome) => outcome switch
        {
            ResolutionOutcome.Adopted => "أُقرّ",
            ResolutionOutcome.Rejected => "رُفض",
            ResolutionOutcome.InvalidNoQuorum =>
                "لا قرار صحيح — لا نصاب",
            ResolutionOutcome.NoValidVotes => "لا أصوات صحيحة",
            _ => outcome.ToString()
        };

        private static string RuleText(ResolutionRule rule)
        {
            string denominator = rule.Denominator switch
            {
                ResolutionDenominator.VotesCastExcludingAbstain =>
                    "من الأصوات المُدلى بها دون الممتنعين",
                ResolutionDenominator.Represented =>
                    "من كل الممثَّلين",
                ResolutionDenominator.AllEligible =>
                    "من كل المؤهلين",
                _ => rule.Denominator.ToString()
            };
            string comparison = rule.Comparison ==
                ThresholdComparison.StrictlyGreater
                ? "أكثر من" : "على الأقل";
            return $"{comparison} {rule.RequiredFraction:P1} " +
                   denominator +
                   (rule.ByVotingWeight
                       ? " بالوزن التصويتي" : " بعدّ الوحدات");
        }

        private static string SourceText(WorkOrderSource source) =>
            source switch
            {
                WorkOrderSource.Manual => "يدوي",
                WorkOrderSource.PreventiveMaintenance =>
                    "صيانة وقائية",
                WorkOrderSource.Resolution => "تنفيذ قرار جمعية",
                WorkOrderSource.Emergency => "طارئ",
                WorkOrderSource.ResidentRequest => "طلب ساكن",
                _ => source.ToString()
            };

        private static string PriorityText(
            WorkOrderPriority priority) => priority switch
        {
            WorkOrderPriority.Low => "منخفضة",
            WorkOrderPriority.Normal => "عادية",
            WorkOrderPriority.High => "عالية",
            WorkOrderPriority.Urgent => "عاجلة",
            _ => priority.ToString()
        };

        // ---------- مهام 54/55/56: أشخاص وملكية وصناديق وخطط رسوم ----------

        private async Task LoadPeopleFundsFeePlansAsync(
            AppDbContext context, long plan4AssociationId)
        {
            var service = new OwnersPeopleFundsFeePlanService(
                context);
            _people = await service.ListPeopleAsync(
                plan4AssociationId);
            _ownerships = await service.ListOwnershipHistoryAsync(
                plan4AssociationId);
            _openingRecords = await service
                .ListOpeningRecordsAsync(plan4AssociationId);
            _fundAccountLinks = await service
                .ListFundAccountLinksAsync(plan4AssociationId);
            _feePlanSnapshots = await service.ListFeePlansAsync(
                plan4AssociationId);
            _correctionNotices = await service
                .ListFeeCorrectionNoticesAsync(plan4AssociationId);
            var todayOnly = DateOnly.FromDateTime(DateTime.Today);
            _fundIncomeSummary = await service
                .FundIncomeSummaryAsync(plan4AssociationId,
                    new DateOnly(todayOnly.Year, 1, 1),
                    todayOnly);
            _plan4Units = await context.Plan4OwnersUnits
                .AsNoTracking()
                .Where(u => u.AssociationId == plan4AssociationId)
                .OrderBy(u => u.UnitCode)
                .ToListAsync();
        }

        private void RefreshPeopleFundsFeePlans()
        {
            var unitLabel = _plan4Units.ToDictionary(u => u.Id,
                u => u.OwnerName == null
                    ? u.UnitCode
                    : $"{u.UnitCode} — {u.OwnerName}");
            var personName = _people.ToDictionary(p => p.Id,
                p => p.FullName);
            PeopleSummaryText.Text = _plan4AssociationId == null
                ? "طبقة Plan4 غير محملة — الأشخاص والملكية " +
                  "المؤرخة محجوبة حتى تنجح."
                : $"أشخاص مسجلون {_people.Count} " +
                  $"(نشط {_people.Count(p => p.IsActive)})، " +
                  $"علاقات ملكية مؤرخة {_ownerships.Count} " +
                  $"منها مفتوحة " +
                  $"{_ownerships.Count(o => o.ToDate == null)}. " +
                  "كل علاقة بسند موثق وتاريخ بدء، والنقل " +
                  "إغلاق وفتح لا تعديل اسم.";
            OwnershipGrid.ItemsSource = _ownerships.Select(o =>
                new OwnershipRow
                {
                    OwnershipId = o.Id,
                    UnitText = unitLabel.TryGetValue(o.UnitId,
                        out var label) ? label : $"وحدة {o.UnitId}",
                    PersonText = personName.TryGetValue(o.PersonId,
                        out var name) ? name : $"شخص {o.PersonId}",
                    RoleText = OwnershipRoleText(o.Role),
                    ShareText = o.SharePercent == null
                        ? "—"
                        : o.SharePercent.Value.ToString(
                            "0.####", CultureInfo.InvariantCulture),
                    PeriodText = $"{o.FromDate:yyyy-MM-dd} ← " +
                        (o.ToDate == null
                            ? "مفتوحة"
                            : o.ToDate.Value.ToString(
                                "yyyy-MM-dd")),
                    DocumentText = $"{o.DocumentType}: " +
                        o.DocumentReference +
                        (o.DocumentDate == null
                            ? ""
                            : $" ({o.DocumentDate:yyyy-MM-dd})")
                }).ToList();
            OwnershipEmptyText.Visibility =
                _ownerships.Count == 0
                    ? Visibility.Visible : Visibility.Collapsed;
            OwnershipUnitCombo.ItemsSource = _plan4Units
                .Select(u => new Plan4UnitChoice(u.Id,
                    unitLabel[u.Id])).ToList();
            if (OwnershipUnitCombo.SelectedIndex < 0
                && _plan4Units.Count > 0)
                OwnershipUnitCombo.SelectedIndex = 0;
            GovernanceUnitCombo.ItemsSource = _plan4Units
                .Select(u => new Plan4UnitChoice(u.Id,
                    unitLabel[u.Id])).ToList();
            if (GovernanceUnitCombo.SelectedIndex < 0
                && _plan4Units.Count > 0)
                GovernanceUnitCombo.SelectedIndex = 0;
            GovernanceProxyCombo.ItemsSource = _plan4Proxies
                .Select(g => new ProxyChoice(g.Id,
                    $"توكيل {g.Id}: {g.HolderName} عن " +
                    (unitLabel.TryGetValue(g.GrantorUnitId,
                        out var grantor)
                        ? grantor : $"وحدة {g.GrantorUnitId}")))
                .ToList();
            OwnershipPersonCombo.ItemsSource = _people
                .Where(p => p.IsActive)
                .Select(p => new PersonChoice(p.Id, p.FullName))
                .ToList();
            if (OwnershipPersonCombo.SelectedIndex < 0
                && OwnershipPersonCombo.Items.Count > 0)
                OwnershipPersonCombo.SelectedIndex = 0;

            var accountLabel = _bankAccounts.ToDictionary(
                a => a.Id,
                a => a.BankName == null
                    ? a.Name
                    : $"{a.Name} — {a.BankName}");
            string openingText = _openingRecords.Count == 0
                ? "لا افتتاحي بمحضر مسجل بعد."
                : "أحدث افتتاحي بمحضر: " + string.Join("؛ ",
                    _openingRecords
                        .GroupBy(r => r.FundKind)
                        .Select(g => g
                            .OrderByDescending(r => r.OpeningDate)
                            .ThenByDescending(r => r.Id)
                            .First())
                        .OrderBy(r => r.FundKind)
                        .Select(r =>
                            $"{((OwnersFundKind)r.FundKind).ArabicName()} " +
                            $"{Money(r.Amount)} بمحضر " +
                            $"{r.MinutesReference} " +
                            $"({r.MinutesDate:yyyy-MM-dd})"));
            FundAccountsSummaryText.Text =
                _plan4AssociationId == null
                    ? "طبقة Plan4 غير محملة."
                    : openingText + " " +
                      (_fundIncomeSummary == null
                          ? ""
                          : $"دخل السنة حتى اليوم: إيراد تحصيل " +
                            $"{Money(_fundIncomeSummary.ReceiptCashIn)}، " +
                            $"مصروفات صناديق " +
                            $"{Money(_fundIncomeSummary.FundExpensesOut)}، " +
                            $"صافي دخل " +
                            $"{Money(_fundIncomeSummary.NetIncome)}. " +
                            $"تحويلات داخلية بين الصناديق " +
                            $"{Money(_fundIncomeSummary.InternalTransfers)} " +
                            "— حركة داخلية لا إيراد ولا مصروف، " +
                            "أثرها على مجموع الصناديق صفر.");
            FundLinksGrid.ItemsSource = _fundAccountLinks.Select(
                l => new FundLinkRow
                {
                    FundText =
                        ((OwnersFundKind)l.FundKind).ArabicName(),
                    AccountText = accountLabel.TryGetValue(
                        l.BankAccountId, out var account)
                        ? account : $"حساب {l.BankAccountId}",
                    PrimaryText = l.IsPrimary ? "أساسي" : "مساند",
                    PeriodText = $"{l.FromDate:yyyy-MM-dd} ← " +
                        (l.ToDate == null
                            ? "مفتوح"
                            : l.ToDate.Value.ToString(
                                "yyyy-MM-dd"))
                }).ToList();
            FundLinksEmptyText.Visibility =
                _fundAccountLinks.Count == 0
                    ? Visibility.Visible : Visibility.Collapsed;
            LinkAccountCombo.ItemsSource = _bankAccounts
                .Select(a => new AccountChoice(a.Id,
                    accountLabel[a.Id])).ToList();
            if (LinkAccountCombo.SelectedIndex < 0
                && _bankAccounts.Count > 0)
                LinkAccountCombo.SelectedIndex = 0;

            FeePlansSummaryText.Text = _plan4AssociationId == null
                ? "طبقة Plan4 غير محملة."
                : $"خطط رسوم محفوظة {_feePlanSnapshots.Count} " +
                  $"(نشطة {_feePlanSnapshots.Count(s => s.Plan.IsActive)})، " +
                  $"إشعارات تصحيح {_correctionNotices.Count} " +
                  $"منها صادرة لم تُطبق " +
                  $"{_correctionNotices.Count(n => n.Status == Plan4OwnersFeeCorrectionNoticeStatus.Issued)}. " +
                  "لا إصدار معتمد بلا سند قرار، والتصحيح " +
                  "بإشعار مرقّم لا تعديل صامت.";
            FeePlansGrid.ItemsSource = _feePlanSnapshots.Select(
                s => new FeePlanRow
                {
                    FeePlanId = s.Plan.Id,
                    TitleText = s.Plan.Title +
                        (s.Plan.IsActive ? "" : " (موقوفة)"),
                    FundText =
                        $"{((OwnersFundKind)s.Plan.FundKind).ArabicName()} / " +
                        FrequencyText(s.Plan.Frequency) + " / " +
                        (s.Plan.Basis
                            == Plan4OwnersFeePlanBasis.FixedPerUnit
                            ? "ثابت لكل وحدة" : "مساحة×معامل"),
                    VersionText = s.CurrentVersion == null
                        ? "لا إصدار معتمد"
                        : $"إصدار {s.CurrentVersion.VersionNumber} " +
                          $"من {s.CurrentVersion.EffectiveFrom:yyyy-MM-dd}",
                    ComponentsText = s.Components.Count == 0
                        ? "—"
                        : string.Join("؛ ", s.Components.Select(
                            c => $"{c.Title} " +
                                 $"{Money(c.AmountPerPeriod)}")),
                    TotalText = Money(s.VersionTotal),
                    ResolutionText = s.CurrentVersion == null
                        ? "—"
                        : (s.CurrentVersion.ResolutionReference
                            ?? (s.CurrentVersion.ResolutionId == null
                                ? "—"
                                : $"قرار محفوظ " +
                                  s.CurrentVersion.ResolutionId))
                          + $" — اعتمد {s.CurrentVersion.ApprovedBy} " +
                          $"{s.CurrentVersion.ApprovedOn:yyyy-MM-dd}"
                }).ToList();
            FeePlansEmptyText.Visibility =
                _feePlanSnapshots.Count == 0
                    ? Visibility.Visible : Visibility.Collapsed;
            NoticesGrid.ItemsSource = _correctionNotices.Select(
                n => new NoticeRow
                {
                    NoticeId = n.Id,
                    NumberText = $"{n.NoticeNumber}\n" +
                        $"{n.NoticeDate:yyyy-MM-dd}",
                    ClaimText =
                        (unitLabel.TryGetValue(n.UnitId,
                            out var unit) ? unit : $"وحدة {n.UnitId}")
                        + $" / مطالبة {n.ClaimRowId}",
                    AmountsText = $"{Money(n.OriginalAmount)} ← " +
                        $"{Money(n.CorrectedAmount)} " +
                        $"(فرق {Money(n.Delta)})",
                    ReasonText = n.Reason +
                        (n.CancelReason == null
                            ? "" : $" — إلغاء: {n.CancelReason}"),
                    StatusText = n.Status switch
                    {
                        Plan4OwnersFeeCorrectionNoticeStatus.Issued
                            => "صادر",
                        Plan4OwnersFeeCorrectionNoticeStatus.Applied
                            => "مطبق",
                        _ => "ملغي"
                    }
                }).ToList();
            NoticesEmptyText.Visibility =
                _correctionNotices.Count == 0
                    ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string OwnershipRoleText(
            Plan4OwnersOwnershipRole role) => role switch
            {
                Plan4OwnersOwnershipRole.Owner => "مالك",
                Plan4OwnersOwnershipRole.CoOwner => "شريك ملكية",
                Plan4OwnersOwnershipRole.Tenant => "مستأجر",
                Plan4OwnersOwnershipRole.Usufructuary => "منتفع",
                Plan4OwnersOwnershipRole.Representative =>
                    "وكيل/ممثل",
                _ => role.ToString()
            };

        private static string FrequencyText(
            Plan4OwnersFeePlanFrequency frequency) =>
            frequency switch
            {
                Plan4OwnersFeePlanFrequency.Monthly => "شهري",
                Plan4OwnersFeePlanFrequency.Quarterly =>
                    "ربع سنوي",
                Plan4OwnersFeePlanFrequency.SemiAnnual =>
                    "نصف سنوي",
                Plan4OwnersFeePlanFrequency.Annual => "سنوي",
                _ => frequency.ToString()
            };

        private long RequirePlan4Association()
        {
            if (_snapshot == null || _demo
                || _plan4AssociationId == null)
                throw new OwnersUnionFundException(
                    "طبقة Plan4 غير محملة — الإجراء محجوب " +
                    "حتى تنجح على بيانات فعلية.");
            return _plan4AssociationId.Value;
        }

        private static DateOnly PickedDate(DatePicker picker,
            string label)
        {
            if (picker.SelectedDate == null)
                throw new OwnersUnionFundException(
                    $"{label} مطلوب.");
            return DateOnly.FromDateTime(picker.SelectedDate.Value);
        }

        private static decimal? ParseShare(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            string cleaned = text.Trim()
                .Replace("٫", ".").Replace(",", "");
            if (!decimal.TryParse(cleaned, NumberStyles.Number,
                    CultureInfo.InvariantCulture, out decimal share))
                throw new OwnersUnionFundException(
                    "نسبة الملكية رقم مثل 50 أو 33.3333.");
            return share;
        }

        private static decimal ParseSignedAmountAllowZero(string text,
            string label)
        {
            string cleaned = (text ?? "").Trim()
                .Replace("٫", ".").Replace(",", "");
            if (!decimal.TryParse(cleaned, NumberStyles.Number,
                    CultureInfo.InvariantCulture, out decimal amount))
                throw new OwnersUnionFundException(
                    $"{label} مبلغ موقّع مثل 1250.50 أو -300.");
            return amount;
        }

        private void AddPersonButton_Click(object sender,
            RoutedEventArgs e)
        {
            string name = PersonNameBox.Text.Trim();
            string phone = PersonPhoneBox.Text.Trim();
            _ = RunOperationalActionAsync("إضافة شخص",
                async () =>
            {
                long associationId = RequirePlan4Association();
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var person = await new
                    OwnersPeopleFundsFeePlanService(context)
                    .AddPersonAsync(associationId, name,
                        phone.Length == 0 ? null : phone);
                return $"أُضيف الشخص «{person.FullName}» " +
                       $"برقم {person.Id}.";
            });
        }

        private void RecordOwnershipButton_Click(object sender,
            RoutedEventArgs e)
        {
            _ = RunOperationalActionAsync("تسجيل علاقة ملكية",
                async () =>
            {
                long associationId = RequirePlan4Association();
                if (OwnershipUnitCombo.SelectedValue
                        is not long unitId
                    || OwnershipPersonCombo.SelectedValue
                        is not long personId)
                    throw new OwnersUnionFundException(
                        "اختر الوحدة والشخص أولًا.");
                var role = (Plan4OwnersOwnershipRole)
                    Math.Max(0, OwnershipRoleCombo.SelectedIndex);
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var ownership = await new
                    OwnersPeopleFundsFeePlanService(context)
                    .RecordOwnershipAsync(associationId, unitId,
                        personId, role,
                        ParseShare(OwnershipShareBox.Text),
                        PickedDate(OwnershipFromPicker,
                            "تاريخ بدء العلاقة"),
                        OwnershipDocTypeBox.Text,
                        OwnershipDocRefBox.Text);
                return $"سُجلت علاقة {OwnershipRoleText(role)} " +
                       $"من {ownership.FromDate:yyyy-MM-dd} " +
                       $"بسند {ownership.DocumentReference}.";
            });
        }

        private void TransferOwnershipButton_Click(object sender,
            RoutedEventArgs e)
        {
            _ = RunOperationalActionAsync("نقل ملكية موثق",
                async () =>
            {
                long associationId = RequirePlan4Association();
                if (OwnershipGrid.SelectedItem
                        is not OwnershipRow row)
                    throw new OwnersUnionFundException(
                        "حدّد صف الملكية القائمة في الجدول أولًا.");
                if (OwnershipPersonCombo.SelectedValue
                        is not long personId)
                    throw new OwnersUnionFundException(
                        "اختر المالك الجديد أولًا.");
                decimal share = ParseShare(
                    OwnershipShareBox.Text)
                    ?? throw new OwnersUnionFundException(
                        "نسبة ملكية المالك الجديد مطلوبة.");
                var current = _ownerships.FirstOrDefault(
                    o => o.Id == row.OwnershipId)
                    ?? throw new OwnersUnionFundException(
                        "صف الملكية المحدد غير محمل.");
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var next = await new
                    OwnersPeopleFundsFeePlanService(context)
                    .TransferOwnershipAsync(associationId,
                        current.UnitId, current.Id, personId,
                        PickedDate(TransferDatePicker,
                            "تاريخ نقل الملكية"),
                        share, OwnershipDocTypeBox.Text,
                        TransferDocRefBox.Text);
                return $"نُقلت الملكية من " +
                       $"{next.FromDate:yyyy-MM-dd} بسند " +
                       $"{next.DocumentReference}، وأُغلق " +
                       "صف المالك السابق قبل يوم النقل.";
            });
        }

        private void RecordOpeningButton_Click(object sender,
            RoutedEventArgs e)
        {
            var fund = SelectedFund(OpeningFundCombo);
            _ = RunOperationalActionAsync("افتتاحي بمحضر",
                async () =>
            {
                long associationId = RequirePlan4Association();
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var record = await new
                    OwnersPeopleFundsFeePlanService(context)
                    .RecordFundOpeningAsync(associationId,
                        (Plan4OwnersFundKind)fund,
                        ParseSignedAmountAllowZero(OpeningAmountBox.Text,
                            "مبلغ الافتتاحي"),
                        PickedDate(OpeningDatePicker,
                            "تاريخ الافتتاحي"),
                        MinutesRefBox.Text,
                        PickedDate(MinutesDatePicker,
                            "تاريخ المحضر"),
                        OpeningRecordedByBox.Text);
                return $"سُجل افتتاحي {fund.ArabicName()} " +
                       $"{Money(record.Amount)} بمحضر " +
                       $"{record.MinutesReference}.";
            });
        }

        private void LinkFundAccountButton_Click(object sender,
            RoutedEventArgs e)
        {
            var fund = SelectedFund(LinkFundCombo);
            bool primary = LinkPrimaryCheck.IsChecked == true;
            _ = RunOperationalActionAsync("ربط حساب بصندوق",
                async () =>
            {
                long associationId = RequirePlan4Association();
                if (LinkAccountCombo.SelectedValue
                        is not long accountId)
                    throw new OwnersUnionFundException(
                        "اختر الحساب البنكي/النقدي أولًا — " +
                        "إضافته من تبويب المطابقة والإقفال.");
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                await new OwnersPeopleFundsFeePlanService(context)
                    .LinkFundAccountAsync(associationId,
                        (Plan4OwnersFundKind)fund, accountId,
                        primary,
                        PickedDate(LinkFromPicker,
                            "تاريخ ربط الحساب"));
                return $"رُبط الحساب بصندوق {fund.ArabicName()}" +
                       (primary ? " حسابًا أساسيًا." : ".");
            });
        }

        private OwnersFeeComponentInput FeeComponentInput() =>
            new(FeeComponentTitleBox.Text.Trim(),
                (Plan4OwnersFundKind)SelectedFund(
                    FeePlanFundCombo),
                ParseAmount(FeeComponentAmountBox.Text,
                    "مبلغ مكوّن الرسوم"));

        private void CreateFeePlanButton_Click(object sender,
            RoutedEventArgs e)
        {
            var fund = SelectedFund(FeePlanFundCombo);
            _ = RunOperationalActionAsync("إنشاء خطة رسوم",
                async () =>
            {
                long associationId = RequirePlan4Association();
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var snapshot = await new
                    OwnersPeopleFundsFeePlanService(context)
                    .CreateFeePlanAsync(associationId,
                        FeePlanTitleBox.Text,
                        (Plan4OwnersFundKind)fund,
                        (Plan4OwnersFeePlanFrequency)Math.Max(0,
                            FeeFrequencyCombo.SelectedIndex),
                        (Plan4OwnersFeePlanBasis)Math.Max(0,
                            FeeBasisCombo.SelectedIndex),
                        new[] { FeeComponentInput() },
                        PickedDate(FeeEffectivePicker,
                            "تاريخ سريان الإصدار"),
                        FeeResolutionRefBox.Text, null,
                        FeeApprovedByBox.Text,
                        DateOnly.FromDateTime(DateTime.Today));
                return $"أُنشئت خطة «{snapshot.Plan.Title}» " +
                       $"بإصدارها الأول، إجمالي الفترة " +
                       $"{Money(snapshot.VersionTotal)}.";
            });
        }

        private void AddFeeVersionButton_Click(object sender,
            RoutedEventArgs e)
        {
            _ = RunOperationalActionAsync("إصدار خطة رسوم جديد",
                async () =>
            {
                RequirePlan4Association();
                if (FeePlansGrid.SelectedItem
                        is not FeePlanRow row)
                    throw new OwnersUnionFundException(
                        "حدّد خطة الرسوم في الجدول أولًا.");
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var snapshot = await new
                    OwnersPeopleFundsFeePlanService(context)
                    .AddFeePlanVersionAsync(row.FeePlanId,
                        new[] { FeeComponentInput() },
                        PickedDate(FeeEffectivePicker,
                            "تاريخ سريان الإصدار"),
                        FeeResolutionRefBox.Text, null,
                        FeeApprovedByBox.Text,
                        DateOnly.FromDateTime(DateTime.Today));
                return $"صدر إصدار " +
                       $"{snapshot.CurrentVersion?.VersionNumber} " +
                       $"لخطة «{snapshot.Plan.Title}» بإجمالي " +
                       $"{Money(snapshot.VersionTotal)}، " +
                       "وأُلغي سريان سابقه.";
            });
        }

        private void IssueCorrectionButton_Click(object sender,
            RoutedEventArgs e)
        {
            _ = RunOperationalActionAsync("إصدار إشعار تصحيح",
                async () =>
            {
                long associationId = RequirePlan4Association();
                if (!long.TryParse(
                        CorrectionClaimIdBox.Text.Trim(),
                        out long claimRowId))
                    throw new OwnersUnionFundException(
                        "رقم صف مطالبة Plan4 مطلوب.");
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var notice = await new
                    OwnersPeopleFundsFeePlanService(context)
                    .IssueFeeCorrectionNoticeAsync(associationId,
                        claimRowId,
                        ParseSignedAmountAllowZero(
                            CorrectionAmountBox.Text,
                            "المبلغ المصحَّح"),
                        CorrectionReasonBox.Text,
                        CorrectionIssuedByBox.Text,
                        DateOnly.FromDateTime(DateTime.Today));
                return $"صدر إشعار التصحيح " +
                       $"{notice.NoticeNumber}: " +
                       $"{Money(notice.OriginalAmount)} ← " +
                       $"{Money(notice.CorrectedAmount)} — " +
                       "التطبيق خطوة صريحة من الجدول.";
            });
        }

        private void ApplyCorrectionButton_Click(object sender,
            RoutedEventArgs e)
        {
            _ = RunOperationalActionAsync("تطبيق إشعار تصحيح",
                async () =>
            {
                RequirePlan4Association();
                if (NoticesGrid.SelectedItem is not NoticeRow row)
                    throw new OwnersUnionFundException(
                        "حدّد إشعار التصحيح في الجدول أولًا.");
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var notice = await new
                    OwnersPeopleFundsFeePlanService(context)
                    .ApplyFeeCorrectionNoticeAsync(row.NoticeId);
                return $"طُبق إشعار {notice.NoticeNumber} " +
                       $"بفرق {Money(notice.Delta)}.";
            });
        }

        private void CancelCorrectionButton_Click(object sender,
            RoutedEventArgs e)
        {
            _ = RunOperationalActionAsync("إلغاء إشعار تصحيح",
                async () =>
            {
                RequirePlan4Association();
                if (NoticesGrid.SelectedItem is not NoticeRow row)
                    throw new OwnersUnionFundException(
                        "حدّد إشعار التصحيح في الجدول أولًا.");
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var notice = await new
                    OwnersPeopleFundsFeePlanService(context)
                    .CancelFeeCorrectionNoticeAsync(row.NoticeId,
                        CorrectionReasonBox.Text);
                return $"أُلغي إشعار {notice.NoticeNumber} " +
                       "بالسبب المكتوب وبقي ظاهرًا.";
            });
        }

        // ---------- صفوف العرض ----------
        private sealed record AssetChoice(long Id, string Name);

        private sealed class AssetRow
        {
            public long AssetId { get; init; }
            public string AssetCode { get; init; } = "";
            public string AssetTitle { get; init; } = "";
            public string CategoryText { get; init; } = "";
            public string LocationText { get; init; } = "";
            public string AssetStatusText { get; init; } = "";
            public string LinkedPlansText { get; init; } = "";
        }

        private sealed record FundChoice(
            OwnersFundKind Kind, string Name);
        private sealed record UnitChoice(string UnitId, string Label);
        private sealed record Plan4UnitChoice(
            long Plan4UnitId, string Label);
        private sealed record ProxyChoice(
            long Id, string Label);
        private sealed record PersonChoice(
            long PersonId, string Label);
        private sealed record AccountChoice(
            long AccountId, string Label);

        private sealed class OwnershipRow
        {
            public long OwnershipId { get; init; }
            public string UnitText { get; init; } = "";
            public string PersonText { get; init; } = "";
            public string RoleText { get; init; } = "";
            public string ShareText { get; init; } = "";
            public string PeriodText { get; init; } = "";
            public string DocumentText { get; init; } = "";
        }

        private sealed class FundLinkRow
        {
            public string FundText { get; init; } = "";
            public string AccountText { get; init; } = "";
            public string PrimaryText { get; init; } = "";
            public string PeriodText { get; init; } = "";
        }

        private sealed class FeePlanRow
        {
            public long FeePlanId { get; init; }
            public string TitleText { get; init; } = "";
            public string FundText { get; init; } = "";
            public string VersionText { get; init; } = "";
            public string ComponentsText { get; init; } = "";
            public string TotalText { get; init; } = "";
            public string ResolutionText { get; init; } = "";
        }

        private sealed class NoticeRow
        {
            public long NoticeId { get; init; }
            public string NumberText { get; init; } = "";
            public string ClaimText { get; init; } = "";
            public string AmountsText { get; init; } = "";
            public string ReasonText { get; init; } = "";
            public string StatusText { get; init; } = "";
        }

        private sealed class FundRow
        {
            public string FundName { get; init; } = "";
            public string RestrictionText { get; init; } = "";
            public decimal OpeningBalance { get; init; }
            public decimal ReceiptsIn { get; init; }
            public decimal ReversalsOut { get; init; }
            public decimal TransfersIn { get; init; }
            public decimal TransfersOut { get; init; }
            public decimal ExpensesOut { get; init; }
            public decimal AdvanceRefundsOut { get; init; }
            public decimal Balance { get; init; }
        }

        private sealed class MovementRow
        {
            public DateTime Date { get; init; }
            public string KindText { get; init; } = "";
            public string Details { get; init; } = "";
            public decimal Amount { get; init; }
        }

        private sealed class PlanRow
        {
            public PreventiveMaintenancePlan Plan { get; init; } =
                null!;
            public string AssetName { get; init; } = "";
            public string TaskTitle { get; init; } = "";
            public string FrequencyText { get; init; } = "";
            public string PolicyText { get; init; } = "";
            public string LastCompletedText { get; init; } = "";
            public string NextDueText { get; init; } = "";
            public string StatusText { get; init; } = "";
            public string DaysText { get; init; } = "";
            public string EstimatedCostText { get; init; } = "";
            public string ResponsibleText { get; init; } = "";
            public string ChecklistText { get; init; } = "";
            public string IsActiveText { get; init; } = "";
        }

        private sealed class ReceiptRow
        {
            public OwnersReceiptSnapshot Receipt { get; init; } =
                null!;
            public string Number { get; init; } = "";
            public DateTime Date { get; init; }
            public string UnitText { get; init; } = "";
            public decimal Amount { get; init; }
            public string AllocationsText { get; init; } = "";
            public string AdvanceText { get; init; } = "";
            public string MethodText { get; init; } = "";
            public string StatusText { get; init; } = "";
        }

        private sealed class AgingRow
        {
            public string UnitText { get; init; } = "";
            public decimal NotYetDue { get; init; }
            public decimal Days1To30 { get; init; }
            public decimal Days31To60 { get; init; }
            public decimal Days61To90 { get; init; }
            public decimal Over90Days { get; init; }
            public decimal Total { get; init; }
            public decimal OverdueTotal { get; init; }
            public int OpenClaimCount { get; init; }
            public int OverdueClaimCount { get; init; }
            public string OldestDueText { get; init; } = "";
            public int MaxDaysOverdue { get; init; }
            public string StageText { get; init; } = "";
        }

        private sealed record VendorChoice(long Id, string Name);

        private sealed class InstallmentRow
        {
            public string Title { get; init; } = "";
            public string UnitText { get; init; } = "";
            public string TotalText { get; init; } = "";
            public string ScheduleText { get; init; } = "";
            public string DueToDateText { get; init; } = "";
            public string PaidText { get; init; } = "";
            public string BehindText { get; init; } = "";
            public string NextDueText { get; init; } = "";
            public string StatusText { get; init; } = "";
        }

        private sealed class BudgetRow
        {
            public string KindText { get; init; } = "";
            public string Category { get; init; } = "";
            public string FundText { get; init; } = "";
            public string PlannedText { get; init; } = "";
            public string ActualText { get; init; } = "";
            public string VarianceText { get; init; } = "";
            public string ConsumedText { get; init; } = "";
            public string StatusText { get; init; } = "";
        }

        private sealed class VendorInvoiceRow
        {
            public Plan4OwnersVendorInvoice Invoice { get; init; } =
                null!;
            public string Number { get; init; } = "";
            public string VendorText { get; init; } = "";
            public string Category { get; init; } = "";
            public string FundText { get; init; } = "";
            public string AmountText { get; init; } = "";
            public string DueText { get; init; } = "";
            public string StatusText { get; init; } = "";
            public string ApprovalText { get; init; } = "";
            public string PaymentText { get; init; } = "";
        }

        private sealed class BankLineRow
        {
            public Plan4OwnersBankStatementLine Line { get; init; } =
                null!;
            public string DateText { get; init; } = "";
            public string Description { get; init; } = "";
            public string AmountText { get; init; } = "";
            public string ReferenceText { get; init; } = "";
            public string StatusText { get; init; } = "";
        }

        private sealed class PeriodCloseRow
        {
            public string PeriodText { get; init; } = "";
            public string StatusText { get; init; } = "";
            public string ClosedText { get; init; } = "";
            public string SnapshotText { get; init; } = "";
            public string HashText { get; init; } = "";
            public string NoteText { get; init; } = "";
        }

        private sealed class MeetingRow
        {
            public int MeetingId { get; init; }
            public string Title { get; init; } = "";
            public string KindText { get; init; } = "";
            public int CallNumber { get; init; }
            public string ScheduledText { get; init; } = "";
            public string NoticeText { get; init; } = "";
            public string StatusText { get; init; } = "";
            public string AgendaText { get; init; } = "";
            public string IssuesText { get; init; } = "";
        }

        private sealed class ResolutionRow
        {
            public int ResolutionId { get; init; }
            public string NumberText { get; init; } = "";
            public string Title { get; init; } = "";
            public string Text { get; init; } = "";
            public string RuleText { get; init; } = "";
            public string TallyText { get; init; } = "";
            public string OutcomeText { get; init; } = "";
            public string StatusText { get; init; } = "";
        }

        private sealed class WorkOrderRow
        {
            public int Id { get; init; }
            public string Title { get; init; } = "";
            public string SourceText { get; init; } = "";
            public string PriorityText { get; init; } = "";
            public string StatusText { get; init; } = "";
            public string DueText { get; init; } = "";
            public string AssignedText { get; init; } = "";
            public string EstimatedText { get; init; } = "";
            public string ActualText { get; init; } = "";
            public string OverdueText { get; init; } = "";
        }
    }
}
