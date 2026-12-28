# خطة 4 — مهمة 83 (تحضير): مراجعة أول مستخدم ساكنة، صفحة صفحة وزر زر

تاريخ المراجعة: 2026-12-28. الشجرة: `shell-integration-wt` (فرع
`ci/shell-integration-2026-12-26`، شجرة عمل متسخة من موجات سابقة —
المراجعة على الحالة الحالية كما هي).
القيود الملتزمة: لا نشر، لا بيانات حقيقية، لا بناء مشروع. مراجعة
ساكنة من الكود/XAML فقط (تحليل XML ونصي)، فكل ما يحتاج تشغيلًا
فعليًا مصنف في §7 ولا يُدّعى أنه مُتحقق بصريًا.

## 1) المنهج والنطاق

- الوجهات من السجل المركزي وحده `Services/Navigation/ShellRouteRegistry.cs`:
  **67 وجهة** (57 مستضافة Hosted، 5 حوارات Dialog، 5 إجراءات Action)،
  منها 40 ظاهرة في الشريط الجانبي و27 بلا ظهور (بحث/رابط عميق/قائمة
  علوية/تبويب مركز تقارير). المحتوى من `ShellRouteFactory.cs`.
- كل ملفات XAML في الشجرة (خارج الاختبارات و`obj`): **116 ملفًا**،
  حُللت XML: **1413 عنصرًا تفاعليًا** منها **985 زرًا** (216 منها في
  وجهات Plan4 التسع)، 32 بند قائمة، 106 مربع اختيار، 24 زر راديو،
  79 تبويبًا، 184 عنصر قائمة منسدلة، 3 أزرار تبديل.
- لكل زر/بند: وجود Click/Command، ووجود المعالج المسمى في الكود،
  والجسم الفارغ/الوهمي، والنص الظاهر.
- الأزرار المنشأة في الكود: 57 `new Button` + مصنعا أزرار صفحتين
  بلا XAML (عروض الموردين، المستندات والانتهاءات) — فُحص ربطها.
- الألوان: كل Foreground/Background/BorderBrush/Fill/Stroke الحرفية
  في XAML وSetterاتها، و`Brushes.*`/`Color.FromRgb` في الكود، وقيم
  لوحتي الثيم (`Views/Ui/ThemeService.cs`) والقيم الابتدائية في
  `Styles/ShellStyles.xaml`، وتظليل صفوف الجداول.
- النصوص: تجريبي/وهمي/ذاكري/قريبًا/غير مفعّل/placeholder وقيم
  مملوءة مسبقًا في الحقول.
- الطباعة/التصدير: 54 زر طباعة/تصدير/معاينة في XAML، ومسارات
  `PrintDialog`/`SaveFileDialog` وسجل تدقيق التصدير والطباعة.
- المسارات الميتة: مراجع `ShellRoutes.*` غير المعرّفة، مفاتيح
  الرئيسية/المساعدة، وجهات بلا مدخل وارد، XAML يتيم بلا إنشاء.

## 2) النتيجة العامة (ما هو سليم ساكنًا)

- **أزرار بلا معالج: صفر.** كل زر/بند قائمة/رابط في XAML له
  Click أو Command، وكل معالج مسمى موجود في الكود (لا معالج مفقود
  واحد)، ولا معالج Click فارغ الجسم، ولا رسالة «قريبًا/تحت الإنشاء»
  في أي مسار زر. الاستثناء الوحيد الموسوم صراحة في §5-ج.
- الأزرار المنشأة في الكود كلها مربوطة بحدث (أو IsCancel/IsDefault
  في حوارات التأكيد)؛ مصنعا الصفحتين بلا XAML يربطان Click دائمًا.
- **مسارات ميتة: صفر.** لا مرجع `ShellRoutes.*` غير معرّف، ومفاتيح
  بطاقات الرئيسية (`HomeRouteKeys`) ومفاتيح شاشات المساعدة كلها
  تقود لوجهات مسجلة، وكل وجهة مستضافة لها محتوى في المصنع، وكل
  حوار له إنشاء في `CreateDialog`، وكل إجراء (خروج/إغلاق/تواصل/
  تحديث/تجريبية) له تنفيذ في `ShellWindow.02DialogsTopMenu.cs`.
  لا XAML يتيم: ما لا يُنشأ بـ`new` صريح يُستعمل في markup
  (أقسام العقد، الشريط الجانبي) أو `new()` مستنتج النوع.
