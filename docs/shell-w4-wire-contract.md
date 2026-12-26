> **تحديث 2026-12-26 — إزالة الشكل الكلاسيكي:** أُلغي الشكل الكلاسيكي
> كاملًا بأمر الباشمهندس: لا `HomePage` ولا `SidebarControl` ولا
> أغلفة نوافذ لوجهات مستضافة ولا احتياطي تنقل كلاسيكي. كل وجهة
> رئيسية مستضافة داخل Shell، والحوارات المركزة والطباعة باقية.
> ما يلي عقد/جرد تاريخي لمرحلة التحويل؛ أي ذكر فيه لغلاف أو
> احتياطي كلاسيكي لم يعد يصف الكود الحالي.

# عقد ربط W4 — مواقع/معاملات/مهام (للمدير العام وW1)

- الفرع: `ci/shell-w4-wire` من `896464b`. النطاق المعدَّل فقط:
  `Views/SiteManagement/*`، `Views/Workflow/*`، `TodoPage.xaml*`،
  اختبارات W4، وهذا المستند. لم تُلمس ملفات W1 المشتركة
  (`Services/Navigation/*`، `Views/Shell/*`، `App.xaml*`، `Styles/*`).
- المحتوى جاهز للاستضافة الآن؛ التبديل الفعلي في السجل/المصنع
  (تصنيف Hosted + إنشاء المحتوى بدل النافذة) عمل W1 وحده.

## 1) الأسطح والمنشئات والتهيئة بالمعاملات

كل سطح رئيسي ينفّذ `IShellPageLifecycle` و`IUnsavedChangesSource`
القائمين، ويعرّض `SetHostedInShell(bool)` و`RefreshAsync()` و
`HasUnsavedChanges` و`ConfirmLeaveAsync()` و`DisposeContent()` و
حدث `RouteRequested` (انظر §3).

| المحتوى | المنشئ | التهيئة/إعادة الاستعمال | المعاملات |
|---|---|---|---|
| `SiteManagementContent` | `()` / `(string? intent)` | `OnShellInitialize/Refresh`، `InitializeAsync(intent)` | `intent=add` |
| `SiteProjectDetailsContent` | `()` / `(int projectId)` | `OnShellInitialize/Refresh`، `InitializeProjectAsync(projectId)`، `CurrentProjectId` | `projectId` (إلزامي > 0) |
| `SiteTemplatesContent` | `()` / `(string? intent)` | `OnShellInitialize/Refresh`، `InitializeAsync(intent)` | `intent=add` |
| `SiteReportsContent` | `()` / `(SiteProject?)` / `(int projectId)` | `OnShellInitialize/Refresh`، `InitializeProjectAsync(int?)`، `SelectedProjectId` | `projectId` (اختياري) |
| `WorkflowDashboardContent` | `()` / `(string? intent)` | `OnShellInitialize/Refresh`، `InitializeAsync(intent)` | `intent=add` |
| `WorkflowDetailsContent` | `()` / `(int workflowId)` | `OnShellInitialize/Refresh`، `InitializeWorkflowAsync(workflowId)`، `CurrentWorkflowId` | `workflowId` (إلزامي > 0) |
| `TodoPage` (Page) | `()` / `(string? intent)` | `OnShellInitialize/Refresh`، `InitializeAsync(intent, date?)`، `InitializeDateAsync(date?)` | `intent=add`، `date=yyyy-MM-dd` (اختياري) |

- مفاتيح المعاملات نفس مفاتيح W1: `projectId`/`workflowId`/`intent`
  (`ShellParameterKeys`)، و`date` إضافة W4 للمهام فقط.
- تفاصيل بلا معرف صالح: رسالة عربية ثم `CloseRequested` (المضيف
  يرجع بالمسار؛ الغلاف الكلاسيكي يغلق نافذته) — لا مشروع/معاملة
  أخرى تُفتح صامتًا. تقارير بمعرف غير موجود: الاختيار فارغ كما كان.
- إعادة استعمال نسخة التفاصيل على عنصر آخر مع مسودة (تحرير خلية/
  رخصة/خطوة) تمر بحارس مغادرة أولًا؛ اختيار «بقاء» يبقي العنصر
  الحالي ولا يبدّله.
- نية `add` حيث تنطبق فقط: قائمة المواقع (حوار موقع جديد)،
  القوالب (حوار قالب جديد)، لوحة المعاملات (حوار معاملة جديدة)،
  المهام (إظهار التفاصيل وتركيز الإضافة السريعة). كلها محروسة
  بصلاحية `Create`: بلا صلاحية تظهر رسالة الرفض العربية ولا
  يُفتح شيء. نية مجهولة تُتجاهل. لا نية إضافة في التفاصيل/
  التقارير (الإضافة داخلها بأزرارها).
