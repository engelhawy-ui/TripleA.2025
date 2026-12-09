# TRIPLE.A v1.2.06 — Full-Program Audit (تدقيق شامل قبل أي إصلاح)

Audit date: 2026-12-09. Source: `src/` (commit `113a3de`, same tree as
`MAPPING.md` / `IMPLEMENTATION-PLAN.md`). **Read-only audit — no app code was
modified.** Method: full file inventory + scripted extraction of every
code-behind's DbContext/DbSet/service/navigation/print usage, then manual
verification of every load-bearing claim in the code itself.

## Totals

- **457 files**: 361 `.cs`, **76 `.xaml`** (75 migrations confirmed in
  `Migrations/`, non-Designer count = 75 — matches MAPPING.md).
- **74 UI surfaces** (76 XAML minus `App.xaml` and `Styles/CommonStyles.xaml`):
  windows, pages, user controls, dialogs. All 74 inventoried in §1.
- **Print/export pipelines: 7 distinct printer-bound paths + 5 document
  generators** (§2). No two report areas share the same path end-to-end.
- **45 DbSets** in `AppDbContext` (§5.1).
- **Dead/unreachable: 6 UI surfaces + 5 services + 1 context method** (§1.3).

---

## 1. PAGE INVENTORY

Conventions: «Entry» = who instantiates the surface. «R/W» = main tables
read/written (via `new AppDbContext()` per-action in most pages, or
`DbContextManager` in the pages marked †). Line counts are code-behind `.cs`.

### 1.1 Shell, auth, home

| Surface | Lines | Entry | Purpose / R-W | Services |
|---|---|---|---|---|
| `MainWindow` | 24 | App startup (default window) | Thin shell only (23–24 lines, as MAPPING said) | — |
| `LoginPage` | 375 | App.OnStartup end (`App.xaml.cs` ~:659) | Auth vs `Users`; remember-me in Registry (DPAPI, `LoginPage.xaml.cs:275,341`); counts unread `Notifications` and alerts after login (:179) | PasswordHasher (via Users check) |
| `ForceChangePasswordWindow` | 65 | LoginPage (when seeded default password still in use) | Forces password change | — |
| `FirstRunSetupWindow` | 169 | App.OnStartup, new installs only | Choose cloud-connect vs new DB | GoogleDriveSyncService |
| `HomePage` (+ `HomePage_Settings.cs` partial) | 963 | After login | **The real hub**: stats (Clients/Transactions/PurchaseInvoices counts), **notifications badge + unread count + notifications pie chart + summary list** (`HomePage.xaml.cs:172-256`), sync status + merge-conflict indicator (:723-834), opens 23 other surfaces | GoogleDriveSyncService, UpdateService |
| `Views/SidebarControl` | 209 | Embedded in XAML of most root pages | Second navigation hub; opens 14 surfaces (incl. `ProfessionalContractsWindow`, `TreasuryWindow` shells) | — |
| `AboutWindow` | 70 | HomePage | Version/about display | — |
| `UpdateProgressWindow` | 64 | HomePage:481, SettingsPage:411 | Update download progress | UpdateService (caller-side) |
| `ToastNotificationWindow` | 65 | NotificationSchedulerService only (:143,:164) | Toast popup for reminders/new notifications | — |

### 1.2 Clients & client accounts

| Surface | Lines | Entry | Purpose / R-W | Notes |
|---|---|---|---|---|
| `ClientsPage` | 943 | HomePage, Sidebar | Client CRUD (9 contexts); R/W `Clients`, reads `Engineers`; «print files» button actually navigates to ExcelFilesPage (:728) | Uses ValidationHelper (:483) — its only caller |
| `AccountsForm` † | 751 | HomePage, Sidebar | Per-client account statement: R/W `Clients`, `Transactions`, `TreasuryTransactions`, `TreasuryAccounts`, `Employees` | Print = PrintVisual (§2 P4); Excel via `ExcelExporter` (:561); own iTextSharp usings |
| `ClientsSummaryPage` † | 433 | HomePage, Sidebar | All-clients balances summary (computes balances by GroupBy+Sum over `Transactions`, :76) | Print = PrintVisual; duplicates Dashboard/HomePage aggregates |
| `ExcelFilesPage` | 959 | ClientsPage only | Client's Excel file folder browser (file-system, reads `ClientModelConfigurations`, `LicenseCostItems` for templates) | Opens `PreviewWindow`; prints Word via shell verb (§2 P6) |
| `PreviewWindow` | 237 | ExcelFilesPage:97,166 | Preview of an Excel file's content | Prints via **Excel COM Interop** `workbook.PrintOut()` (:148-153) — requires Excel installed |

### 1.3 Treasury

| Surface | Lines | Entry | Purpose / R-W |
|---|---|---|---|
| `TreasuryWindow` | 15 | HomePage:365, Sidebar:119 | 16-line shell hosting `TreasuryPage` |
| `TreasuryPage` | 298 | TreasuryWindow | Treasury accounts + movements; R/W `TreasuryTransactions` (direct add :202); subscribes to `TreasuryEvents.TransactionUpdated` (:109); opens the three Direct* windows and TreasuryReportsPage (:268) |
| `DirectDepositWindow` | 215 | TreasuryPage, TreasuryReportsPage | Adds deposit → `TreasuryTransactions` (+ mirror `Transactions` pattern via events) |
| `DirectWithdrawalWindow` | 245 | TreasuryPage (`new()` target-typed, :250) | Withdrawal → `TreasuryTransactions` |
| `DirectTransferWindow` | 306 | TreasuryPage (:256) | Transfer between accounts → `TreasuryTransactions`, reads `Employees` |
| `EmployeeCommitmentWindow` | 92 | TreasuryPage (:274) | Employee commitment (Type 5) → reads/writes via `Employees` + treasury |
| `TreasuryHistoryWindow` | 362 | TreasuryReportsPage only | Full treasury movement history + ClosedXML Excel export (:298) |
| `EditTransactionWindow` | 163 | AccountsForm | Edit one `Transaction` (DTO-style, no own context) |

### 1.4 Contracts — TWO parallel worlds (legacy + professional)