- **ألوان حرفية في XAML: صفر عمليًا.** لا Foreground حرفي واحد في
  116 ملفًا؛ الـ16 قيمة حرفية كلها `Transparent` في Setterات.
  في الكود: `Brushes.Transparent/White` فقط في الواجهة (عدا
  المثبّت خارج النطاق وألوان رسم بياني في مصروفات المكتب نصّها من
  رمز الثيم). كل النصوص برموز دلالية DynamicResource.
- لوحتا الثيم: كل رموز النص أبيض نقي `#FFFFFF` في الداكن وأسود
  نقي `#000000` في الفاتح (عدا ما أُصلح في §3)، ونص فوق خلفية
  ملونة/ترويسة أبيض في الوضعين كما تقضي القاعدة.
- جداول الكتابة بلا تظليل متناوب: النمط المركزي وكل الصفحات
  RowBackground = AlternatingRowBackground = UiSurfaceBrush
  (عدا ما أُصلح في §3).
- النصوص الذاكرية/التجريبية في Plan4 والظلي والأسس المهنية
  **موسومة صراحة** في رأس كل صفحة وعند كل زر معاينة («تجريبي
  موسوم — لا يُحفظ»، «قراءة فقط»، «محاكاة»)، والمثال التجريبي في
  GL لا يعمل افتراضيًا. لا نص وهمي يتظاهر بأنه حقيقي وُجد.
- القوائم المنسدلة الفارغة في XAML (178) كلها تُملأ من الكود
  (مباشرة أو بدالة ملء مساعدة)؛ لا تبويب فارغ المحتوى؛ كل نافذة
  XAML باتجاه RTL وعنوان (عدا نافذة التنبيه العابرة، بلا عنوان
  قصدًا).
- الطباعة المركزية سليمة المسار: معاينة `PrintPreviewWindow`
  و`ShellPrintService` يسجلان نجاح/فشل في سجل التدقيق ويفرضان
  صلاحية Print مركزيًا.

## 3) إصلاحات آمنة واضحة نُفذت في هذه المهمة

كلها جراحية، بلا تغيير سلوك مقصود آخر، وتحتاج بناء/تجربة ويندوز
للاعتماد النهائي (§7):

1. **نص الترويسة في الداكن لم يكن أبيض نقيًا**:
   `UiHeaderTextBrush` في اللوحة الداكنة كان `#EAF1FA` —
   صار `#FFFFFF` (`Views/Ui/ThemeService.cs:507`).
2. **رموز نص الحالة فوق الترويسة ابتدائيًا سوداء**:
   `UiPrimary/Success/Warning/DangerOnHeaderBrushColor` في
   `Styles/ShellStyles.xaml` كانت `#000000` رغم أن اللوحتين
   تجعلانها بيضاء — صارت `#FFFFFF`، فلا نص أسود على كحلي قبل
   أول تطبيق للثيم أو في المصمم.
3. **تظليل صفوف متناوب في PostgreSQL**:
   `AlternatingRowBackground` كان `UiSurfaceAltBrush` خلافًا لقاعدة
   جداول بلا تظليل ولبقية الصفحات — صار `UiSurfaceBrush`
   (`Views/Plan4/PostgresContent.xaml:41`).
4. **طباعتان مباشرتان بلا سجل تدقيق**: بيان اتحاد الملاك وكشف
   مقدم خدمة كانا يطبعان بـ`PrintDialog` مباشرة بلا تسجيل في سجل
   تدقيق التصدير والطباعة (بخلاف كل طباعة في البرنامج). أُضيف
   تسجيل نجاح/إلغاء/فشل بالطابعة وعدد النسخ وكود الطرف، وفشل
   التسجيل لا يعطّل الطباعة (`Views/OwnersUnion/OwnersUnionContent.xaml.cs`،
   `Views/ServiceProviders/ServiceProviderContent.xaml.cs`).
   تبقى الطباعة نصًا صافيًا بلا ترويسة/شعار وبلا معاينة — §5-أ.
