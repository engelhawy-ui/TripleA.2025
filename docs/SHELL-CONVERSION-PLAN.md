> **تحديث 2026-12-26 — إزالة الشكل الكلاسيكي:** أُلغي الشكل الكلاسيكي
> كاملًا بأمر الباشمهندس: لا `HomePage` ولا `SidebarControl` ولا
> أغلفة نوافذ لوجهات مستضافة ولا احتياطي تنقل كلاسيكي. كل وجهة
> رئيسية مستضافة داخل Shell، والحوارات المركزة والطباعة باقية.
> ما يلي عقد/جرد تاريخي لمرحلة التحويل؛ أي ذكر فيه لغلاف أو
> احتياطي كلاسيكي لم يعد يصف الكود الحالي.

# TRIPLE.A Shell conversion — master plan

Date: 2026-12-26
General manager: Muse (main agent in chat `964f7fdc-c0d1-4d7e-b851-01355356dc8c`)
Team: 6 writers, 2 supervisors, 1 general manager, Sanad as external follower/reviewer.
Reporting rule from the user: the general manager writes every completed step in this chat.

## Authority and boundaries

- User order: start now, all permissions for the conversion, do not stop until finished, make decisions in consultation with Sanad, do not wait for the user's reply.
- Platform decision: Windows WPF now, web portal later. Keep business logic/services separable from WPF UI.
- Visual source of truth: `~/workspace/your_files/triplea-shell-final-proposal.png`, exactly. Real data replaces sample data; do not invent figures, names, dates, or statuses.
- Base: `eb01351` on `ci/trial-copy-batch2` (phase 1+2 already reviewed by Sanad), so reviewed work is not discarded.
- Integration branch/worktree: `ci/shell-integration-2026-12-26` at `~/workspace/accounting-app/shell-integration-wt`.
- Never touch live database, Drive sync data, client files, credentials, or the installed live app during development. Use isolated trial/test databases only.
- No merge to main, release, publish, or replacement of the user's installed app until: supervisor review, Sanad final review with no open blocker, Windows CI green, UI screenshots/page walk, fresh-install and update-path checks, and a safe trial package. Report any blocker immediately in chat.
- Free libraries only; check licence before adding any package. Prefer no new package.
- Fix defects found in owned scope; report incidental findings by severity with evidence. Do not silently change accounting definitions, money direction, permissions semantics, sync/merge rules, migrations, or report totals. Any necessary change there needs supervisor + Sanad review and tests.

## Exact home/Shell specification from the approved image

- RTL Arabic professional desktop shell, deep navy sidebar on the right, light content area.
- Top horizontal menu: البرنامج، عرض، أدوات، مساعدة. Program menu includes about, current version, update check, trial copy, classic view if retained during transition, logout/exit as applicable. No irrelevant generic menus.
- Sidebar: TRIPLE.A logo + «مكتب هندسي»; الرئيسية; العملاء (expandable); المواقع (expandable); الحسابات expanded in image with الخزينة، الموردون والمقاولون، فواتير الشراء، مصروفات المكتب; التقارير; الإدارة; الإعدادات — all groups expandable/collapsible, permission-aware, active state clear, collapsible sidebar, user/role and single current version at bottom.
- Header row: تعارضات المزامنة, التواصل والإبلاغ, global search «ابحث عن عميل أو مشروع أو ترخيص» with Ctrl+K, إضافة سريعة, notifications with real badge.
- Greeting with actual signed-in user/role and actual current date; subtitle «إليك ملخص اليوم في المكتب».
- One compact KPI strip with exactly four real indicators: الخزينة والبنوك; مستحقات العملاء; دفعات مستحقة هذا الأسبوع; تراخيص قيد التنفيذ — each with a truthful supporting line and navigation to its source.
- «يحتاج انتباهك اليوم» with real count, at most 3 visible actionable items, each with a working action button, and «عرض الكل». No stale/duplicate alerts.
- «إجراءات مثبتة» exactly 4 visible by default (إضافة عميل، تسجيل دفعة، فاتورة شراء، متابعة موقع in image), user-editable/pinnable, persisted per user/device as appropriate, permission-aware.
- Light, spacious, no projects table on home, no duplicated client entry point, gold/amber only for attention/warning, blue primary actions.
- Responsive at ordinary and smaller desktop sizes: no clipped Arabic, no overlapping, sidebar can collapse, content scrolls predictably.

## Architecture contracts

