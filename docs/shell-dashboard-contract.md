> **تحديث 2026-12-26 — إزالة الشكل الكلاسيكي:** أُلغي الشكل الكلاسيكي
> كاملًا بأمر الباشمهندس: لا `HomePage` ولا `SidebarControl` ولا
> أغلفة نوافذ لوجهات مستضافة ولا احتياطي تنقل كلاسيكي. كل وجهة
> رئيسية مستضافة داخل Shell، والحوارات المركزة والطباعة باقية.
> ما يلي عقد/جرد تاريخي لمرحلة التحويل؛ أي ذكر فيه لغلاف أو
> احتياطي كلاسيكي لم يعد يصف الكود الحالي.

# عقد قلب لوحة المعلومات (dashboard) إلى Hosted — للمدير العام

فرع الكاتب W2: `ci/shell-final-dashboard` فوق `d94806b`.
ملفات W1 المشتركة (السجل/المصنع/التنقل/ShellWindow) لم تُلمس
في هذا الفرع؛ القلب كله الأسطر المعدودة في §4 أدناه.
العقد متبع حرفيًا عقد W6 (`docs/shell-w6-wire-contract.md`)
ووصل W1 (`docs/shell-w1-wire.md`).

## 1) نوع المحتوى ومنشئه

- المحتوى: `SimpleAccountingAppNew.DashboardPageContent`
  (`DashboardPageContent.xaml` + الكود في `DashboardPage.xaml.cs`)،
  يرث `SimpleAccountingAppNew.Views.ReportsAdminContentBase`
  (جذر XAML هو القاعدة نفسها بـ`xmlns:views`، و
  `AutomationProperties.AutomationId="W2.DashboardPage"`).
- المنشئ: `new DashboardPageContent()` — بلا معاملات، بلا
  intent، بلا معاملات رابط عميق (`ApplyShellParameters` افتراضي
  القاعدة: لا شيء). يقرأ لقطة اللوحة عند الإنشاء إن كان للدور
  صلاحية الفتح، وإلا لا يقرأ شيئًا (انظر §3).
- الغلاف الكلاسيكي باقٍ كما هو: `DashboardPage : Window`
  (`DashboardPage.xaml` عنوان «لوحة صباح المكتب» 950×1600 +
  `DashboardPage.Wrapper.cs`) بمنشئ `new DashboardPage()` نفسه،
  وخاصية صريحة `DashboardPageContent HostedContent { get; }`
  لاعتراض التنقل، و`Closed += HostedContent.Cleanup()`.
  نقاط الدخول القائمة (رئيسية/شريط جانبي/مصنع LegacyWindow)
  تعمل دون أي تغيير.

## 2) سطح الاستضافة (refresh / dispose / dirty)

نفس سطح W6 كاملًا من القاعدة، بلا عقد موازٍ:

- `IsShellHosted` — عند تفعيله يُخفى الكروم المكرر فقط:
  الشريط الجانبي (`Sidebar`) وزرا «الرئيسية»/«الخروج من
  البرنامج» (`HomeButton`/`ExitButton`) المسجلة بـ
  `RegisterShellChrome`. عنوان اللوحة وتاريخها وزر التحديث
  وأزرار الطباعة/التصدير/مركز التقارير وظائف اللوحة وتبقى.
  شبكة أمان القاعدة: `Loaded` داخل `ShellWindow` يفعّله
  تلقائيًا ولو نسي المصنع العلم. كلاسيكيًا يظهر الكل كما كان.
- `OnShellInitialize(NavigationParameters)` — تفعيل الاستضافة؛
  لا معاملات تُطبق (لا معاملات للوجهة أصلًا).
- `OnShellRefresh(NavigationParameters)` / `RefreshOnActivate()`
  — إعادة قراءة البطاقات والتنبيهات الآن (`LoadBoard` نفسه،
  مصدر `MorningBoardService` وتعريفاته دون أي تغيير) بشرط
  صلاحية الفتح. اللوحة للقراءة فقط فلا تعديل يُدهس.
- `OnShellDispose()` / `Cleanup()` — تنظيف نهائي مرة واحدة
  فقط (القاعدة): فك الاشتراكات ثم `OnHostClosing()` الذي
  يصفّر علم الطباعة/التصدير فقط؛ لا اشتراكات ولا سياق مشترك
  يُصرَّف (سياق كل لقطة يُفتح ويُغلق داخل `CaptureAndApply`).
  لا تنظيف عند `Unloaded` أبدًا. ملاحظة: مساعد المصنع القائم
  `ReportsAdmin(...)` يمرر `cleanup: content.OnHostClosing`
  لا `Cleanup()` — كافٍ هنا لأن `OnHostClosing` idempotent
  ولا حالة أخرى؛ إن مررت `Cleanup` بدلًا فلا فرق سلوكي.
- اتساخ: نظيفة دائمًا. `HasUnsavedChanges => false` صراحة
  (قراءة فقط)، `UnsavedChangesTitle = "لوحة صباح المكتب"`،
  والحفظ الافتراضي للقاعدة يعيد true لعدم وجود اتساخ،
  والتجاهل يصفّر التتبع (غير مفعّل أصلًا). المحتوى نفسه
  `IShellDirtySource` صالح لتمريره `dirtySource`، وحارس
  المغادرة لن يسأل عنه أبدًا. لا يُسجَّل على نافذة Shell.