5. **خروج صفحات التقارير يتجاوز حارس المغادرة**:
   `ReportNavigation.ExitApp` كان يؤكد ثم `ShutdownApplication`
   مباشرة (إغلاق النوافذ ثم Shutdown مجدول قد يسبق حارس
   التغييرات غير المحفوظة). صار داخل الـShell يمر بإجراء
   `ShellRoutes.Exit` المركزي (حارس ثم تأكيد، بلا تأكيد مكرر)،
   وخارجه يبقى السلوك القديم (`Views/ReportNavigation.cs`).
   أزرار خروج مباشرة أخرى باقية — §4-1.
6. **حقل معرّف المكتب في المديولات يعود للافتراضي**:
   كان مملوءًا `office-1` ثابتًا في XAML، فإعادة فتح الصفحة بعد
   تغيير المكتب منها تعرض/تحرر مكتبًا وبوابة تنقل الـShell على
   آخر. صار المنشئ يملؤه بـ`ModuleShellGate.CurrentOfficeId`
   (`Views/Plan4/ModulesContent.xaml.cs:49`).
7. **نص ابتدائي وهمي في تفاصيل مشروع الموقع**: رأس الصفحة كان
   «اسم المشروع / PRJ001» قبل التحميل (ويبقى إن فشل التحميل) —
   صار «جارٍ تحميل المشروع… / —»
   (`Views/SiteManagement/SiteProjectDetailsContent.xaml:22-23`).
8. **تلميح على عنصر معطّل لا يظهر**: مربع «أؤكد التاريخ المقترح»
   في التدفق النقدي معطّل ابتدائيًا وتلميحه يشرح السبب لكن نمط
   CheckBox الضمني بلا ShowOnDisabled — أُضيف صراحة
   (`Views/CashFlowForecastWindowContent.xaml:95`). أُضيف أيضًا
   صراحة لزر تنفيذ ترحيل PostgreSQL وزر «حفظ وإضافة أخرى»
   (النمط الضمني للزر يفعّله أصلًا؛ التكرار صريح لا يضر).
9. **زر عين كلمة المرور بلا تلميح/اسم وصول**: أُضيف
   ToolTip وAutomationProperties.Name (`LoginPage.xaml:203`).

## 4) ملاحظات مصنفة — تحتاج قرارًا أو عملًا أوسع (لم تُصلح)

### أ) خطورة عالية (P1) — سلامة بيانات/خروج

1. **أزرار «الخروج من البرنامج» بإغلاق مباشر** في صفحات مستضافة
   أخرى غير التقارير: النسخ الاحتياطي
   (`Views/BackupRestoreWindow.02CloudSync.cs:307`) وحسابات
   العملاء والموظفون (×2) وملفات Excel وعناصر القوالب ومصروفات
   المكتب وفواتير الشراء ومدفوعات الموردين والموردون والخزينة
   وإدارة المستخدمين — كلها تأكيد ثم `App.ShutdownApplication()`
   بلا حارس مغادرة الـShell الصريح. الإغلاق يمر بـ`OnShellClosing`
   (الحارس) لكن Shutdown المجدول بلا انتظار قد يسبقه؛ يحتاج
   إثباتًا على ويندوز ثم توحيدًا على إجراء الخروج المركزي كما
   في إصلاح §3-5 (مع إزالة التأكيد المكرر من كل مستدعٍ).
2. **وجهات Plan4 التسع + الشركات + استيراد AutoCAD بلا عقد
   اتساخ**: المصنع يغلّفها بـ`Wrap` وحده (لا OnShellRefresh، لا
   dirtySource، لا تنظيف) بخلاف بقية الوجهات. أغلب إجراءات
   Plan4 تحفظ فورًا، لكن إدخالًا مكتوبًا في نموذج ولم يُحفظ بعد
   يضيع صامتًا عند التنقل، بلا سؤال حفظ/تجاهل/بقاء. يحتاج تتبع
   اتساخ لكل صفحة (تصميم، لا إصلاح أعمى).