1. One main Shell window after login. Main destinations render inside its content host; Shell chrome remains fixed.
2. Modal dialogs, quick entry, confirmations, print preview, file pickers, and focused editors remain windows/dialogs.
3. Central route registry: stable route key, Arabic title, group, icon, permission, factory, search keywords, quick-action eligibility. Sidebar, top menu, search, notifications, pinned actions, and help all consume the same registry — no parallel hard-coded navigation lists.
4. Navigation service: navigate, back, forward, home, deep-link parameters (client/project/license/account/report), unsaved-changes guard, permission guard, single-instance route reuse where safe, state preservation where valuable, no duplicate Shell windows.
5. Page lifecycle contract: initialize with parameters, refresh on activation when data may be stale, dispose/unsubscribe, report dirty state. Avoid reloading heavy data unnecessarily; cache only with explicit invalidation.
6. Convert main Window screens to UserControl/Page content with thin compatibility wrappers only where needed during transition. Remove duplicated sidebars/home buttons/window chrome from hosted pages.
7. Shared design system: colors, typography, spacing, cards, buttons, inputs, tables, badges, focus states, RTL. No page-local near-duplicate styles without necessity.
8. Performance: async loading with cancellation, virtualization for large lists, no UI-thread database/file/network work, measured navigation where practical, no eager loading of all pages.
9. Accessibility/keyboard: Ctrl+K search, logical tab order, visible focus, Esc/back behavior, automation ids/names for smoke tests.
10. Errors in plain Arabic, actionable, no raw paths/table names/stack traces in UI; log technical detail internally.

## Team and file ownership

### Supervisor A — Shell, home, clients/contracts
- W1 Foundation (`ci/shell-w1-foundation`, `~/workspace/accounting-app/shell-w1-foundation`): Shell window, route registry/navigation service/lifecycle, top menu, sidebar, design tokens/styles, App/login integration points, compatibility adapter, navigation tests. Owns shared Shell files and `App.xaml*`, `Styles/*`, `Views/SidebarControl*`, `Services/WindowStateService.cs`, new `Views/Shell/*`, new `Services/Navigation/*`.
- W2 Home (`ci/shell-w2-home`, `~/workspace/accounting-app/shell-w2-home`): home content exact image, KPI/attention data presentation, pinned actions, quick add, notifications entry, global search UI integration. Owns `HomePage.xaml*` conversion/replacement, `DashboardPage.xaml*` only if needed for KPI source reuse, `NotificationsPage.xaml*`, `Views/GlobalSearchWindow.xaml*`, `Services/HomeNavigationCatalog.cs`, `Services/GlobalSearchService.cs`, related tests. Must not invent metrics; trace each KPI/alert to existing authoritative services/queries.
- W3 Clients/contracts/licenses (`ci/shell-w3-clients-contracts`, `~/workspace/accounting-app/shell-w3-clients-contracts`): Clients, client summary, professional contracts, license/supervision contract entry points, client models/engineers/license costs/material prices/indicative costs/AutoCAD import hosting. Owns those page/form files and related tests. One client door only.

### Supervisor B — Sites, accounts, reports/admin
- W4 Sites/workflow (`ci/shell-w4-sites-workflow`, `~/workspace/accounting-app/shell-w4-sites-workflow`): SiteManagement main/details/templates/reports entry points, Workflow dashboard/details, Todo hosting. Dialogs remain dialogs. Owns `Views/SiteManagement/*`, `Views/Workflow/*`, `TodoPage.xaml*`, related tests.
- W5 Accounts (`ci/shell-w5-accounts`, `~/workspace/accounting-app/shell-w5-accounts`): AccountsForm, OfficeAccountsForm, Treasury, Suppliers, Supplier Payments, Supplier Statement, PurchaseInvoices, ServiceExpenses, Partners, Employees/UserManagement only where account/admin boundary is agreed with W6. Owns those files and related tests. Money direction/totals unchanged unless defect proven and reviewed.
- W6 Reports/admin/settings (`ci/shell-w6-reports-admin`, `~/workspace/accounting-app/shell-w6-reports-admin`): ReportsCenter/Advanced/Custom/TreasuryReports/ExcelFiles, Settings, BackupRestore, MergeConflicts, Help, About, AIChat/AISettings, template placeholders, update/conflict/contact entry points. Owns those files and related tests. Print/export behavior and totals preserved.

Shared-file rule: only W1 edits shared Shell/App/styles/navigation. Other writers request contract changes through their supervisor to the general manager; no silent shared edits. Test files follow the owning lane; shared smoke script changes go through Supervisor A/general manager in a separate commit.

## Waves and gates

- Wave 0: inventory every route/button/page, classify hosted page vs dialog, map permissions/search/help, record defects. W1 freezes contracts; W2–W6 prepare owned conversions/tests without shared-file edits.
- Wave 1: W1 foundation merged to integration after Supervisor A review; all lanes rebase/cherry-pick onto it.
- Wave 2: W2 home exact image + W3/W4 hosted pages; build, targeted tests, screenshots.
- Wave 3: W5/W6 hosted pages; reports/print/export and settings/sync/update checks.
- Wave 4: remove dead/duplicate navigation, classic-view decision with Sanad, performance/accessibility pass, full page/button walk.
- Wave 5: Windows CI, fresh install, update over previous, isolated trial package, Sanad final review, fix blockers, final report to user.

Each writer commits small, coherent changes on only their branch, runs relevant build/tests available on Linux, and reports: files changed, behavior preserved/changed, tests run with counts, screenshots/evidence, defects found, blockers. Supervisors independently review diffs, reject overlap/duplication, verify first-user findability, and report to the general manager. The general manager merges waves, consults Sanad at gates, and writes every completed step in the user chat.