| Surface | Lines | Entry | Purpose / R-W |
|---|---|---|---|
| `ProfessionalContractsPage` (UserControl) | 1,151 | HomePage:372 (hosted in HomePage content), `ProfessionalContractsWindow` | Professional supervision + license contracts: R/W `ProfessionalSupervisionContracts`, `ProfessionalLicenseContracts`; opens both contract forms; **prints contracts via PrintPreviewWindow** (:342,:714) |
| `ProfessionalContractsWindow` | 19 | Sidebar:65 | Shell hosting ProfessionalContractsPage(null) |
| `SupervisionContractForm` † | 448 | ProfessionalContractsPage | Supervision contract create/edit (MAPPING §2.1) |
| `LicenseContractForm` † | 507 | ProfessionalContractsPage | License contract create/edit; R/W `ProfessionalLicenseContracts`, `Clients`, `Engineers` |
| `ContractsPage` | 386 | **NOBODY — dead** (§1.9) | Legacy contracts page (NewContracts) with own FlowDocument print |
| `NewContractPage` | 148 | **NOBODY — dead** | Legacy contract creation; `PrintContractButton_Click` is an **empty stub** (:141) |
| `ViewContractsPage` † | 378 | Only ContractsPage:362 → **transitively dead** | Legacy contract viewer + direct FlowDocument print |
| `Views/Contracts/LandLicenseDetailsView` | 13 | Only inside NewContractPage.xaml:62 → **dead** | Template detail view |
| `Views/Contracts/SupervisionDetailsView` | 20 | Only inside NewContractPage.xaml:66 → **dead** | Template detail view |
| `Views/ContractTypeTemplateSelector` (cs only) | — | Only NewContractPage.xaml:69 → **dead** | DataTemplateSelector |

### 1.5 Suppliers & purchases

| Surface | Lines | Entry | Purpose / R-W |
|---|---|---|---|
| `SuppliersPage` † | 244 | HomePage, Sidebar | Supplier/contractor CRUD on `SuppliersOrContractors` |
| `Supplier Payments Page XAML` | 752 | HomePage, Sidebar | Supplier payments: R/W `SupplierPayments`, `TreasuryTransactions`, `Transactions`; prints via ProfessionalReportPrinter (:700-706) |
| `Supplier Account Statement Page XAML` | 909 | HomePage, Sidebar | Supplier statement; **print = generate HTML → open in default browser** (:563-595); reads `SuppliersOrContractors`, `Clients` |
| `PurchaseInvoicesPage` | 895 | HomePage, Sidebar | Purchase invoices CRUD: R/W `PurchaseInvoices(+Items)`, `SuppliersOrContractors`, and writes `Transactions`/`TreasuryTransactions` |

### 1.6 Office, employees, todos, AI, AutoCAD

| Surface | Lines | Entry | Purpose / R-W |
|---|---|---|---|
| `OfficeAccountsForm` | 1,109 | HomePage, Sidebar | Office expenses: sole writer of `OfficeExpenses`; **inline add/edit in its own form** (:301-318; on edit it deletes + recreates the mirror `TreasuryTransaction`, :373-377); R/W `OfficeExpenses`, `TreasuryTransactions`, `TreasuryAccounts`, `Employees`; **own QuestPDF PDF export** (:754-813) |
| `EditOfficeExpenseWindow` | 99 | **NOBODY — dead** | Superseded by OfficeAccountsForm's inline edit |
| `EmployeesPage` | 568 | HomePage, Sidebar | Employees + files: R/W `Employees`, `EmployeeFiles` |
| `TodoPage` | 438 | HomePage | Tasks (`TodoItems` via TodoService); **creates `Notification` rows directly** for reminders (:232-258) |
| `AIChatPage` | 1,578 | HomePage | Gemini chat: read path via GeminiAIService.RunQueryAsync; **write path** `ExecuteDatabaseChangeAsync` → confirmation dialog → `GeminiAIService.ExecuteNonQueryAsync` (:553-583); exports results to Excel via ClosedXML (:1232); opens AISettingsWindow (:533) |
| `Views/Settings/AISettingsWindow` | 210 | AIChatPage:533 (fully-qualified name) | Gemini API key/model settings |
| `AutoCADImportPage` | 872 | HomePage | DXF/AutoCAD import + quantity takeoff: AutoCADImportService, DXFImportService, QuantityTakeoffService, CalculationService; writes `QuantityTakeoffs` family |
| `DashboardPage` † | 487 | HomePage | Aggregate dashboard (Clients, PurchaseInvoices, TreasuryTransactions charts) — **overlaps HomePage stats and ClientsSummaryPage** |

### 1.7 Site management (`Views/SiteManagement/`)

| Surface | Lines | Entry | Purpose / Services |
|---|---|---|---|
| `SiteManagementPage` | 266 | HomePage | Project list; SiteProjectService |
| `CreateSiteProjectWindow` | 360 | SiteManagementPage | Creates project (+ template stages, sets `SupervisionContractId`); SiteProjectService, SiteTemplateService |
| `SiteProjectDetailsWindow` | 314 | SiteManagementPage | Project hub: stages/logs/attachments/notes; SiteStageService, SiteProjectService, SiteDailyLogService, SiteAttachmentService; its «Print report» button just opens SiteReportsWindow (:228-235) |
| `AddStageWindow` | 83 | SiteProjectDetailsWindow | Stage add (Weight etc.); SiteStageService |
| `AddDailyLogWindow` | 89 | SiteProjectDetailsWindow | SiteDailyLogService |
| `AddAttachmentWindow` | 112 | SiteProjectDetailsWindow | SiteAttachmentService |
| `AddNoteWindow` | 85 | SiteProjectDetailsWindow | Writes `SiteNotes` directly |
| `SiteTemplatesWindow` | 85 | SiteManagementPage | Template list; SiteTemplateService |
| `CreateTemplateWindow` | 91 | SiteTemplatesWindow | SiteTemplateService |
| `EditTemplateWindow` | 203 | SiteTemplatesWindow | Opens AddTemplateStageWindow |
| `AddTemplateStageWindow` | 71 | EditTemplateWindow | Template stage edit |
| `SiteReportsWindow` | 211 | SiteManagementPage:231, SiteProjectDetailsWindow:231 | §3.3 — client report via SiteReportService (PDF/Word/Excel); project/stages/logs reports as in-window text built in code-behind (:176-202) |

### 1.8 Workflow (`Views/Workflow/`)

| Surface | Lines | Entry | Purpose / Services |
|---|---|---|---|
| `WorkflowDashboard` | 343 | HomePage:377, Sidebar:74 | Workflow list/dashboard; WorkflowService, WorkflowProgressService |
| `CreateWorkflowWindow` | 141 | WorkflowDashboard | WorkflowService |
| `WorkflowDetailsWindow` | 973 | WorkflowDashboard | Stages/steps/movements; WorkflowService, WorkflowProgressService, WorkflowMovementService; opens MovementRecordDialog, StageEditDialog |
| `MovementRecordDialog` | 101 | WorkflowDetailsWindow | WorkflowMovementService |
| `StageEditDialog` | 48 | WorkflowDetailsWindow | Stage edit DTO dialog |
| `StatusSelectionDialog` (cs only, no XAML) | — | **NOBODY — dead** | Status picker, never referenced |