### ب) متوسطة (P2) — أول مستخدم يتعثر أو يفقد مخرجًا

1. **لا طباعة/تصدير/نسخ أصلًا في وجهات Plan4 التسع والدفتر
   الظلي والأسس المهنية**: لا زر واحد (216 زرًا في Plan4، لا
   طباعة/تصدير/حافظة). قوائم GL وحزمة المجلس ورواتب HR وبيانات
   الاتحاد لا تخرج من صفحاتها. يحتاج قرار مخرج لكل سطح (معاينة
   مركزية + سجل تدقيق) لا زرًا مرتجلًا.
2. **ثغرات سجل تدقيق التصدير** (حفظ ملف بلا تسجيل، بخلاف
   الطباعة المركزية): تصدير أمر التغيير PDF/Excel
   (`ChangeOrderWindow` + خدمته)، قالب الجدول الزمني (موضعان)،
   نسخة تقرير تسليم Snag، تصدير محادثة المساعد، حفظ مسودة
   الفاتورة الإلكترونية JSON، تنزيل مرفق موظف، تنزيل مرفق غير
   آمن. النسخ الاحتياطي ونقل قاعدة البيانات خارج نطاق سجل
   التصدير ظاهريًا (لهما تدقيقهما) — يُحسم بقرار. الحل الأصح
   مساعد تسجيل واحد يستعمله كل SaveFileDialog.
3. **طباعتا اتحاد الملاك/مقدم خدمة نص صافي بلا معاينة ولا
   ترويسة مكتب/شعار/ترقيم صفحات** (سُجلتا في التدقيق بإصلاح
   §3-4 وبقي الشكل). توحيدهما على معاينة الطباعة المركزية
   قرار شكل مستند.
4. **وجهات لا يجدها أول مستخدم إلا بالبحث**: الأسس المهنية بلا
   أي مدخل وارد خارج السجل/المصنع (بحث الـShell فقط)، والدفتر
   الظلي من زر داخلها + البحث. بقية بلا-شريط لها مداخل حقيقية
   (تبويبات مركز التقارير بقرار موثق في ReportSurfaceCatalog،
   روابط عميقة، قائمة علوية). إظهار في الشريط يمس الصورة
   المعتمدة — قرار مالك.
5. **المساعدة لا تغطي الأقسام الجديدة**: 24 موضوعًا، لا موضوع
   لاتحاد الملاك أو مقدم خدمة أو المستندات والانتهاءات أو
   الشركات أو أي وجهة Plan4/الظلي/الأسس. أول مستخدم يفتح
   المساعدة عن قسم جديد لا يجد شيئًا.

### ج) منخفضة (P3) — وضوح/اكتشاف

1. **خيارات تحديث ميتة معروضة في الإعدادات** (مصدر/رابط/قناة
   Beta): معطّلة وموسومة صراحة «غير مفعّلة بعد ولا تُحفظ» فلا
   خداع، لكنها تشغل أول مستخدم. حذفها أو تنفيذها قرار منتج؛
   أسماؤها قد تكون مربوطة باختبارات.
2. **عناوين أزرار مكررة داخل الصفحة**: الإعدادات 15×«اختيار
   ملف» و15×«مسح» (سياقها صف القالب)، واستيراد AutoCAD
   5×«احسب» و6×«أضف للمقايسة» (سياقها الحاسبة/التبويب).
   تعمل، لكن قارئ الشاشة والبحث البصري يتعثران؛ تسمية بالسياق
   أو AutomationProperties.Name مميز لكل منها.
3. **قيم مملوءة مسبقًا قد تُقرأ بيانات**: أسعار حاسبات AutoCAD
   (طوبة 3ج، أسمنت 220، رمل 300...) وافتراضيات Plan4 الرقمية
   (منفذ 5432، بحث triplea، احتجاز مستخلص 5٪). هي افتراضيات
   عمل معقولة لكن بلا وسم «افتراضي قابل للتعديل» عند بعضها؛
   خطرها أن تُحفظ كما هي ظنًا أنها من المكتب.
