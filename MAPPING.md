# TRIPLE.A v1.2.06 — Source Map: Reports Structure + Supervision Percentage

Inspection date: 2026-12-09. Source: commit archive `113a3de` (full SHA
`113a3de01ddbe2007106ca1dcfbea67759d1e355`) downloaded from
`github.com/ahmedalhawy3/TripleA.2025` (the `v1.2.06` tag archive URL returned
404; the commit archive worked, 1,394,956 bytes). Extracted under `src/` next
to this file. **Inspection only — no app code was modified.**

## Version confirmation

- `src/version.json`: `"Version": "1.2.06"`, ReleaseDate 2026-12-08,
  ReleaseNotes: «إصلاح مشكلة إغلاق البرنامج عند فتح صفحة مصروفات المكتب -
  إعادة تصميم صفحة مصروفات المكتب لتطابق التصميم المطلوب».
- `SimpleAccountingAppNew.csproj`: `<Version>1.2.06</Version>`. ✅ Matches.

## Overall structure

- One WPF app project (`SimpleAccountingAppNew.csproj`, .NET, EF Core/SQLite)
  + one test project (`SimpleAccountingAppNew.Tests`) + a loose `Tests/`
  folder. 457 files total: 361 `.cs`, 76 `.xaml`; ≈47,900 lines of C#
  excluding `Migrations/` (75 migrations).
- Layout is mostly **flat**: most pages sit at the project root
  (ClientsPage, TreasuryPage, ContractsPage, ProfessionalContractsPage,
  HomePage…), with sub-folders `Models/`, `Services/`, `Views/`,
  `Converters/`, `Styles/`, `Settings/`, `Templates/`, `docs/`.
- **No MVVM anywhere** — zero ViewModel files in the tree. Every screen is
  XAML + code-behind, and the big windows carry all query/render/export logic
  in the code-behind.
- Navigation: `MainWindow` is a thin shell (23 lines); `HomePage` (962 lines)
  and `Views/SidebarControl` open each area as its own full-screen window
  (open-window/close-current pattern), not as in-frame page navigation.

---

## 1. REPORTS STRUCTURE

### 1.1 The four report surfaces

| # | Surface | Files | Size | What it shows |
|---|---------|-------|------|---------------|
| A | **AdvancedReportsWindow** («التقارير المتقدمة») | `Views/AdvancedReportsWindow.xaml(.cs)` | 1,809 lines code-behind | The main financial reports hub. 4 tabs: 📊 نظرة عامة (period summary), 💰 التحليل المالي (monthly analysis, profit %), 📈 الرسوم البيانية (OxyPlot charts), 👥 العملاء والموردين (top clients / top suppliers). Date-range driven. Print + exports: CSV, Excel (two separate implementations), «advanced» Excel, PDF — all hand-rolled inside the same code-behind. |
| B | **TreasuryReportsPage** | `Views/TreasuryReportsPage.xaml(.cs)` | 1,062 lines | Treasury dashboard: summary cards, recent transactions, balance history, weekly/monthly charts, plus 8 quick-report buttons that build plain-text reports printed via `ProfessionalReportPrinter`: كشف حساب الخزينة, حركة اليوم, الجرد, المصروفات الكبيرة, تقرير الإيرادات, تقرير المصروفات, تحليل الأداء, and تقرير مخصص (opens C). |
| C | **CustomReportWindow** («التقرير المخصص») | `Views/CustomReportWindow.xaml(.cs)` | 428 lines | Ad-hoc transaction report: filters = report type, from/to dates, account, category; grid + totals (income / expense / net / count); print + Excel export. |
| D | **SiteReportsWindow** + **SiteReportService** | `Views/SiteManagement/SiteReportsWindow.xaml(.cs)` (210 lines), `Services/SiteManagement/SiteReportService.cs` (960 lines) | — | Per-site-project reports: client report, project report, stages report, daily-logs report. The window hand-builds text reports in code-behind **and** delegates to `SiteReportService`, which generates the client report as PDF / Word / Excel (options: attachments, notes, daily logs, financial). |

Shared helper: `Services/ProfessionalReportPrinter.cs` (359 lines) — static
plain-text formatter/printer (`FormatProfessionalReport`,
`CreateTreasuryStatementReport`, `CreateInventoryReport`), used by the
treasury text reports.

### 1.2 Report-adjacent surfaces NOT under any reports umbrella

- `ClientsSummaryPage.xaml(.cs)` (432 lines) — client summary/report hybrid at root.
- `DashboardPage.xaml(.cs)` (486 lines) — dashboard with aggregates/charts.
- `Supplier Account Statement Page XAML.xaml(.cs)` (908 lines) — supplier
  account statement generator (note: file name contains spaces).