- على W1 عند «أنت هنا» بنية إضافة جديدة أن يمرّر المعاملات إلى
  `OnShellRefresh` (النسخة المخزنة) وإلا لن تُنفَّذ النية ثانية.

## 2) حارس المغادرة والتنظيف

- المحتوى المستضاف **لا يسجّل نفسه** في `UnsavedChangesGuard`
  على نافذة Shell: التسجيل مرة واحدة لكل نافذة كان يترك مصدر
  Todo بائدًا على الحامل يحجب/يُسأل عن صفحات لاحقة. أُصلح
  `TodoPage` ليُسجّل فقط على حامله الكلاسيكي المالك، مرة واحدة
  لكل حامل. غلافا التفاصيل الكلاسيكيان يسجّلان محتواهما على
  نافذتهما كما كانا.
- المضيف يقرأ `IUnsavedChangesSource` مباشرة (كما يفعل
  `LegacyWindowAdapter.ConfirmLeaveAsync` القائم) **أو** يستدعي
  `ConfirmLeaveAsync()` على المحتوى — لا الاثنين معًا حتى لا
  يتكرر سؤال الحفظ/التجاهل/البقاء. الحوار نفسه حوار الحارس
  المركزي، ومالكه المضيف الحالي.
- مصادر المسودة الحقيقية: تحرير خلية/حفظ فوري في تفاصيل
  المشروع، حقول رخصة/كيانات خطوة في تفاصيل المعاملة، مسودة
  مهمة في المهام. بقية الأسطح `HasUnsavedChanges=false` صراحة
  (بحث/فلاتر/اختيارات عرض فقط). تصدير تقارير جارٍ يعلنه
  `IsBusy` وليس مسودة.
- `DisposeContent()`/`OnShellDispose()` عند **الإزالة النهائية
  فقط**: إلغاء اشتراكات Loaded/أحداث الرخصة، إيقاف المؤقتات،
  مسح `RouteRequested`/`CloseRequested`، تحرير سياقات
  `DbContext` (تقارير المواقع تؤجل التحرير لانتهاء تصدير جارٍ).
  الإخفاء/`Unloaded` لا ينظّف شيئًا سوى إيقاف مؤقت ساعة
  المواقع/ترحيل المهام، و`Loaded` يستأنفهما والنسخة تعود
  بحالتها ومسودتها.
- لا توجد واجهة فك تسجيل في `UnsavedChangesGuard` القائم؛
  المسار المستضاف يتجنب التسجيل أصلًا، وبقاء تسجيل الحامل
  الكلاسيكي بعد تنقله لصفحة أخرى قيدٌ قائم على W1 إن أراد
  إضافة `Unregister` — خارج نطاق W4.

## 3) عقد طلب المسار `RouteRequested`

التعريف في `Views/SiteManagement/SiteWorkflowRouteRequest.cs`
(نطاق W4): حدث `RouteRequested` بوسائط
`W4RouteRequestedEventArgs { RouteKey, Parameters, Handled, GetInt }`
ومفاتيح `W4RouteKeys`/`W4RouteParameterKeys`/`W4RouteIntents`.

| من | RouteKey | Parameters | الاحتياطي الكلاسيكي عند عدم المعالجة |
|---|---|---|---|
| بطاقة مشروع بالمواقع | `site-project` | `projectId` | `SiteProjectDetailsWindow.ShowDialog` + تحديث القائمة |
| إدارة القوالب | `site-templates` | — | `SiteTemplatesWindow.ShowDialog` |
| تقارير المواقع (قائمة) | `site-reports` | — | `SiteReportsWindow.ShowDialog` |
| طباعة تقرير (تفاصيل مشروع) | `site-reports` | `projectId` | `SiteReportsWindow(projectId).ShowDialog` |
| شركاء المشروع | `partners` | `projectId` | `WindowStateService.Navigate(PartnersPage)` |
| تعديل معاملة باللوحة | `workflow-details` | `workflowId` | `WorkflowDetailsWindow.ShowDialog` + تحديث اللوحة |
| رجوع لمركز التقارير | `reports-center` | — | `ReportNavigation.GoReportsCenter` |
| الرئيسية (مواقع/تقارير/لوحة/مهام) | `home` | — | التنقل الكلاسيكي القائم |
| خروج المواقع (تسجيل خروج فعلي) | `logout` | — | تنقل لصفحة الدخول |
| خروج تقارير/لوحة/مهام (إغلاق فعلي) | `exit` | — | الإغلاق القائم |

- المشترك (W1) يضبط `args.Handled = true` عند تولّي التنقل؛
  عند غياب مشترك أو بقائها `false` يعمل السلوك الكلاسيكي
  القائم حرفيًا، فلا ينكسر أي مدخل حالي قبل ربط W1.