4. **نصوص إنجليزية صرفة محدودة**: أوضاع SSL في PostgreSQL
   (VerifyFull/Require/...) وزر CRM في الأسس — مفهومة لفني،
   غامضة لأول مستخدم عربي؛ شرح عربي بجانبها يكفي.
5. **ازدواجية اتحاد الملاك**: وجهتان («اتحاد الملاك» في
   الحسابات و«اتحاد الملاك — قسم كامل» في Plan4) ببيانات
   وطبقتين؛ الترويسات تشرح الفرق ساكنًا، لكن أول مستخدم قد
   يسجل في واحدة ويبحث في الأخرى. يحتاج إثبات لقطات/تجربة
   ويندوز أن الشرح يُرى فعلًا قبل أي إدخال.

6. **بحث شامل بلا أي زر**: فتح بالنقر المزدوج/Enter وإغلاق
   بـEsc أو X النافذة، مشروح في نص الحوار نفسه. يعمل، لكن أول
   مستخدم بالفأرة فقط قد لا يخمّن النقر المزدوج؛ زر «فتح»
   و«إغلاق» صريحان أأمن.

## 5) جدول الوجهات صفحة صفحة (67)

عدد الأزرار من XAML المحتوى وحده (أزرار الكود/القوالب/الحوارات
الفرعية فوقه). «—» في الظهور = بلا شريط جانبي (بحث/رابط عميق/
تبويب/قائمة علوية بحسب §4-ب-4).

| الوجهة | المفتاح | النوع | شريط | المحتوى | ملف XAML | أزرار |
|---|---|---|---|---|---|---|