- `Supplier Payments Page XAML.xaml(.cs)` — supplier payments listing.
- `ExcelExporter.cs` (384 lines) — standalone exporter, used exactly once
  (`AccountsForm` → client statement to Excel).
- `PrintPreviewWindow` / `PreviewWindow` — a second, parallel print pipeline
  alongside `ProfessionalReportPrinter`.

### 1.3 How navigation reaches them (three disconnected doors)

- **AdvancedReportsWindow**: HomePage «Reports» button
  (`HomePage.xaml.cs:394`, role-gated: Admin/Manager/Accountant/Viewer) and
  SidebarControl (`Views/SidebarControl.xaml.cs:169`).
- **TreasuryReportsPage**: only from `TreasuryPage.xaml.cs:268`.
- **CustomReportWindow**: only from TreasuryReportsPage's «تقرير مخصص» button
  (`Views/TreasuryReportsPage.xaml.cs:583`) — two levels deep.
- **SiteReportsWindow**: only from `SiteManagementPage.xaml.cs:231` and
  `SiteProjectDetailsWindow.xaml.cs:231`.
- No cross-links between the four surfaces; there is no single «التقارير»
  home that lists them all.

### 1.4 Disorganization notes (evidence for the reorganization proposal)

1. **Three separate entry points, no umbrella.** A user looking for "reports"
   finds a different, unrelated window depending on which area they started in.
2. **Monolith code-behinds, no view models.** 1,809 + 1,062 lines in single
   files; queries, chart building, printing and 4 export formats are
   interleaved with UI event handlers.
3. **Overlapping content, duplicated implementations.** AdvancedReportsWindow
   (financial analysis) and TreasuryReportsPage both produce income/expense
   summaries and charts with separate code. AdvancedReportsWindow alone
   contains three Excel exporters (`ExportToExcel`, `ExportToExcelAdvanced`,
   plus `ExcelExporter`-style CSV) and its own PDF exporter.
4. **Duplicated site-report generation.** SiteReportsWindow builds reports as
   text in its code-behind while `SiteReportService` (960 lines) builds the
   same client report in three formats — two engines for one report.
5. **Inconsistent paradigms per area.** Advanced = tabbed dashboard with
   charts; Treasury = button grid of plain-text reports via a static printer;
   Site = combo-box + service-generated documents. Each has its own
   date-filter, print and export path.
6. **Parallel print pipelines**: `ProfessionalReportPrinter` (text),
   `PrintPreviewWindow`/`PreviewWindow`, and per-window PDF code.
7. **Arbitrary file placement/naming**: `TreasuryReportsPage` lives in
   `Views/` while `TreasuryPage` is at root; report-like pages
   (ClientsSummaryPage, supplier statement) are scattered at root; two files
   have spaces in their names.

---

## 2. SUPERVISION PERCENTAGE (نسبة الإشراف) — CURRENT STATE

### 2.1 Where the percentage lives today

The current (professional) contracts system:

- **Model**: `Models/ProfessionalSupervisionContract.cs` →
  table `ProfessionalSupervisionContracts` (DbSet in `AppDbContext.cs:49`).
  - `FeesType` — «نسبة مئوية» or «مبلغ ثابت».
  - `FeesPercentage` (decimal) — the supervision percentage.
  - `TotalFees` (decimal?, nullable) — total fee amount.
  - `FeeBasisDescription` (string, free text) — the basis the percentage
    applies to, e.g. «من تكلفة الأعمال». **No numeric works-value is stored.**
  - Also: 9 scope booleans, plot data, `PaymentMethod`, `PaymentSchedule`
    (free text), obligations, notes.
- **Entry**: `SupervisionContractForm.xaml(.cs)` (opened from
  ProfessionalContractsPage). When «نسبة مئوية» is selected, the percentage
  box is enabled and the **TotalFees box is disabled** with the placeholder
  text «يحدد المبلغ حسب أساس النسبة المتفق عليه»
  (`SupervisionContractForm.xaml.cs` FeesTypeComboBox_SelectionChanged).
  On save (`SaveButton_Click`), percentage contracts are stored with
  `FeesPercentage = <typed value>` and **`TotalFees = null`**. Fixed-fee
  contracts store the manually typed `TotalFees` and percentage 0.
- **Display**: `ProfessionalContractsPage.xaml.cs:81` renders percentage
  contracts literally as `"{FeesPercentage:N2}% (غير محسوبة)"` — **"not
  calculated"**. The percentage is otherwise used only inside the printed
  contract text (`ProfessionalContractsPage.xaml.cs:458` and `:840`).

**Conclusion: today the supervision percentage is 100% manual and inert.**
Nothing in the codebase ever multiplies it by anything: no earned-fee
accrual, no per-stage deduction, no transaction is ever generated from
`FeesPercentage`. There is not even a stored base amount to apply it to.

### 2.2 The link to site projects already exists