- `RouteRequested : EventHandler<HomeRouteRequest>` — يُرفع
  فقط مستضافًا مع مشترك؛ بلا مشترك السلوك الكلاسيكي حرفيًا
  (نوافذ/حوارات كما قبل، عبر `WindowNavigationRequested`
  عند الاستضافة). عند وجود مشترك لا تُبنى النافذة الكلاسيكية
  أصلًا. الطلبات الصادرة (كلها بعد فحص صلاحية الزر القائم
  نفسه، ومفاتيح `ShellRoutes`/`ShellParameterKeys` حصرًا):

  | المصدر | routeKey | معاملات | صلاحية الزر القائمة |
  |---|---|---|---|
  | بطاقة الخزينة/العهد | `treasury` | — | ViewFinancialRecords |
  | بطاقة مستحقات العملاء | `client-balances` | — | ViewReports |
  | بطاقة مستحق الموردين | `supplier-statement` | — | ViewReports |
  | بطاقة تراخيص متوقفة | `workflow` | — | ViewFinancialRecords |
  | بطاقة عقود تنتهي | `contracts` | — | ViewFinancialRecords |
  | زر مركز التقارير | `reports-center` | — | ViewReports |
  | زر الرئيسية (مخفي مستضافًا) | `home` | — | — |
  | تنبيه عميل | `client-accounts` | `clientId` | ViewFinancialRecords |
  | تنبيه عقد ترخيص/إشراف | `contracts` | `contractId` + `contractSource=License/Supervision` | ViewFinancialRecords |
  | تنبيه عقد قديم | `contracts` | — | ViewFinancialRecords |
  | تنبيه موظف | `employees` | `employeeId` | ManageEmployees أو ViewEmployeeAttachments |
  | تنبيه مورد | `suppliers` | `supplierId` | ViewFinancialRecords |
  | تنبيه مشروع موقع | `site-project` | `projectId` | Create |
  | تنبيه معاملة ترخيص | `workflow-details` | `workflowId` | ViewFinancialRecords |
  | تنبيه خزينة | `treasury` | — | ViewFinancialRecords |
  | تنبيه لوحة سير عمل | `workflow` | — | ViewFinancialRecords |

  ترجمة التنبيه دالة نقية قابلة للاختبار:
  `DashboardPageContent.RouteRequestForAlert(NotificationTarget)`
  (internal). الحوارات تبقى حوارات في كل وضع: معاينة/طباعة
  اللوحة، منتقي تصديرها، تأكيد الخروج الكلاسيكي. تفاصيل
  المشروع/المعاملة من تنبيه: مستضافًا مع مشترك وجهتا
  `site-project`/`workflow-details` المسجلتان (طلب W1-wire
  من W2)، وبلا مشترك/كلاسيكيًا حوارا
  `SiteProjectDetailsWindow`/`WorkflowDetailsWindow` كما كانا
  ثم تحديث اللوحة.

## 3) الصلاحية

- فتح الوجهة: `AppPermission.ViewReports` — كما هي في سجل
  Shell المركزي وكما كان إخفاء زري الرئيسية/الشريط. لم تتغير
  أي صلاحية أو مصفوفة أدوار: Admin/Manager/Accountant/Viewer
  يفتحون، Employee وبلا جلسة لا.
- بوابة داخلية جديدة مطابقة للمسار (كسابقة W6 في التقارير
  المتقدمة/تقارير الخزينة): `GuardWindowPermissionOnLoad(
  ViewReports)` تُفحص عند كل `Loaded`؛ مستضافًا يُستبدل
  المحتوى برسالة الرفض العربية ولا يُغلق Shell، وكلاسيكيًا
  تحذير عربي وإغلاق الغلاف. قبلها لم يكن للوحة حارس داخلي
  وكان الاعتماد على إخفاء الزرين وحده؛ المنشئ الآن لا يقرأ
  أرقام اللوحة أصلًا لمن لا صلاحية له، و`RefreshOnActivate`
  كذلك. إن رُفض ثم صار الدور مسموحًا فالمحتوى المستبدل لا
  يُستعاد تلقائيًا — يلزم نسخة جديدة (سلوك قاعدة W6 نفسه).
- فحص نقي للاختبار/الترجمة:
  `DashboardPageContent.CanOpenDashboard(UserRole?)` (internal)
  ويطابق `ShellRouteRegistry.CanAccess(role, "dashboard")`
  لكل دور (اختبار).
- صلاحيات البطاقات/التنبيهات/الطباعة (Print)/التصدير
  (Export) داخل اللوحة كما كانت حرفيًا، بمالك حوار هو
  `HostWindow` (Shell مستضافًا، الغلاف كلاسيكيًا).

## 4) خطوة القلب الدقيقة (ملفات W1 — المدير العام وحده)