| الرئيسية | `Home` | Hosted | نعم | HomeContentControl | `HomeContentControl.xaml` | 5 |
| الإشعارات | `Notifications` | Hosted | — | NotificationsPage | `NotificationsPage.xaml` | 16 |
| بحث شامل | `GlobalSearch` | Dialog | — | GlobalSearchWindow | `Views/GlobalSearchWindow.xaml` | — |
| المساعدة | `Help` | Dialog | — | HelpWindowContent | `Views/HelpWindowContent.xaml` | 1 |
| حسابات العملاء | `ClientAccounts` | Hosted | نعم | AccountsContent | `AccountsContent.xaml` | 18 |
| إدارة العملاء | `Clients` | Hosted | نعم | ClientsPageContent | `ClientsPageContent.xaml` | 11 |
| ملخص أرصدة العملاء | `ClientBalances` | Hosted | نعم | ClientsSummaryPageContent | `ClientsSummaryPageContent.xaml` | 2 |
| العقود المهنية | `Contracts` | Hosted | نعم | ProfessionalContractsPage | `ProfessionalContractsPage.xaml` | 10 |
| متابعة المعاملات | `Workflow` | Hosted | نعم | WorkflowDashboardContent | `Views/Workflow/WorkflowDashboardContent.xaml` | 8 |
| ملفات Excel للعميل | `ClientExcelFiles` | Hosted | — | ExcelFilesPageContent | `ExcelFilesPageContent.xaml` | 18 |
| متابعة المواقع | `Sites` | Hosted | نعم | SiteManagementContent | `Views/SiteManagement/SiteManagementContent.xaml` | 7 |
| قائمة المهام | `Todo` | Hosted | نعم | TodoPage | `TodoPage.xaml` | 13 |
| استيراد AutoCAD | `AutoCadImport` | Hosted | نعم | AutoCADImportPage | `AutoCADImportPage.xaml` | 35 |
| تفاصيل مشروع الموقع | `SiteProject` | Hosted | — | SiteProjectDetailsContent | `Views/SiteManagement/SiteProjectDetailsContent.xaml` | 42 |
| قوالب مراحل المواقع | `SiteTemplates` | Hosted | — | SiteTemplatesContent | `Views/SiteManagement/SiteTemplatesContent.xaml` | 3 |
| تفاصيل المعاملة | `WorkflowDetails` | Hosted | — | WorkflowDetailsContent | `Views/Workflow/WorkflowDetailsContent.xaml` | 14 |
| الخزينة | `Treasury` | Hosted | نعم | TreasuryPage | `TreasuryPage.xaml` | 8 |
| الموردون والمقاولون | `Suppliers` | Hosted | نعم | SuppliersContent | `SuppliersContent.xaml` | 8 |
| مقدم خدمة | `ServiceProvider` | Hosted | نعم | ServiceProviderContent | `Views/ServiceProviders/ServiceProviderContent.xaml` | 8 |
| فواتير الشراء | `PurchaseInvoices` | Hosted | نعم | PurchaseInvoicesContent | `PurchaseInvoicesContent.xaml` | 18 |
| مدفوعات الموردين | `SupplierPayments` | Hosted | نعم | SupplierPaymentsContent | `SupplierPaymentsContent.xaml` | 12 |
| كشف حساب المورد | `SupplierStatement` | Hosted | — | SupplierAccountStatementContent | `SupplierAccountStatementContent.xaml` | 7 |
| مصروفات المكتب | `OfficeExpenses` | Hosted | نعم | OfficeAccountsContent | `OfficeAccountsContent.xaml` | 14 |
| اتحاد الملاك | `OwnersUnion` | Hosted | نعم | OwnersUnionContent | `Views/OwnersUnion/OwnersUnionContent.xaml` | 15 |
| عروض الموردين | `SupplierQuotes` | Hosted | — | SupplierQuotesContent (واجهة بالكود، 10/9 أزرار) | — | — |
| مركز التقارير | `ReportsCenter` | Hosted | نعم | ReportsCenterWindowContent | `Views/ReportsCenterWindowContent.xaml` | 3 |
| لوحة المعلومات | `Dashboard` | Hosted | نعم | DashboardPageContent | `DashboardPageContent.xaml` | 13 |
| التقارير المتقدمة | `AdvancedReports` | Hosted | — | AdvancedReportsWindowContent | `Views/AdvancedReportsWindowContent.xaml` | 6 |
| تقرير مخصص | `CustomReport` | Hosted | — | CustomReportWindowContent | `Views/CustomReportWindowContent.xaml` | 10 |
| تقارير الخزينة | `TreasuryReports` | Hosted | — | TreasuryReportsPageContent | `Views/TreasuryReportsPageContent.xaml` | 17 |
| سجل حركات الخزينة | `TreasuryHistory` | Hosted | — | TreasuryHistoryContent | `TreasuryHistoryContent.xaml` | 7 |
| التدفق النقدي المتوقع | `CashFlowForecast` | Hosted | — | CashFlowForecastWindowContent | `Views/CashFlowForecastWindowContent.xaml` | 5 |
| تقارير المواقع | `SiteReports` | Hosted | — | SiteReportsContent | `Views/SiteManagement/SiteReportsContent.xaml` | 6 |
| سجل تدقيق التصدير والطباعة | `ExportAudit` | Hosted | — | ExportAuditWindowContent | `Views/ExportAuditWindowContent.xaml` | 5 |
| سجل التدقيق | `AuditTrail` | Hosted | — | AuditTrailWindowContent | `Views/AuditTrailWindowContent.xaml` | 9 |
| الدفتر الظلّي والإقفال | `ShadowLedger` | Hosted | — | ShadowLedgerContent | `Views/Accounting/ShadowLedgerContent.xaml` | 3 |
| الأسس المهنية — قراءة ومسودات | `ProfessionalDrafts` | Hosted | — | ProfessionalDraftsContent | `Views/ProfessionalDrafts/ProfessionalDraftsContent.xaml` | 26 |
| إدارة الموظفين | `Employees` | Hosted | نعم | EmployeesPageContent | `EmployeesPageContent.xaml` | 22 |
| الشركاء وتوزيع الأرباح | `Partners` | Hosted | نعم | PartnersContent | `PartnersContent.xaml` | 14 |
| إدارة المستخدمين | `Users` | Hosted | نعم | UserManagementPageContent | `UserManagementPageContent.xaml` | 8 |
| النسخ الاحتياطي | `Backup` | Hosted | نعم | BackupRestoreWindowContent | `Views/BackupRestoreWindowContent.xaml` | 25 |
| المساعد الذكي | `AiChat` | Hosted | نعم | AIChatPage | `AIChatPage.xaml` | 23 |
| المستندات والانتهاءات | `DocumentExpiries` | Hosted | نعم | DocumentExpiriesContent (واجهة بالكود، 10/9 أزرار) | — | — |
| الإعدادات | `Settings` | Hosted | نعم | SettingsPage | `SettingsPage.xaml` | 46 |
| أسعار الخامات والتسعير | `MaterialPrices` | Hosted | نعم | MaterialPricesPage | `MaterialPricesPage.xaml` | 7 |
| إدارة المهندسين | `ManageEngineers` | Hosted | نعم | ManageEngineersPage | `ManageEngineersPage.xaml` | 8 |
| تكاليف التراخيص | `ManageLicenseCosts` | Hosted | نعم | ManageLicenseCostsPage | `ManageLicenseCostsPage.xaml` | 19 |
| نماذج العملاء | `ManageClientModels` | Hosted | نعم | ManageClientModelsPage | `ManageClientModelsPage.xaml` | 7 |
| عناصر القوالب | `ManageTemplatePlaceholders` | Hosted | نعم | ManageTemplatePlaceholdersPage | `ManageTemplatePlaceholdersPage.xaml` | 13 |
| إعدادات المساعد الذكي | `AiSettings` | Dialog | نعم | AISettingsWindowContent | `Views/Settings/AISettingsWindowContent.xaml` | 3 |
| تعارضات المزامنة | `MergeConflicts` | Dialog | — | MergeConflictsWindowContent | `Views/MergeConflictsWindowContent.xaml` | 1 |
| الشركات والمكاتب | `Companies` | Hosted | — | CompaniesPage | `Views/CompaniesPage.xaml` | 6 |
| المحاسبة العامة GL | `Plan4Gl` | Hosted | نعم | GlContent | `Views/Plan4/GlContent.xaml` | 12 |
| اتحاد الملاك — قسم كامل | `Plan4Owners` | Hosted | نعم | OwnersUnionSectionContent | `Views/Plan4/OwnersUnionSectionContent.xaml` | 48 |
| CRM وعميل 360 | `Plan4Crm` | Hosted | نعم | CrmContent | `Views/Plan4/CrmContent.xaml` | 8 |
| الامتثال ETA والضرائب | `Plan4Compliance` | Hosted | نعم | ComplianceContent | `Views/Plan4/ComplianceContent.xaml` | 20 |
| الموارد البشرية والشركاء | `Plan4Hr` | Hosted | نعم | HrPartnersContent | `Views/Plan4/HrPartnersContent.xaml` | 39 |
| ضبط الموقع والرسومات | `Plan4Site` | Hosted | نعم | SiteControlContent | `Views/Plan4/SiteControlContent.xaml` | 36 |
| الرقابة المالية والتسوية | `Plan4Finance` | Hosted | نعم | FinanceControlContent | `Views/Plan4/FinanceControlContent.xaml` | 29 |
| المديولات والطرف الموحد | `Plan4Modules` | Hosted | نعم | ModulesContent | `Views/Plan4/ModulesContent.xaml` | 19 |
| PostgreSQL والترحيل | `Plan4Postgres` | Hosted | نعم | PostgresContent | `Views/Plan4/PostgresContent.xaml` | 5 |
| حول البرنامج | `About` | Dialog | — | AboutWindowContent | `AboutWindowContent.xaml` | 1 |
| فحص التحديثات | `UpdateCheck` | Action | — | إجراء قائمة | — | — |
| النسخة التجريبية | `TrialCopy` | Action | — | إجراء قائمة | — | — |
| التواصل والإبلاغ | `Contact` | Action | — | إجراء قائمة | — | — |
| تسجيل الخروج | `Logout` | Action | — | إجراء قائمة | — | — |
| إغلاق البرنامج | `Exit` | Action | — | إجراء قائمة | — | — |