### 1.9 Settings, admin, backup, reports windows

| Surface | Lines | Entry | Purpose |
|---|---|---|---|
| `SettingsPage` | 489 | HomePage | Main settings (company info, paths, updates); opens the three Manage* pages; UpdateService |
| `Settings/SettingsWindow` | 137 | HomePage_Settings.cs:14 | **Second settings window** (partial-class handler on HomePage) — overlaps SettingsPage |
| `ManageEngineersPage` † | 300 | SettingsPage | Engineers CRUD |
| `ManageClientModelsPage` † | 375 | SettingsPage | Client model configurations CRUD |
| `ManageLicenseCostsPage` † | 291 | SettingsPage | License cost items CRUD |
| `UserManagementPage` † | 340 | HomePage, Sidebar | Users/roles CRUD on `Users` |
| `Views/BackupRestoreWindow` | 941 | HomePage:417, Sidebar:179 | Backup/restore + **legacy CloudSyncService** (its only consumer, :19,47) + BackupService |
| `Views/MergeConflictsWindow` | 418 | HomePage:820 | Resolves `_MergeConflicts` rows with **raw SQL** (ExecuteNonQuery ×5, :224-307) against the live DB path passed in |
| `NotificationsWindow` | 22 | HomePage:532,537 (two duplicate buttons) | Shell: `MainFrame.Content = new NotificationsPage()` |
| `NotificationsPage` | 540 | NotificationsWindow only | §4 |
| Report windows | — | — | `Views/AdvancedReportsWindow` (1,810), `Views/TreasuryReportsPage` (1,063), `Views/CustomReportWindow` (429) — §3 |

### 1.10 Dead / unreachable inventory (verified by whole-tree reference search)

| Item | Evidence |
|---|---|
| `ContractsPage` | Never instantiated; HomePage hosts ProfessionalContractsPage instead (HomePage.xaml.cs:372) |
| `NewContractPage` | Zero references anywhere; its print handler is an empty stub |
| `ViewContractsPage` | Only caller is dead ContractsPage:362 |
| `LandLicenseDetailsView`, `SupervisionDetailsView`, `ContractTypeTemplateSelector` | Used only inside dead NewContractPage.xaml:62,66,69 |
| `EditOfficeExpenseWindow` | Zero references; OfficeAccountsForm edits inline |
| `StatusSelectionDialog` | Zero references |
| Services with **zero callers**: `BackupSchedulerService` (App runs its own timer, App.xaml.cs ~:642), `LoggingService` (real logger is `App.LogException`), `AdvancedSearchService`, `ClientSearchService`, `CompanyInfoService` | Whole-tree grep |
| `AppDbContext.SeedSampleDataAsync` (:682) | Never called; contains sample clients/transactions guarded by `Any()` |
| Root `SettingsManager.cs` vs `Settings/SettingsManager.cs` | Two same-named classes in different namespaces; startup uses the `Settings.` one fully-qualified (App.xaml.cs) — the root one's live usage could not be confirmed by grep (name collision) |

### 1.11 Duplicated functionality across live pages

- **Aggregates**: HomePage stats, DashboardPage, and ClientsSummaryPage each
  compute client/transaction/invoice totals independently.
- **Treasury balance math** is re-implemented in TreasuryPage,
  TreasuryReportsPage, TreasuryHistoryWindow, AdvancedReportsWindow, and the
  Gemini prompt rules (GeminiAIService.cs:36-41) — five copies of
  «sum(To) − sum(From)».
- **Two settings UIs** (SettingsPage vs Settings/SettingsWindow) and **two
  sync services** (§5.3) and **two contract worlds** (§1.4).

---

## 2. PRINTING — END-TO-END MAP

### 2.1 The seven printer-bound paths

| # | Pipeline | Mechanism | Used by |
|---|---|---|---|
| P1 | `Services/ProfessionalReportPrinter.cs` (359 lines) | Static: formats plain-text report → `PrintDialog.PrintDocument` with a text paginator | TreasuryReportsPage (statement :650, inventory :781, generic :903), CustomReportWindow (:245-248), Supplier Payments Page (:700-706) |
| P2 | Hand-built `FlowDocument` → direct `PrintDialog.PrintDocument` | **Three separate implementations**: AdvancedReportsWindow (`CreatePrintDocument` :764, print :738-753), TreasuryReportsPage private `PrintReport` (:790-…), ViewContractsPage + ContractsPage (dead) | Advanced reports print; treasury «حركة اليوم» (:707) and «تقرير المصروفات» (:953); legacy contracts |
| P3 | `PrintPreviewWindow` (49+45 lines) | Hosts a FlowDocument in a viewer, its own Print button → PrintDialog | ProfessionalContractsPage only: supervision contract (:342) and license contract (:714) — the **only** contract-printing path |
| P4 | `PrintDialog.PrintVisual` on a XAML grid | WYSIWYG visual snapshot — no pagination control | AccountsForm (`PrintButton_Click` :474), ClientsSummaryPage |
| P5 | HTML → default browser | Generates an HTML file with `@media print` CSS and opens it in the browser; user prints from there | Supplier Account Statement Page (:563-595) — the only HTML path |
| P6 | COM Interop / shell verbs | Excel Interop `workbook.PrintOut()` (PreviewWindow :148-153); Word via `ProcessStartInfo.Verb="print"` (ExcelFilesPage :721-730) | Excel file preview/print; Word file print — **both depend on Office being installed / file associations** |
| P7 | `SiteReportsWindow` text display | Project/stages/daily-log reports are built as text in the window's code-behind (:176-202) — **no print call at all**; only the client report leaves as a generated file (P8) | SiteReportsWindow |

### 2.2 The five document generators (files, not printer)