- مفاتيح قائمة في سجل W1 كما هي: `sites`، `workflow`، `todo`،
  `site-reports`، `home`، `partners`، `reports-center`،
  `logout`، `exit`. والمفاتيح الجديدة مسجلة في سجل W1
  بأسمائها القانونية الموحدة نفسها في كل الكود والوثائق
  والاختبارات: `site-project`، `site-templates`،
  `workflow-details` (W1-final، 2026-12-26).
- صلاحيات بوابات مقترحة كما هي قائمة دون تغيير: مواقع `Create`،
  تفاصيل مشروع `Create` (بوابة قائمته)، قوالب `Create`، تقارير
  مواقع `ViewReports`، معاملات وتفاصيلها `ViewFinancialRecords`،
  مهام `View`.
- زر رجوع تفاصيل المعاملة ومشروع/معاملة غير موجودين يرفعان
  `CloseRequested` القائم (رجوع بالمسار عند المضيف، إغلاق
  النافذة عند الغلاف) لا `RouteRequested`.
- الحوارات المركزة تبقى نوافذ `ShowDialog` ولا تمر بالعقد:
  إنشاء/تعديل مشروع وقالب ومعاملة، مرحلة/يومية/مرفق/ملاحظة/
  بند تسليم/أمر تغيير/مصروف/حجز خامة/استيراد جدول، حركة/مرحلة
  معاملة، تأكيدات وكلمة مرور حذف معاملة ومنتقيات ملفات.

## 4) صلاحيات أزرار التحرير/الحذف (واجهة فقط)

دون تغيير دلالة أي صلاحية، وبقاء حارس المعالج
(`RequireOrWarn`) وحارس `SaveChanges` المركزي:

- لوحة المعاملات: إضافة `Create`، أرشفة/استعادة `Edit`، حذف
  `Delete` — المحاسب (بلا حذف) زر حذفه معطَّل بسبب عربي
  ويُرفض في المعالج قبل أي تأكيد/كلمة مرور؛ كلمة المرور
  القائمة بعدها كما هي. فتح التفاصيل يبقى بلا بوابة تحرير.
- المواقع: موقع جديد `Create`. القوالب: جديد `Create`، تعديل
  `Edit`، تعطيل (معروض «حذف») `Delete` كبوابته المركزية
  القائمة. تفاصيل المشروع: إضافة مرحلة/يومية/مرفق/ملاحظة/
  بند/أمر/مصروف/حجز ومن قالب `Create`، تعديل/أرشفة/إجراءات
  مراحل/تعديل مصروف وملاحظة وحركات خامة `Edit`، حذف مصروف/
  مرفق `Delete` (حارساهما القائمان باقيان). تفاصيل المعاملة:
  إضافة خطوة/مرحلة/حركة `Create`، إغلاق/إعادة فتح/تعديل
  مرحلة/ترتيب/حفظ رخصة `Edit`، حذف مرحلة/خطوة `Delete`.
- الزر المعطَّل يحمل سبب الرفض العربي في تلميحه
  (`W4PermissionGate` فوق `PermissionService` القائم).

## 5) رسائل الخطأ

لا `ex.Message` خام في عرض خطأ بنطاق W4: كلها `ArabicError`
القائم بفعل عربي، وقوائم فشل المرفقات بسبب عربي بلا مسار
والتفاصيل في السجل. الاستثناءان الموثقان مطالبتا قرار بمحتوى
مجال عربي محدد من الخدمة (تجاوز كمية خامة بأرقامه، واعتماد
إغلاق ذاتي لسبب استثنائي إلزامي) وفلترا `catch` لهما — ليستا
عرض خطأ عامًا. لا مسارات ملفات في الرسائل (مرفق مفقود/تصدير
تقرير تسليم).

## 6) ما احتاجه W1 للربط — نُفّذ في W1-final (2026-12-26)

1. تسجيل `site-project` و`site-templates` و`workflow-details`
   وقلب `sites`/`workflow`/`site-reports` إلى Hosted بمصنع ينشئ
   المحتوى أعلاه بالمعاملات، واشتراك `RouteRequested` على كل
   محتوى W4 مع ضبط `Handled`.
2. تمرير المعاملات عند إعادة التفعيل/«أنت هنا» إلى
   `OnShellRefresh` حتى تعمل نية الإضافة والتبديل بين عنصرين.
3. حسم مغادرة واحد: محوّل الحارس القائم أو `ConfirmLeaveAsync`
   على المحتوى، لا الاثنين. و`OnShellDispose` عند الإزالة
   النهائية فقط لا عند الإخفاء/التخزين المؤقت.