## 6) ما لم يُفحص ساكنًا (حدود المراجعة)

- التباين الفعلي على الشاشة، قصّ النصوص العربية، ترتيب RTL
  البصري، أحجام النوافذ/التمرير، وسرعة فتح الصفحات: لا تُحسم
  من XAML.
- سلوك المعالجات عند التشغيل (استثناءات، صلاحيات أدوار، بيانات
  فارغة/كبيرة): فُحص وجودها وربطها لا تنفيذها.
- الحوارات الفرعية من كل صفحة (نماذج إضافة/تعديل): دخلت في
  عدّ الأزرار والألوان والنصوص لأن XAMLها ضمن الـ116، لكن
  مسارات فتحها من كل زر لم تُتتبع تنفيذيًا.

## 7) ما يحتاج ويندوز/لقطات قبل اعتماد المهمة 83

1. بناء win-x64 نظيف (لم يُبنَ هنا بقيد المهمة) وتشغيل على
   قاعدة تجريبية معزولة، ثم لقطات فاتح/داكن لكل مجموعة وجهات
   (67 وجهة؛ على الأقل ممثل لكل مجموعة + وجهات Plan4 التسع
   + الظلي/الأسس) للتحقق من: أبيض/أسود نقي فعليًا، لا قصّ،
   جداول بلا تظليل، ترويسات لا تخفي نصًا.
