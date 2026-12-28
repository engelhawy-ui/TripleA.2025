using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <summary>
    /// خطة 4 — مهمتا 57/58: جداول إضافية فقط لسياسة
    /// تحصيل وتقسيط وميزانية وموردين وعقود وفواتير
    /// وحساب بنكي وسطور كشف وإقفال شهري لاتحاد الملاك.
    /// لا تعديل ولا حذف لأي جدول قائم.
    /// </summary>
    public partial class AddOwnersUnionCollectionBudgetClose : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Plan4OwnersCollectionPolicies",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    GraceDays = table.Column<int>(type: "INTEGER", nullable: false),
                    FirstReminderDays = table.Column<int>(type: "INTEGER", nullable: false),
                    SecondReminderDays = table.Column<int>(type: "INTEGER", nullable: true),
                    EscalationDays = table.Column<int>(type: "INTEGER", nullable: true),
                    LegalReferralDays = table.Column<int>(type: "INTEGER", nullable: true),
                    LateFeePercent = table.Column<decimal>(type: "TEXT", precision: 9, scale: 4, nullable: true),
                    LateFeeCapAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersCollectionPolicies", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersCollectionPolicies_Days", "GraceDays >= 0 AND FirstReminderDays >= GraceDays AND (SecondReminderDays IS NULL OR SecondReminderDays >= FirstReminderDays) AND (EscalationDays IS NULL OR (SecondReminderDays IS NOT NULL AND EscalationDays >= SecondReminderDays)) AND (LegalReferralDays IS NULL OR (EscalationDays IS NOT NULL AND LegalReferralDays >= EscalationDays))");
                    table.CheckConstraint("CK_Plan4OwnersCollectionPolicies_LateFee", "(LateFeePercent IS NULL OR (CAST(LateFeePercent AS NUMERIC) >= 0 AND CAST(LateFeePercent AS NUMERIC) <= 100)) AND (LateFeeCapAmount IS NULL OR CAST(LateFeeCapAmount AS NUMERIC) >= 0)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersInstallmentPlans",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    UnitId = table.Column<long>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    TotalAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    InstallmentCount = table.Column<int>(type: "INTEGER", nullable: false),
                    FirstDueDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    IntervalMonths = table.Column<int>(type: "INTEGER", nullable: false),
                    GraceDays = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    CancelReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersInstallmentPlans", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersInstallmentPlans_Amounts", "CAST(TotalAmount AS NUMERIC) > 0 AND InstallmentCount >= 1 AND IntervalMonths >= 1 AND GraceDays >= 0");
                    table.CheckConstraint("CK_Plan4OwnersInstallmentPlans_CancelReason", "Status <> 2 OR CancelReason IS NOT NULL");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersBudgets",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    Year = table.Column<int>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    ApprovedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ApprovedOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    ResolutionReference = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersBudgets", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersBudgets_Approval", "Status = 0 OR (ApprovedBy IS NOT NULL AND ApprovedOn IS NOT NULL)");
                    table.CheckConstraint("CK_Plan4OwnersBudgets_Year", "Year >= 2000 AND Year <= 2100");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersBudgetLines",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    BudgetId = table.Column<long>(type: "INTEGER", nullable: false),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    FundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    PlannedAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersBudgetLines", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersBudgetLines_Planned", "CAST(PlannedAmount AS NUMERIC) >= 0");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersVendors",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Phone = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    TaxId = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersVendors", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersVendorContracts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    VendorId = table.Column<long>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    FundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    TotalAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    Reference = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersVendorContracts", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersVendorContracts_Amount", "CAST(TotalAmount AS NUMERIC) > 0 AND (EndDate IS NULL OR EndDate >= StartDate)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersVendorInvoices",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    VendorId = table.Column<long>(type: "INTEGER", nullable: false),
                    ContractId = table.Column<long>(type: "INTEGER", nullable: true),
                    InvoiceNumber = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    FundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    InvoiceDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    RecordedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ApprovedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ApprovedOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    PaidOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    PaymentReference = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    RejectReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersVendorInvoices", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersVendorInvoices_Amount", "CAST(Amount AS NUMERIC) > 0");
                    table.CheckConstraint("CK_Plan4OwnersVendorInvoices_Lifecycle", "(Status = 0 AND ApprovedBy IS NULL AND PaidOn IS NULL) OR (Status = 1 AND ApprovedBy IS NOT NULL AND ApprovedOn IS NOT NULL AND PaidOn IS NULL) OR (Status = 2 AND ApprovedBy IS NOT NULL AND ApprovedOn IS NOT NULL AND PaidOn IS NOT NULL) OR (Status = 3 AND RejectReason IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersBankAccounts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    BankName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    AccountReference = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    FundKind = table.Column<int>(type: "INTEGER", nullable: false),
                    OpeningBalance = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    OpeningDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersBankAccounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersBankStatementLines",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    BankAccountId = table.Column<long>(type: "INTEGER", nullable: false),
                    LineDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    Reference = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    MatchedKind = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    MatchedReference = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    MatchNote = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersBankStatementLines", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersBankStatementLines_Amount", "CAST(Amount AS NUMERIC) <> 0");
                    table.CheckConstraint("CK_Plan4OwnersBankStatementLines_Match", "Status <> 1 OR MatchedReference IS NOT NULL");
                });

            migrationBuilder.CreateTable(
                name: "Plan4OwnersPeriodCloses",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AssociationId = table.Column<long>(type: "INTEGER", nullable: false),
                    Year = table.Column<int>(type: "INTEGER", nullable: false),
                    Month = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    ClosedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ClosedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ReopenedBy = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ReopenReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    ReopenedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    OverrideReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    SnapshotText = table.Column<string>(type: "TEXT", nullable: true),
                    SnapshotHash = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    TotalCharged = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    TotalCollected = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    TotalExpenses = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    FundBalance = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    TotalArrears = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan4OwnersPeriodCloses", x => x.Id);
                    table.CheckConstraint("CK_Plan4OwnersPeriodCloses_Lifecycle", "(Status = 0 AND ClosedAtUtc IS NOT NULL) OR (Status = 1 AND ReopenedAtUtc IS NOT NULL AND ReopenReason IS NOT NULL)");
                    table.CheckConstraint("CK_Plan4OwnersPeriodCloses_Period", "Year >= 2000 AND Year <= 2100 AND Month >= 1 AND Month <= 12");
                });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersCollectionPolicies_Association_From",
                table: "Plan4OwnersCollectionPolicies",
                columns: new[] { "AssociationId", "EffectiveFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersInstallmentPlans_Association_Unit",
                table: "Plan4OwnersInstallmentPlans",
                columns: new[] { "AssociationId", "UnitId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersBudgets_Association_Year",
                table: "Plan4OwnersBudgets",
                columns: new[] { "AssociationId", "Year" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersBudgetLines_Association_Category",
                table: "Plan4OwnersBudgetLines",
                columns: new[] { "AssociationId", "Category" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersBudgetLines_Budget_Kind_Category_Fund",
                table: "Plan4OwnersBudgetLines",
                columns: new[] { "BudgetId", "Kind", "Category", "FundKind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersVendors_Association_Name",
                table: "Plan4OwnersVendors",
                columns: new[] { "AssociationId", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersVendorContracts_Association_Vendor",
                table: "Plan4OwnersVendorContracts",
                columns: new[] { "AssociationId", "VendorId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersVendorInvoices_Association_Status_Due",
                table: "Plan4OwnersVendorInvoices",
                columns: new[] { "AssociationId", "Status", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersVendorInvoices_Contract",
                table: "Plan4OwnersVendorInvoices",
                column: "ContractId");

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersVendorInvoices_Association_Vendor_Number",
                table: "Plan4OwnersVendorInvoices",
                columns: new[] { "AssociationId", "VendorId", "InvoiceNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersBankAccounts_Association_Active",
                table: "Plan4OwnersBankAccounts",
                columns: new[] { "AssociationId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersBankStatementLines_Account_Date",
                table: "Plan4OwnersBankStatementLines",
                columns: new[] { "BankAccountId", "LineDate", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Plan4OwnersBankStatementLines_Association_Status",
                table: "Plan4OwnersBankStatementLines",
                columns: new[] { "AssociationId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Plan4OwnersPeriodCloses_Association_Year_Month",
                table: "Plan4OwnersPeriodCloses",
                columns: new[] { "AssociationId", "Year", "Month" },
                unique: true);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Plan4OwnersPeriodCloses");

            migrationBuilder.DropTable(
                name: "Plan4OwnersBankStatementLines");

            migrationBuilder.DropTable(
                name: "Plan4OwnersBankAccounts");

            migrationBuilder.DropTable(
                name: "Plan4OwnersVendorInvoices");

            migrationBuilder.DropTable(
                name: "Plan4OwnersVendorContracts");

            migrationBuilder.DropTable(
                name: "Plan4OwnersVendors");

            migrationBuilder.DropTable(
                name: "Plan4OwnersBudgetLines");

            migrationBuilder.DropTable(
                name: "Plan4OwnersBudgets");

            migrationBuilder.DropTable(
                name: "Plan4OwnersInstallmentPlans");

            migrationBuilder.DropTable(
                name: "Plan4OwnersCollectionPolicies");

        }
    }
}