| Generator | Library | Used by |
|---|---|---|
| `SiteReportService` (960 lines): client report PDF / Word / Excel | **QuestPDF** (PDF, :123), **DocumentFormat.OpenXml** (Word, :237), **ClosedXML** (Excel, :442) | SiteReportsWindow |
| AdvancedReportsWindow internal exporters | **iTextSharp** PDF (`ExportToPDF` :1264, doc at :1120), **ClosedXML** Excel ×2 (`ExportToExcel` :1065, `ExportToExcelAdvanced` :1385), CSV (:1021) | AdvancedReportsWindow only |
| AccountsForm exporters | `ExcelExporter.cs` (ClosedXML, 384 lines) for Excel (:561) + **iTextSharp** usings for its own PDF path | AccountsForm only (`ExcelExporter`'s single call site in the whole app) |
| OfficeAccountsForm PDF export | **QuestPDF** (:754-813) | Office accounts only |
| Ad-hoc ClosedXML exports | TreasuryHistoryWindow (:298), AIChatPage results export (:1232) | Each hand-rolled separately |

**Library census**: four different Excel writers in play (ClosedXML,
NPOI — referenced in csproj, Interop.Excel, plus CSV), three PDF engines
(iTextSharp, QuestPDF, FlowDocument-to-printer), one Word engine (OpenXml).
`Microsoft.Office.Interop.Excel` is a hard dependency of PreviewWindow.

### 2.3 Inconsistencies & defects (printing)

1. **TreasuryReportsPage uses two pipelines on the same screen**: statement
   and inventory go through P1 (ProfessionalReportPrinter), while «حركة
   اليوم» and «تقرير المصروفات» go through its own private P2 FlowDocument
   printer (:790). Same window, two paginators, two looks.
2. **The same client statement prints three different ways** depending on
   where you stand: AccountsForm P4 (visual snapshot) vs ClientsSummaryPage
   P4 vs SiteReportService P8 (QuestPDF file, different data scope).
3. **Contracts print only via P3**; the legacy contract pages' print code
   (ContractsPage P2, ViewContractsPage P2) is unreachable with the pages.
   NewContractPage's print button does literally nothing (`{ }`, :141).
4. **P4 PrintVisual** prints the on-screen grid: column widths/RTL rendering
   are whatever the screen shows; long statements clip — no paginator.
5. **P5 supplier statement** leaves the app entirely (browser tab + temp
   HTML file); its output cannot be reproduced from inside the app.
6. **P6 depends on desktop Office**: on a machine without Excel,
   PreviewWindow's print fails; Word print depends on the `.docx` shell
   association.
7. **Site project/stages/logs reports (P7) cannot be printed at all** —
   text in a window only; the user must copy/paste or use the client-report
   file path.
8. AdvancedReportsWindow's print document (`CreatePrintDocument`) rebuilds
   a *separate* FlowDocument from current tab state — what prints is not
   what the PDF/Excel exporters produce from the same screen (three
   renderings of one dataset in one window).

---

## 3. REPORTS — VERIFICATION OF MAPPING.md §1 + ADDITIONS

### 3.1 Verified as stated in MAPPING.md

- AdvancedReportsWindow: 4 tabs, in-code-behind print + CSV + two Excel
  implementations + iTextSharp PDF — confirmed (methods at :738 print,
  :1021 CSV, :1065 Excel, :1264 PDF, :1385 ExcelAdvanced). Entry points
  HomePage + Sidebar confirmed; role gate is in HomePage's handler.
- TreasuryReportsPage: 8 quick-report buttons confirmed
  (handlers :544-583); CustomReportWindow reachable only from it (:583)
  confirmed.
- SiteReportsWindow dual engine confirmed: client report delegates to
  SiteReportService (Word :110 / Excel :123 / PDF :136), the other three
  reports are hand-built text in the window (:176-202).
- ProfessionalReportPrinter is a static text pipeline used by exactly the
  three consumers listed in §2 P1.

### 3.2 What MAPPING.md missed

1. **TreasuryReportsPage's second, private print pipeline** (P2, :790) —
   MAPPING described the page as printing «via ProfessionalReportPrinter»;
   in fact 2 of its reports bypass the printer service entirely.
2. **TreasuryHistoryWindow** (362 lines) — a report surface in its own
   right (full movement history + own ClosedXML export), reachable only
   from TreasuryReportsPage; not in MAPPING's report list.
3. **Supplier Account Statement Page** is not just «report-adjacent»: it is
   a full statement generator with its own HTML print path (P5) — a fifth
   reporting paradigm.
4. **DashboardPage** (487 lines) — aggregate/chart surface duplicating
   HomePage stats; reachable from HomePage; not mentioned in MAPPING §1.2.
5. **HomePage itself is a report surface**: notifications pie chart +
   grouped summary list + 4 headline counters (HomePage.xaml.cs:164-256).
6. **AIChatPage exports query results to Excel** (ClosedXML :1232) — an
   informal sixth reporting channel whose numbers come from AI-generated
   SQL, not from any report code.
7. **OfficeAccountsForm's QuestPDF expense report** (:754) — a standalone
   PDF report outside every reports umbrella.
8. MAPPING §1.2 listed `ExcelExporter` as «used once (AccountsForm)» —
   confirmed exactly one call site (AccountsForm.xaml.cs:561).

---

## 4. NOTIFICATIONS — COMPLETE TOUCHPOINT MAP

(The service-internal diagnosis is in IMPLEMENTATION-PLAN.md §B.0; this is
every touchpoint *outside* the service, verified across the whole tree.)

### 4.1 Producers (who writes `Notifications` rows)

| Producer | Where | What it creates |
|---|---|---|
| `NotificationSchedulerService.OnTimerElapsed` | Services/NotificationSchedulerService.cs:60-… | Every 60 s: `CheckScheduledReminders()` → toasts due reminders; then `CheckAndGenerateNotifications()` (the 8 auto checks) |
| `NotificationService` checks | Services/NotificationService.cs:142-… | CheckClientBalances :169, CheckDelayedTransactions :203, CheckTreasuryShortage :249, CheckUnpaidPurchaseInvoices :274, CheckExpiringContracts :338, CheckEmployeeContractExpiry :372, CheckPausedProjects :409, CheckDelayedWorkflowSteps :441 |
| `TodoPage.CreateReminderNotificationAsync` | TodoPage.xaml.cs:232-258 | **Direct `context.Notifications.Add`** — bypasses NotificationService entirely; Type=General, ReminderDate set, IsReminderSent=false |
| `NotificationsPage` manual buttons | NotificationsPage.xaml.cs | Test notification + custom notification (page's own handlers) |
| *(nobody else)* | — | No other page/service creates notifications. In particular **no site-management, workflow-UI, or contract code creates any** — delayed *site stages* have no producer at all (plan §B.2 already proposes adding one) |

### 4.2 Consumers (who reads `Notifications`)

| Consumer | Where | Behaviour |
|---|---|---|
| `App.OnStartup` | App.xaml.cs:603-627 | Starts the scheduler; separately counts unread into `App.UnreadNotificationCount` (:617-621) |
| `HomePage.LoadUserStats` | HomePage.xaml.cs:164-197 | Counts unread → `NotificationsCountText` **and a real badge** (`NotificationBadge`/`NotificationBadgeText`, :182-189); then `LoadNotificationsChart()` (:200-256) groups **all** notifications by Type into a summary list + OxyPlot pie chart |
| `LoginPage` | LoginPage.xaml.cs:179-185 | After successful login: if unread > 0, plays a sound + MessageBox telling the user to open 🔔 |
| `NotificationsPage` | NotificationsPage.xaml.cs (540 lines) | The full list UI: search/filter/read/delete/export; hosted by NotificationsWindow |
| `NotificationSchedulerService` itself | :76-… | Counts unread before/after generation to decide toast popups; `ShowNotificationPopup` queries the latest notification **on the scheduler's own long-lived context inside a Dispatcher.Invoke** (:117-…) and shows ToastNotificationWindow |

### 4.3 Infrastructure facts

- Scheduler owns **one `AppDbContext` created in its constructor**
  (NotificationSchedulerService.cs:22) and passes it to NotificationService;
  the same context is used from the `System.Timers.Timer` thread (60 s
  interval, comment in code: «1 minute for testing», :26) and from the UI
  thread in the popup path — confirms plan §B.0 item 7.
- `App.UnreadNotificationCount` (App.xaml.cs:23) is **written once at
  startup and never read anywhere** — confirmed by whole-tree grep.
- The `Notifications` table is excluded from both sync fingerprints and
  merge (GoogleDriveSyncService.cs:1449-1453; ThreeWayMergeService.cs:80-84)
  — notifications are strictly per-machine.
- HomePage has **two identical notification buttons** (HomePage.xaml.cs:530
  and :537 both open NotificationsWindow) — confirms plan §B.0 item 10.

### 4.4 Corrections to IMPLEMENTATION-PLAN.md §B.0 (important)

1. **Plan item 3 («لا مؤشر غير مقروء في أي مكان») is inaccurate.**
   A badge exists on HomePage (NotificationBadge, HomePage.xaml.cs:182-189),
   plus a headline unread counter, a by-type summary list and a pie chart,
   and LoginPage actively alerts about unread notifications with sound +
   MessageBox (LoginPage.xaml.cs:179-185). What is true: (a) the badge only
   refreshes when HomePage (re)loads its stats — it is a load-time snapshot,
   not live; (b) `App.UnreadNotificationCount` is dead; (c) because
   generation is dead (plan item 1), all these surfaces only ever show
   manual/test/todo-reminder rows. **The discovery layer exists; the
   generation layer is what's dead.** The rebuild plan (§B.1 items 10-12)
   should be re-scoped from «add a badge» to «make the existing badge live
   and fix what feeds it».
2. **Plan §B.0 missed a producer**: TodoPage writes reminder notifications
   directly (TodoPage.xaml.cs:232-258). Any dedup/«unread» redesign must
   include these rows (Type=General + ReminderDate), and the scheduler's
   `CheckScheduledReminders` is their only delivery path.
3. Plan item 6 said `CheckExpiringContracts` reads `NewContracts` only —
   confirmed, and note the knock-on: `NewContracts` is the *legacy* contract
   table whose UI pages are dead (§1.4), so this check watches a table the
   user no longer maintains through any reachable screen.

---

## 5. SHARED INFRASTRUCTURE

### 5.1 AppDbContext (`AppDbContext.cs`, 736 lines)

- **45 DbSets** (:27-85): Notifications, Clients, Transactions,
  OfficeExpenses, Users, AccountingNoteTemplates, Engineers,
  LicenseCostItems, ClientModelConfigurations, SuppliersOrContractors,
  PurchaseInvoices(+Items), SupplierPayments, Employees, EmployeeFiles,
  TreasuryTransactions, TreasuryAccounts, NewContracts,
  LandLicenseContracts, SupervisionContracts(+Items), ContractPayments,
  ProfessionalSupervisionContracts, ProfessionalLicenseContracts,
  11 workflow sets, LicenseDetails, Authorities, WorkflowMovements,
  10 site-management sets, TodoItems, and 4 quantity sets
  (QuantityTakeoffs, BrickMaterials, Walls, WallDeductions).
- Two constructors (:15,:21), command timeout 60 s, `OnConfiguring` (:87)
  resolves the path via `GetDatabasePath()` → `DataMigration.GetDatabasePath()`
  (legacy path migration built into every context creation).
- `EnableWalMode()` (:109) — raw SqliteConnection PRAGMA; called during
  startup path.
- `OnModelCreating` (:135-…) holds all fluent configuration **plus**
  imperative seeding code (`SeedSampleDataAsync` :682 is separate and dead).
- **No DI anywhere**: pages create `new AppDbContext()` per operation
  (ClientsPage alone: 9), or go through `DbContextManager` (used by 18
  files, marked † in §1) — two coexisting context-lifetime patterns.
  `DbContextManager.cs` is 71 lines.

### 5.2 Startup sequence (`App.xaml.cs` OnStartup, :254-676) — order matters

1. Single-instance mutex («TripleA_SingleInstance») — a second instance
   would corrupt sync state (comment :256-258).
2. Logging + global exception handlers (§5.6).
3. Settings load; directory creation.
4. Update check (fire-and-forget).
5. `--import-backup` command-line path → DatabaseImporter → shutdown.
6. **`GoogleDriveSyncService.ApplyPendingDownloadAtStartup()`** — replaces
   the live DB file *before any DbContext exists* (:365-374).
7. FirstRunSetupWindow if the live DB file doesn't exist.
8. Pre-migration backup (SQLite Backup API, keep last 5), then
   `Database.Migrate()` with auto-restore on failure.
9. `DatabaseSeeder.SeedDefaultUsers` + checks for still-default
   accountant/viewer hashes (→ ForceChangePassword flow).
10. Notification scheduler start (:602-610) + unread count snapshot.
11. Daily-backup timer (App's own Timer → RunDailyBackupAsync).
12. LoginPage shown; **startup cloud sync launched fire-and-forget AFTER
    login window** (`RunStartupCloudSyncAsync`, last line of OnStartup).

### 5.3 Sync — TWO services, one live

| | `GoogleDriveSyncService` (1,664 lines) | `CloudSyncService` (347 lines) |
|---|---|---|
| Status | **The live sync** | Legacy; **only consumer is BackupRestoreWindow** (:19,47) |
| Callers | App.xaml.cs (startup sync, pending download), HomePage (sync button, state, merge-conflict indicator :723-834), FirstRunSetupWindow, BackupService | BackupRestoreWindow only |
| Mechanism | Whole-file snapshots + content fingerprint (SHA-256 over rows) + lineage guard (`_SyncMeta` DatabaseId) + pending-download staging + **three-way field-level merge** via ThreeWayMergeService when both sides changed | Older file up/download |
| Fingerprint exclusions | `__EFMigrationsHistory`, `__EFMigrationsLock`, `Notifications`, `SiteAuditLogs`, `_SyncMeta`, `_MergeConflicts` (:1449-1453) | — |
| Merge (`ThreeWayMergeService`, 773 lines) | Discovers tables from `sqlite_master` (:527) — **any new table is merged automatically**; ignores the same 6 tables (:80-84); ignores stamp columns `LastModifiedDate, UpdatedAt, LastUpdated, LastUpdatedAt` in comparisons (:86-89); conflicts land in `_MergeConflicts`, resolved in MergeConflictsWindow with raw SQL | — |

**Consequence for new tables** (plan §A.1): whole-file sync carries them for
free, and the merge will pick them up automatically *because* it enumerates
`sqlite_master` — but merge is row/field-based over raw SQL, so the new
tables' `SyncId`/`UpdatedAtUtc` columns in the plan are **not** what merge
keys on (it uses PK + FK metadata); the plan's append-only accrual ledger
is merge-friendly (inserts only), while any design that *updates* accrual
rows would create field-level conflicts on two machines.

### 5.4 Backup — THREE mechanisms

1. App startup pre-migration backup (SQLite Backup API, last 5 kept).
2. App daily-backup timer → `RunDailyBackupAsync` (App.xaml.cs:72, timer
   ~:642).
3. `BackupService` (579 lines) + BackupRestoreWindow UI (manual
   backup/restore, also used by GoogleDriveSyncService flows).
`BackupSchedulerService` (51 lines) is a fourth, **dead**, implementation.

### 5.5 Auth & session

- Session = two statics: `CurrentUser.LoggedInUser` (defined inside
  LoginPage.xaml.cs:371-373!) and `App.CurrentUsername` (App.xaml.cs:26).
  Role gating is per-page (e.g. HomePage.xaml.cs:275 reads
  `CurrentUser.LoggedInUser?.Role`).
- Passwords: `PasswordHasher` (PBKDF2); `DatabaseSeeder` seeds default
  users; migrations include `UpdateAllPasswordsTo123` /
  `ForceUpdatePasswordsTo123` (20261025…) — the known seeded-defaults issue.
- Remember-me: username + DPAPI-encrypted password in Registry
  (LoginPage.xaml.cs:275-349) — the known plaintext-adjacent concern
  (encrypted at rest via DPAPI CurrentUser scope).

### 5.6 Exception handling & logging

- Global handlers registered in `SetupExceptionHandlers` (App.xaml.cs:142):
  DispatcherUnhandledException (:145), AppDomain.UnhandledException (:154),
  TaskScheduler.UnobservedTaskException (:165) — all funnel to the static
  `App.LogException`, which is also the de-facto logger for *info* events
  (startup steps are logged as fake exceptions, e.g. :602,606).
- `LoggingService.cs` exists but has **zero callers**.
- NotificationSchedulerService/NotificationService do **not** use
  LogException (Console/Debug only) — confirms plan §B.0 item 8, and they
  are the exception, not the rule.

### 5.7 AI chat (`AIChatPage` + `GeminiAIService`, 1,370 lines)

- **Read path**: question → Gemini returns one SELECT → `RunQueryAsync`
  (:800) executes it raw against a SqliteConnection; guarded by
  `IsSafeSelect` (:891): keyword blocklist (INSERT/UPDATE/DELETE/DROP/ALTER/
  CREATE/ATTACH/DETACH/PRAGMA/VACUUM/REINDEX) + `SensitiveTables` blocklist
  (:30: Users, UserAccounts, Logins, Passwords, Licenses, Settings,
  SystemLog). Schema fed to the model = full `sqlite_master` +
  `pragma_table_info` dump (`GetSchemaAsync` :774-787) minus nothing —
  **every new table/column added by any fix is automatically exposed to the
  AI schema prompt.**
- **Ready-questions fast path** (:278-346): a hard-coded dictionary of
  canned SQL — several reference **tables that do not exist** in this
  schema (`Contracts`, `Projects`, `Treasury` — e.g. :311-313, and the
  prompt's own examples at :617-629 use `Treasury`/`Projects`), so those
  canned answers fail or fall through to the model.
- **Write path**: `AIChatPage.ExecuteDatabaseChangeAsync` (:566-583) →
  MessageBox confirmation showing the SQL → `GeminiAIService.
  ExecuteNonQueryAsync` (:1212) → `IsSafeNonQuery` (:1244): only
  INSERT/UPDATE/DELETE, no DDL, no semicolons (single statement), WHERE
  mandatory for UPDATE/DELETE, same `SensitiveTables` blocklist. The write
  path **does** have the sensitive-table blocklist in this version (the
  older «no blocklist» finding is outdated for v1.2.06) — but the blocklist
  is name-based only: `Transactions`, `TreasuryTransactions`, `Clients`
  etc. are fully writable by AI-generated SQL after a single Yes click, with
  **no audit row and no SyncId/UpdatedAtUtc stamping** (raw SQL bypasses
  every service-layer convention).
- API key: DPAPI-encrypted in Registry (`Software\TripleA`,
  GeminiAIService.cs:83-197) with file/registry fallbacks; AISettingsWindow
  edits it.

### 5.8 Cross-page event bus

`SharedServices.TreasuryEvents` (SharedServices.cs, 10 lines): static
`TransactionUpdated` event. Publishers: AccountsForm (:277,377),
DirectDepositWindow (:176), DirectTransferWindow (:239),
DirectWithdrawalWindow (:184), OfficeAccountsForm (:501,544,633).
Subscriber: TreasuryPage (:109) only. **Any new writer of treasury rows
that forgets to raise this event leaves TreasuryPage stale** — and
`ContractPaymentService.DeductFromClientAsync` (a service-layer writer of
Transactions) does not raise it.

### 5.9 Settings cluster

`Settings.cs` (`AppSettings`), root `SettingsManager.cs`,
`Settings/SettingsManager.cs`, `UpdateSettings.cs`, `SettingsPage`,
`Settings/SettingsWindow`, `HomePage_Settings.cs` — seven files, two
same-named manager classes, two settings UIs. App startup reads the DB path
from `Settings.SettingsManager` explicitly (App.xaml.cs ~:395).

---

## 6. RISK MAP — «fixing X could break Y»

### 6.1 Supervision automation (plan §A)

| # | Fix touches | Could break | Why (evidence) |
|---|---|---|---|
| S1 | New tables `SiteProjectExpenses`, `SupervisionFeeAccruals`, … + EF migration | **Cloud sync three-way merge** | Merge auto-discovers tables from `sqlite_master` (ThreeWayMergeService.cs:527): new tables merge immediately on two-machine use. Append-only ledger = safe; any UPDATE-in-place design = field conflicts. Fingerprint also auto-includes them (not in exclusion list, GoogleDriveSyncService.cs:1449) — first sync after update will look like «local changed» on every machine (expected, but must be communicated) |
| S2 | New tables/columns | **AI chat schema + write path** | GetSchemaAsync dumps the full schema to Gemini (:774); new tables become AI-queryable and AI-**writable** (not in SensitiveTables, GeminiAIService.cs:30) — AI could insert fake expenses/accruals with one Yes click, bypassing SupervisionFeeService's delta logic and corrupting the ledger |
| S3 | Hook inside `SiteStageService.UpdateStageProgressAsync/CompleteStageAsync/ReopenStageAsync` | **SiteTemplateService + AddStageWindow** | Stages are also written by SiteTemplateService (project creation from templates) and AddStageWindow calls SiteStageService directly — a hook placed only in the service is safe, but template-driven bulk stage creation must not fire accruals for stages with no contract; also stage *hierarchy* (ParentStageId) means progress updates on parent stages would double-accrue if the hook doesn't enforce Leaf-only (plan §A.0.3) |
| S4 | `ProfessionalSupervisionContract` changes (ContractKind, EndDate) | **Contract printing (P3)** + ProfessionalContractsPage display | The printed contract text is hand-built from the model's current fields in ProfessionalContractsPage (:347-… and :559-…); adding/renaming fields silently changes or breaks the legal document text. `FeesType` string values are also matched literally in SupervisionContractForm |
| S5 | Expense entry UI in SiteProjectDetailsWindow | **SiteReportsWindow / SiteReportService client statement** | The plan adds a fees section to the client report — SiteReportService generates it in three formats (QuestPDF/OpenXml/ClosedXML); all three generators must change together or the PDF/Word/Excel versions of the same statement will disagree |
| S6 | Linking collections to `Transactions` (`SupervisionFeeCollections`) | **ClientsSummaryPage / HomePage balances + NotificationService.CheckClientBalances** | Client «balance» everywhere = raw SUM over Transactions (client.cs:40-42 — note: it sums Amount with **no Type sign discrimination**); if fee collections are recorded as new Transactions instead of links to existing ones, every balance surface double-counts. The plan's link-table approach avoids this — do not «simplify» it into new transaction rows |
| S7 | Migration `AddSupervisionFeeAutomation` | **Startup** | App auto-migrates at startup with backup+auto-restore (App.xaml.cs §5.2 step 8); a bad migration restores the pre-migration DB and shows an error — test against a copy of the real DB first (house rule) |
| S8 | Stage `IsInContractScope`/`FixedFeeShareOverride` columns | **Site workflow templates** | Template stages carry DefaultWeight; project creation copies them (SiteTemplateService.cs:97,122 per MAPPING) — new stage columns need template-side defaults or created projects get null scope flags |

### 6.2 Notifications rebuild (plan §B)

| # | Fix touches | Could break | Why |
|---|---|---|---|
| N1 | `NotificationService.CheckClientBalances` rewrite | Nothing else calls it — **safe**, but its replacement balance math must match ClientsSummaryPage's GroupBy approach or the two «balance» truths diverge (plan §B.1.1 already specifies this) | |
| N2 | Scheduler context-per-cycle rewrite | **TodoPage reminders** | TodoPage writes reminder rows directly (TodoPage.xaml.cs:232); the scheduler's CheckScheduledReminders + toast path is their only delivery. Rewriting the scheduler's context handling must preserve the ReminderDate/IsReminderSent flow or todos silently stop reminding |
| N3 | Dedup rule «no new row while an unread twin exists» | **HomePage chart/summary + LoginPage alert** | Both read raw counts; dedup changes counts everywhere consistently — fine — but the *first* post-fix run will still flood from accumulated stale conditions (plan §B.3 mitigation stands) |
| N4 | Fixing `CheckExpiringContracts` to watch professional contracts | Depends on plan §A's new `EndDate` field on ProfessionalSupervisionContract | Without §A.1's EndDate, supervision contracts remain unwatchable (ContractEndDate is free text, ProfessionalSupervisionContract.cs:60) — **§B item 5 is blocked on §A** |
| N5 | Making the HomePage badge live | HomePage stats loader | Badge refresh is coupled to LoadUserStats (HomePage.xaml.cs:164); a live badge needs an event or refresh on NotificationsWindow close — touching HomePage's load path risks the other counters it computes in the same method |
| N6 | Any change to `Notification.Type` enum values | **HomePage.GetNotificationTypeName** (HomePage.xaml.cs:258-…) + NotificationsPage filters | Type-name mapping is duplicated in HomePage and the page; the `RemoveUnusedNotificationTypes` migration (20261021165641) shows enum churn has already bitten once |

### 6.3 Reports center (plan §C)

| # | Fix touches | Could break | Why |
|---|---|---|---|
| R1 | Moving TreasuryReportsPage into a center | **TreasuryPage + Direct* windows** | TreasuryReportsPage is also the *entry point* to TreasuryHistoryWindow and an AddTransaction path (opens DirectDepositWindow); it is not a pure report page — relocating it moves transaction-entry UX too |
| R2 | Dedup of income/expense summaries (Advanced vs Treasury) | **Numbers parity** | The two implementations compute over different source sets (Advanced: Transactions + PurchaseInvoices; Treasury: TreasuryTransactions) — merging the *components* without merging the *definitions* will produce a center whose sections disagree with each other (plan §C test list already demands parity checks per section) |
| R3 | Dropping SiteReportsWindow's text engine for SiteReportService only | **P7 reports have no file generator** | Project/stages/daily-log reports exist *only* as code-behind text (SiteReportsWindow.xaml.cs:176-202); SiteReportService generates only the client report. «Service-only» requires writing three new generators first, or those reports vanish |
| R4 | Renaming/moving «Supplier Account Statement Page XAML» (spaces in filename) | **XAML/class wiring + Sidebar/HomePage instantiations** | The class name itself contains the spaces pattern; both hubs instantiate it by class name (HomePage opens list; SidebarControl.xaml.cs) — rename must be atomic across XAML, code-behind, and both hubs |
| R5 | Unifying print on one pipeline | **Contract printing (P3) + supplier statement (P5)** | Contracts print via PrintPreviewWindow FlowDocuments built from contract fields; supplier statement via HTML. Forcing either onto ProfessionalReportPrinter (plain text) loses layout the users rely on — unification should be per report *kind*, as plan §C.2 says, not global |
| R6 | Removing dead contract pages (cleanup during reorganization) | **CheckExpiringContracts (legacy)** | NotificationService watches `NewContracts` — the dead pages' table. Deleting pages is safe; dropping/ignoring the table is not, until §B re-points the check (see N4/§4.4.3) |

### 6.4 Printing unification

| # | Fix touches | Could break | Why |
|---|---|---|---|
| P-1 | Replacing PrintVisual (P4) in AccountsForm/ClientsSummaryPage | Print speed/simplicity | P4 is the only «what you see is what prints» path; a paginated replacement changes statement layout users may have already sent to clients |
| P-2 | Removing Interop dependency (P6) | ExcelFilesPage preview/print | PreviewWindow's *preview itself* is built around the Excel file; removing Interop print means re-implementing preview rendering, not just print |
| P-3 | Consolidating the 3 FlowDocument paginators (P2) | AdvancedReportsWindow chart printing | Its CreatePrintDocument embeds chart *images* (CreateChartImage :952); the text paginator in ProfessionalReportPrinter cannot carry them — Advanced needs the FlowDocument path kept |

### 6.5 Cross-cutting (any fix)

| # | Risk | Evidence |
|---|---|---|
| X1 | **Any new/changed table is instantly in sync scope + AI scope** | Merge enumerates sqlite_master (ThreeWayMergeService.cs:527); AI schema dump is unfiltered (GeminiAIService.cs:774). There is no «internal table» registry besides the two hard-coded exclusion lists (sync :1449, merge :80) — a fix that needs a table hidden from either must edit those lists explicitly |
| X2 | **Raw-SQL writers bypass all conventions**: AI write path (§5.7), MergeConflictsWindow (raw SQL on live DB), DatabaseImporter | Rows they write lack SyncId/UpdatedAtUtc stamping and service-level side effects (treasury mirrors, TreasuryEvents). Any new invariant (e.g. «every expense has a mirror») is unenforceable while these paths exist |
| X3 | **Treasury mirror invariant is maintained by hand in ≥6 places** | OfficeAccountsForm deletes+recreates mirrors on edit (:373); AccountsForm, Direct* windows, Supplier Payments, PurchaseInvoicesPage, ContractPaymentService each create their own pairs; TreasuryEvents is the only coordination, and ContractPaymentService doesn't raise it (§5.8). A supervision «collection» feature that writes Transactions from a new place must join this list deliberately |
| X4 | **Two context patterns** (`new AppDbContext()` vs DbContextManager †) | A fix that changes context configuration (path, WAL, timeout) in one pattern silently misses the other; DbContextManager is used by 18 files including most † pages |
| X5 | **Startup order is load-bearing** | Pending-download replacement must precede first DbContext; migration backup must precede Migrate; scheduler starts before login. Any fix adding startup work (e.g. TermsHistory seeding from plan §A.5.7) must slot in *after* Migrate and *before/without* blocking LoginPage |
| X6 | **`Client.Balance` is [NotMapped] and sign-blind** | client.cs:40-42: sums Amount over the navigation with no Type filter — any code that «just uses client.Balance» (as the broken notification check did) inherits both the EF-translation crash and questionable math |

---

## 7. CONTRADICTIONS WITH PRIOR DOCUMENTS

### vs IMPLEMENTATION-PLAN.md
1. **§B.0 item 3 is wrong as written** — an unread badge + counter + chart
   DO exist on HomePage, and LoginPage alerts on unread notifications.
   Corrected picture in §4.4.1 above. (The plan's underlying point — the
   user never *sees* notifications — still holds, because generation is
   dead and the badge is a load-time snapshot.)
2. **§B.0 missed the TodoPage producer** (§4.4.2) and the fact that
   `CheckExpiringContracts` watches a table whose UI is entirely dead
   (§4.4.3).
3. **§A.1's assumption that SyncId/UpdatedAtUtc columns make new tables
   «sync-ready» needs nuance**: sync is whole-file + sqlite_master-driven
   merge (§5.3); the columns are harmless but not the mechanism. The real
   design constraint is merge semantics (append-only = safe).
4. §B.1 item 10 («add badge») should be re-scoped per §4.4.1.

### vs MAPPING.md
1. §1.2/§1.4 understated TreasuryReportsPage: it has **two** print
   pipelines, not one (§3.2.1), and it is also a transaction-entry and
   history hub, not purely reports (§6.3 R1).
2. §1.2 missed TreasuryHistoryWindow, DashboardPage, HomePage-as-report,
   AIChatPage Excel export, OfficeAccountsForm QuestPDF report (§3.2).
3. §1.2's «PrintPreviewWindow / PreviewWindow — a second, parallel print
   pipeline» conflates two unrelated windows: PrintPreviewWindow is the
   contract-print path (P3); PreviewWindow is an Excel-file previewer with
   COM print (P6) used by ExcelFilesPage.
4. §2.4's note that the legacy fee mechanism «posts Transactions» is
   confirmed; add: ContractPaymentService does not raise TreasuryEvents,
   so TreasuryPage can show stale data after legacy contract payments
   (§5.8).
5. MAPPING's counts (457 files / 361 cs / 76 xaml / 75 migrations /
   ≈47,900 LOC) all re-verified exactly.

### Verified-consistent headline facts
- Supervision percentage is inert; `TotalFees=null` + «(غير محسوبة)»
  display; SiteStageService is the choke point with no financial hook;
  `SiteProject.SupervisionContractId` exists. (MAPPING §2 — all confirmed.)
- Notifications generation dies at `CheckClientBalances`'
  untranslatable `Where(c => c.Balance …)`; scheduler swallows to
  Console/Debug. (Plan §B.0 items 1-2 — confirmed; `Client.Balance` is
  `[NotMapped]`, client.cs:40-42.)
- The AI write path in v1.2.06 **does** include the SensitiveTables
  blocklist and a confirmation dialog (older review notes saying it lacks
  the blocklist are outdated for this version) — §5.7.