- `Models/SiteManagement/SiteProject.cs`: `SupervisionContractId` (int?) →
  `ProfessionalSupervisionContract` (added by migration
  `20261020144535_AddContractorAndSupervisionContractToSiteProject`), set in
  `CreateSiteProjectWindow`. `SiteProjectService` / `SiteReportService`
  already reference the contract.
- So a site project knows its supervision contract and its percentage —
  the two halves of the agreed feature exist but are never connected.

### 2.3 How site-project stages store progress today

- `Models/SiteManagement/SiteProjectStage.cs` (table `SiteProjectStages`):
  `ProgressPercentage` (decimal), **`Weight` (decimal)**, `Status`
  (لم تبدأ / قيد التنفيذ / متوقفة / مكتملة), planned/actual dates,
  `ParentStageId`/`SubStages` hierarchy, pauses (`SiteStagePause`).
  (Note: in this code version both fields are `decimal`; the older live-DB
  snapshot used TEXT — code is ahead of that snapshot.)
- `Weight` is typed by the user in `AddStageWindow` (default 10) or copied
  from `SiteWorkflowTemplateStage.DefaultWeight` when a project is created
  from a template (`SiteTemplateService.cs:97,122`).
- `Services/SiteManagement/SiteStageService.cs` (363 lines) is the single
  choke point for stage lifecycle:
  - `UpdateStageProgressAsync(stageId, progress)` — user types a progress
    value; service stores it, then calls `RecalculateProjectProgressAsync`.
  - `RecalculateProjectProgressAsync` — project progress =
    Σ(Weight × ProgressPercentage) / ΣWeight (fallback: simple average if
    total weight = 0); flips project status at 100%.
  - `CompleteStageAsync(stageId)` — requires progress already = 100; sets
    status مكتملة, `ActualEndDate`, audit log; completes the project when
    all stages are done.
  - `StartStageAsync`, `PauseStageAsync`, `ResumeStageAsync`,
    `ReopenStageAsync` (reverses a completion), delay/duration calculators.
  - Every mutation writes a `SiteAuditLog` row (old/new values) — an
    existing pattern an accrual hook can follow.
- **No financial hook exists**: grep for `Transaction`/`Fee` across
  `Services/SiteManagement/*.cs` returns zero hits. Stage completion/progress
  never touches money today.

### 2.4 The OTHER percentage mechanism (legacy contracts — do not confuse)

A separate, older system already does automatic percentage deduction, but on
contractor payments, not on supervision-by-stage:

- `Models/NewContract.cs` → `SupervisionContract` (FeeType:
  مبلغ مقطوع / نسبة مئوية / راتب شهري, `FeeAmount`) → `SupervisionItem`
  (`ExpectedCost`, `FeeType` Fixed/Percentage, per-item `FeePercentage`).
- `Services/ContractPaymentService.cs`: `ProcessPaymentAsync` computes
  `OfficeFeeAmount = amountPaid × item.FeePercentage / 100`
  (`CalculateOfficeFee`) and stores it on `ContractPayment`
  (`OfficeFeePercentage`, `OfficeFeeAmount`); `DeductFromClientAsync` then
  creates two `Transaction` rows (withdrawal to the recipient + office-fee
  income). `SupplierPayment.OfficeFeePercentage` mirrors the same idea.
- This proves the codebase already has a pattern for "percentage → amount →
  transaction", but it belongs to the legacy `NewContract` world and is not
  connected to `ProfessionalSupervisionContract` or to site stages.

### 2.5 What an automatic per-stage supervision deduction would need to hook into

Already present:
1. The percentage: `ProfessionalSupervisionContract.FeesPercentage`.
2. The project↔contract link: `SiteProject.SupervisionContractId`.
3. Per-stage progress + weights: `SiteProjectStage.ProgressPercentage/Weight`.
4. A single choke point for every progress change:
   `SiteStageService.UpdateStageProgressAsync` / `CompleteStageAsync` /
   `ReopenStageAsync`, with an audit-log pattern to imitate.

Missing (must be designed/added):
1. **A monetary base.** The contract stores no works value — only free-text
   `FeeBasisDescription`, and `TotalFees` is null for percentage contracts.
   Either a works-value field must be added (TotalFees := works × %) or the
   total supervision fee must be computed/stored another way before any
   per-stage split is possible.
2. **An accrual ledger.** No table records "supervision amount earned per
   stage". `ContractPayments` belongs to the legacy system. A new table (or a
   dedicated Transaction category) is needed to hold per-stage accrued
   amounts so progress edits/reopens don't double-count.
3. **The hook itself.** Inside `UpdateStageProgressAsync` (delta-based:
   Δearned = TotalFees × WeightShare × ΔProgress) and `CompleteStageAsync`,
   with reversal in `ReopenStageAsync`, generating the corresponding
   `Transaction`/accrual rows. Nothing of this exists today.