2. إثبات إصلاحات §3 بصريًا/سلوكيًا: نص ترويسة داكن، حالة فوق
   ترويسة، جدول PostgreSQL، تلميح مربع التدفق المعطّل، رأس
   تفاصيل المشروع أثناء التحميل، حقل مكتب المديولات بعد تغيير
   المكتب وإعادة الفتح.
3. طباعة بيان اتحاد الملاك وكشف مقدم خدمة على طابعة/‏PDF
   فعليًا: شكل المستند، ووصول سطور النجاح/الإلغاء لسجل تدقيق
   التصدير والطباعة وفتحها من وجهته.
4. خروج من صفحة تقارير ومن صفحة خروج مباشر (§4-أ-1) مع
   تغييرات غير محفوظة: هل يظهر حارس المغادرة ويُحترم اختيار
   «البقاء» فعلًا، أم يسبقه الإغلاق؟
5. تنقل بعيدًا عن صفحة Plan4 بنموذج مملوء غير محفوظ (§4-أ-2):
   تأكيد فقدان الإدخال صامتًا من عدمه لكل صفحة.
6. أول مستخدم حقيقي على النسخة التجريبية: إيجاد الأسس المهنية/
   الظلي، التمييز بين وجهتي اتحاد الملاك، وفهم وسوم
   التجريبي/الذاكري قبل الإدخال — لقطات + ملاحظات، لا انطباع
   من الكود.

## 8) ملفات لمستها هذه المهمة

- إصلاحات: `Views/Ui/ThemeService.cs`، `Styles/ShellStyles.xaml`،
  `Views/Plan4/PostgresContent.xaml`،
  `Views/OwnersUnion/OwnersUnionContent.xaml.cs`،
  `Views/ServiceProviders/ServiceProviderContent.xaml.cs`،
  `Views/ReportNavigation.cs`، `Views/Plan4/ModulesContent.xaml.cs`،
  `Views/SiteManagement/SiteProjectDetailsContent.xaml`،
  `Views/CashFlowForecastWindowContent.xaml`،
  `OfficeAccountsContent.xaml`، `LoginPage.xaml`.
- توثيق: هذا الملف `docs/PLAN4-83-FIRST-USER-STATIC-REVIEW.md`.
- لم يُبنَ المشروع ولم تُلمس بيانات ولم يُنشر شيء. الشجرة كانت
  متسخة قبل المهمة (موجات Plan4) فلا يُنسب كل diff فيها لهذه
  المهمة؛ الإصلاحات أعلاه هي وحدها منها.