1. `Services/Navigation/ShellRouteRegistry.cs` — سطر وجهة
   `ShellRoutes.Dashboard`: `ShellRouteKind.LegacyWindow` ←
   `ShellRouteKind.Hosted`، وحذف
   `reuse: ShellReusePolicy.SingleWindow` (الافتراضي
   `Recreate` كسائر المحتوى المستضاف؛ التحديث عند التفعيل
   يغني عن إعادة الاستخدام) وحذف `legacyReason: ...`.
   يبقى `windowType: "SimpleAccountingAppNew.DashboardPage"`
   كما هو لاعتراض التنقل الكلاسيكي (`ByLegacyWindowType`).
2. `Services/Navigation/ShellRouteFactory.cs` — أربعة أسطر:
   - في `CreateHostedContent`:
     `ShellRoutes.Dashboard => ReportsAdmin(new DashboardPageContent()),`
     (المساعد القائم يضبط `IsShellHosted` والتحديث والتنظيف
     ومصدر الاتساخ كما لمحتوى W6).
   - في `WrapExistingContent`:
     `DashboardPageContent dashboard => ReportsAdmin(dashboard),`
   - في `RouteKeyForContent`:
     `DashboardPageContent => ShellRoutes.Dashboard,`
   - في `CreateLegacyWindow`: حذف سطر
     `ShellRoutes.Dashboard => new DashboardPage(),`
     (وتحديث تعليق «النوافذ الأربع الباقية» بعددها الجديد).
3. `Views/Shell/ShellWindow.xaml.cs` — سطران:
   - في `ReadyContentOf`:
     `DashboardPage page => page.HostedContent,`
     (حتى يُستضاف محتوى الغلاف الجاهز نفسه عند الاعتراض
     بدل إعادة البناء من المصنع؛ بلا هذا السطر يعمل القلب
     أيضًا لأن `destination.Content` الاحتياطي هو المحتوى
     نفسه، لكن السطر الصريح هو النمط المتبع).
   - في `WireContentEvents` داخل حالة
     `ReportsAdminContentBase`: الاشتراك في `RouteRequested`
     وتمريره لـ`NavigateHomeRouteAsync`:
     ```csharp
     reports.RouteRequested +=
         (_, request) => _ = NavigateHomeRouteAsync(request);
     ```
     هذا هو اشتراك W6 §4.1 نفسه غير المنفذ بعد عند
     `d94806b`؛ يخدم محتوى W6 واللوحة معًا. بدونه يعمل
     القلب بالاحتياط القائم (`WindowNavigationRequested` ←
     اعتراض التنقل) لكل البطاقات والتنبيهات عدا: بطاقة
     العقود تفقد وجهتها (يُعترض `HomePage` الكلاسيكي إلى
     `home`)، وتنبيه العقد يفقد تحديد العقد عند الاعتراض
     (قيد W3 الموثق في W1-wire)، وتفاصيل المشروع/المعاملة
     من تنبيه تبقى حوارًا فوق Shell بدل وجهتيهما. فالاشتراك
     شرط لاكتمال العقد لا لتحسين اختياري.
4. اختبارات W1 التي تثبّت الحالة القديمة تُحدَّث عند القلب
   (ملكية W1): `ShellNavigationTests` يثبت أن الباقي
   LegacyWindow أربع وفيها `ShellRoutes.Dashboard` — تصبح
   ثلاثًا بلا dashboard (أو أقل إن قُلبت وجهات W6 الثلاث
   في الدمج نفسه).

لا خطوات أخرى: لا تغيير في الشريط/القائمة/البحث (الوجهة
مسجلة أصلًا بصلاحيتها وترتيبها)، ولا في الرئيسية، ولا في
`WindowStateService` (نوع الغلاف باقٍ في قائمته)، ولا
حزم جديدة.

## 5) ما لم يتغير وما بقي مصنفًا

- مؤشرات/جداول/تعريفات/حسابات اللوحة: صفر تغيير —
  `MorningBoardService` و`MorningBoardReportBuilder` ولقطة
  العرض/الطباعة/التصدير الواحدة كما هي؛ نُقلت الواجهة
  والكود كما هما مع ترجمة التنقل والمالك فقط.
- الغلاف الكلاسيكي يعمل كما هو (منشئ/عنوان/حجم/شريط
  جانبي/زرا رئيسية وخروج/حوارات)، عدا بوابة الفتح الداخلية
  في §3 التي لا تظهر إلا لمن لا صلاحية له أصلًا.
- داخل Shell يبقى ترويسة اللوحة الداخلية (عنوان/تاريخ/زر
  تحديث) ظاهرة تحت ترويسة Shell — كمحتوى W6 الذي أبقى
  ترويساته؛ إن أراد المدير العام إخفاء العنوان وحده فهو
  قرار بصري عند القلب لا يمس العقد. هامش `15` يمين منطقة
  التمرير (مكان الشريط المخفي) يبقى مستضافًا — أثر بصري
  صغير موثق لا وظيفي.
- لا تحقق بصري/طباعة فعلي على Linux؛ Windows CI والاختبار
  الحقيقي على Windows هما الحكم، ولا ادعاء جاهزية نشر.
