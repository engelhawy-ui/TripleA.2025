> **تحديث 2026-12-26 — إزالة الشكل الكلاسيكي:** أُلغي الشكل الكلاسيكي
> كاملًا بأمر الباشمهندس: لا `HomePage` ولا `SidebarControl` ولا
> أغلفة نوافذ لوجهات مستضافة ولا احتياطي تنقل كلاسيكي. كل وجهة
> رئيسية مستضافة داخل Shell، والحوارات المركزة والطباعة باقية.
> ما يلي عقد/جرد تاريخي لمرحلة التحويل؛ أي ذكر فيه لغلاف أو
> احتياطي كلاسيكي لم يعد يصف الكود الحالي.

# عقد توصيل W6 مع Shell (RouteRequested + حارس المغادرة)

نطاق W6: التقارير وExcel والنسخ/الاستعادة والتعارضات والمساعدة وحول
وAI والموظفون والمستخدمون والإعدادات وفروعها وعناصر القوالب.
هذا العقد يصف ما يوفره محتوى W6 المستضاف وما يجب أن يفعله W1
(المصنع/السجل/خدمة التنقل) لتشغيله. ملفات W1
(`Services/Navigation/*`، `Views/Shell/*`، `App.xaml*`، `Styles/*`)
لم تُلمس في هذا الفرع.

## 1) شكل طلب المسار RouteRequested

كل محتوى/صفحة في نطاق W6 يرفع الحدث نفسه:

```csharp
public event EventHandler<HomeRouteRequest>? RouteRequested;
```

- النوع `HomeRouteRequest` قائم أصلًا في `Services/HomeDashboardService.cs`
  وتستخدمه الرئيسية والبحث الشامل، فلا عقد موازٍ:
  `HomeRouteRequest(string RouteKey, IReadOnlyDictionary<string,string>? Parameters = null)`.
- `RouteKey` مفتاح ثابت من `ShellRoutes` (لا مفاتيح مخترعة).
- `Parameters` قاموس نصي أو `null` عند غياب المعاملات.
- مفاتيح المعاملات المستخدمة فعليًا من W6:
  `clientId` (رجوع Excel للعملاء)، وبقية المعاملات الواردة تُقرأ
  بمفاتيح `ShellParameterKeys`: `employeeId`، `clientId`، `intent`،
  `section`، إضافة لمفتاح نصي واحد موثق هنا: `dbPath` لتعارضات
  المزامنة (ليس في `ShellParameterKeys`).
- يُرفع الطلب فقط عند الاستضافة داخل Shell ووجود مشترك. بلا مشترك
  يبقى السلوك الكلاسيكي حرفيًا: نافذة تُفتح/تُغلق كما قبل، أو إطار
  الإعدادات، أو `SettingsHomeNavigation.GoHome`، أو callback المساعدة.
  عند وجود مشترك لا تُبنى النافذة الكلاسيكية أصلًا.
- الحوارات تبقى نوافذ ولا تتحول لطلبات مسار: معاينة/طباعة التقارير
  والقوالب، منتقيات الملفات/المجلدات، إعدادات AI، تعارضات المزامنة
  كحوار قرار، المساعدة، حول، إضافة حركة خزينة، التقرير المخصص
  كحوار من تقارير الخزينة، مسودة رواتب/مرفقات الموظفين، بند التدفق
  اليدوي وتصديره، تأكيدات الحذف/الخروج/الاستعادة.

## 2) سطح المحتوى المستضاف

محتوى `UserControl` يرث `ReportsAdminContentBase`، وصفحات الإعدادات
وAIChat تبقى `Page` وتفوّض بالتركيب إلى `ReportsAdminContentBehavior`
بنفس السطح:

- `IsShellHosted` — إخفاء الكروم المكرر فقط عند الاستضافة. شبكة
  أمان: عند `Loaded` إن كانت النافذة الحاملة هي
  `SimpleAccountingAppNew.Views.Shell.ShellWindow` بالاسم الكامل
  يُفعَّل تلقائيًا ولو نسي المصنع العلم.
- `OnShellInitialize(NavigationParameters)` — تفعيل الاستضافة
  وتطبيق المعاملات.
- `OnShellRefresh(NavigationParameters)` — تطبيق المعاملات ثم
  `RefreshOnActivate()`. تغيير المعامل على نسخة معاد استخدامها
  يحدّث الشاشة (موظف/عميل Excel/قسم إعدادات/مسار تعارضات).
- `OnShellDispose()` / `Cleanup()` — تنظيف نهائي مرة واحدة فقط:
  فك تتبع الاتساخ والاشتراكات وتنظيف الشاشة. لا تنظيف عند
  `Unloaded` أبدًا، ولا تصريف للسياق المشترك مستضافًا؛ السياق
  المشترك يُقرأ عند كل استعمال (`DbContextManager.GetSharedContext()`)
  فلا يُصرَّف تحت صفحة تالية بُنيت أصلًا.
- حارس مغادرة كامل `IShellDirtySource : IUnsavedChangesSource`:
  `HasUnsavedChanges`، `UnsavedChangesTitle`،
  `SaveUnsavedChangesAsync()` يعيد نتيجة مسار الحفظ الحقيقي
  (لا نجاح مدّعى)، `DiscardUnsavedChanges()` بمسار إلغاء الشاشة
  القائم، و`ConfirmLeaveAsync(owner)` بالحوار المركزي
  حفظ/تجاهل/بقاء. يستدعي W1 إما `ConfirmLeaveAsync` أو الحارس
  المركزي بالمصدر، لا الاثنين، حتى لا يُسأل المستخدم مرتين.
- لا يُسجَّل المحتوى المستضاف على نافذة Shell أبدًا؛ تسجيل حارس
  الإغلاق الكلاسيكي على نافذة الغلاف المستقلة فقط.

## 3) جدول مسارات W6

| routeKey | المحتوى | معاملات/intent | صلاحية فتح | اتساخ: عنوان/حفظ/تجاهل | طلبات صادرة |
|---|---|---|---|---|---|
| `reports-center` | `ReportsCenterWindowContent` | — | ViewReports | نظيف | أهدافه العشرة + `home` |
| `advanced-reports` | `AdvancedReportsWindowContent` | — | ViewReports (بوابة داخلية جديدة مطابقة للمسار) | نظيف | `reports-center`، `home` |
| `custom-report` | `CustomReportWindowContent` | — | ViewReports | «التقرير المخصص»: حفظ=إنشاء بالفلاتر، تجاهل=مسح للافتراضي | `reports-center`، `home` |
| `treasury-reports` | `TreasuryReportsPageContent` | — | ViewReports (بوابة داخلية جديدة) | نظيف | `reports-center`، `home`، `treasury-history` |
| `cashflow-forecast` | `CashFlowForecastWindowContent` (مستخرج جديد) | — | ViewReports + ViewFinancialRecords مركبة كالخدمة | «ضبط بند التدفق النقدي»: حفظ=حفظ الضبط بلا استبعاد، تجاهل=إعادة تعبئة البند | — |
| `export-audit` | `ExportAuditWindowContent` (مستخرج جديد) | — | ViewExportAudit | نظيف | `home` |
| `audit-trail` | `AuditTrailWindowContent` (مستخرج جديد) | — | ViewExportAudit | نظيف | `home`، `export-audit` |
| `client-excel-files` | `ExcelFilesPageContent(clientId)` | `clientId` إلزامي، تغييره يحدّث الاسم/القوالب/الطابعات | ViewFinancialRecords | نظيف | `home`، `clients` بمعامل `clientId` |
| `employees` | `EmployeesPageContent(employeeId?)` | `employeeId` يحدد موظفًا، `intent=add` يبدأ إضافة بصلاحيتها وبلا دهس تعديل | ViewEmployeeAttachments للفتح، ManageEmployees للإدارة | «بيانات الموظف»: حفظ/تجاهل القائمان، والتتبع على المحتوى نفسه داخل Shell | `home` |
| `users` | `UserManagementPageContent` | — | ManageUsers | «بيانات المستخدم»: حفظ بمسار الزر، تجاهل=إلغاء | `home` |
| `backup` | `BackupRestoreWindowContent` | — | Backup (استعادة Restore داخلها) | نظيف | `home` |
| `merge-conflicts` | `MergeConflictsWindowContent(dbPath)` | `dbPath` نصي، تغييره يعيد القراءة | ManageSettings في المسار؛ بلا بوابة داخلية جديدة (شارة الرئيسية تفتحه بلا فحص قائم — لم تتغير دلالته) | نظيف (حوار قرار) | — |
| `help` | `HelpWindowContent(openScreen)` | callback مفتاح قديم يترجمه W1 | View، موضوعات مرشحة بالدور | نظيف (حوار) | callback قائم |
| `about` | `AboutWindowContent` | — | View | نظيف (حوار) | — |
| `ai-chat` | `AIChatPage` (Page) | — | ViewFinancialRecords | «المساعد الذكي»: مسودة/مرفقات/طلب جارٍ؛ الحفظ لا يدّعي حفظ مسودة بلا إرسال فيعيد false مع سبب عربي، التجاهل يلغي الطلب ويمسح المسودة والمرفقات | `home`؛ إعدادات AI حوار |
| `settings` | `SettingsPage(scrollToCloudSync)` (Page) | `section=cloudSync` تمرير وإبراز بطاقة المزامنة؛ `section` باسم فرعية (`manage-engineers`/`manage-license-costs`/`material-prices`/`manage-client-models`/`manage-template-placeholders`) يفتحها داخل الإطار | ManageSettings | «الإعدادات» شاملًا الفرعية المفتوحة: حفظ/تجاهل يشملانها بمسارها | فرعياتها الخمس، `home` |
| `manage-engineers` | `ManageEngineersPage` (Page) | — | ManageSettings | «بيانات المهندس»: حفظ بمسار الزر، تجاهل=استرجاع المعدّل+تصفير نموذج | `settings` |
| `manage-license-costs` | `ManageLicenseCostsPage` (Page) | — | ManageSettings | «تكاليف التراخيص»: حفظ بحسب النموذج المفتوح (سعر/مدينة/نشاط/استرشادية)، تجاهل=إعادة تحميل الكل | `settings` |
| `material-prices` | `MaterialPricesPage` (Page) | — | ManageSettings | «أسعار الخامات»: حفظ تعديل خامة محددة؛ كميات الحاسبة وحدها لا تُحفظ فيعيد الحفظ false مع سبب، التجاهل يصفّر الكميات ويعيد التحميل | `home` |
| `manage-client-models` | `ManageClientModelsPage` (Page) | — | ManageSettings | «نموذج العميل»: حفظ بمسار الزر، تجاهل=تصفير نموذج | `settings` |
| `manage-template-placeholders` | `ManageTemplatePlaceholdersPage` (Page) | — | ManageSettings | «عناصر القوالب»: حفظ المحرر، تجاهل=إنهاء التحرير | `settings`، `home` |
| `ai-settings` | `AISettingsWindowContent` | — | ManageSettings | «إعدادات المساعد الذكي»: حفظ المفتاح، تجاهل=إعادة تحميل المحفوظ (حوار) | — |

تحديث عند التفعيل (`RefreshOnActivate`) لكل شاشة يعيد قراءة
بياناتها/أقسام صلاحيتها دون دهس تعديل متسخ، وبوابة الصلاحية تُفحص
عند كل `Loaded` لا أول مرة فقط حتى يُحترم تغير الدور عند إعادة
الاستضافة؛ مستضافًا يُستبدل المحتوى برسالة عربية ولا يُغلق Shell،
وكلاسيكيًا تحذير وإغلاق الغلاف كما قبل. إن رُفض ثم صار الدور
مسموحًا فالمحتوى المستبدل لا يُستعاد تلقائيًا — يلزم نسخة جديدة.

## 4) ما يجب أن يفعله W1 — نُفّذ في W1-final (2026-12-26)

1. الاشتراك في `RouteRequested` لكل محتوى/صفحة W6 وتمرير الطلب
   لتنقل Shell (نفس مسار `NavigateHomeRouteAsync` القائم)، إضافة
   للاشتراك القائم في `WindowNavigationRequested`/`CloseRequested`.
2. تمرير `dirtySource` = المحتوى/الصفحة نفسها لكل مصدر اتساخ،
   لا الاكتفاء بـ`hasUnsavedChanges` للصفحات (الإعدادات وAIChat
   وعناصر القوالب والفرعيات الأربع)، حتى يعرض الحارس
   حفظ/تجاهل/بقاء لا تجاهل/بقاء فقط.
3. تمرير cleanup/`OnShellDispose` للإعدادات وAIChat وعناصر
   القوالب والفرعيات، واستدعاؤه عند الإزالة النهائية فقط بعد
   نجاح تفعيل الوجهة الجديدة.
4. استدعاء `OnShellRefresh(parameters)` عند إعادة التفعيل وتغير
   المعامل وعند `AlreadyThere` بنية أو قسم
   (`intent=add` للموظفين، `section=cloudSync` للإعدادات).
5. تحويل `cashflow-forecast` و`export-audit` و`audit-trail` من
   `LegacyWindow` إلى `Hosted` وبناؤها في المصنع من أنواع
   المحتوى المستخرجة، وإضافة الأنواع الجديدة (والمساعدة/حول/
   إعدادات AI/التعارضات/فرعيات الإعدادات) إلى
   `WrapExistingContent`/`RouteKeyForContent`/`ReadyContentOf`.
6. عدم استدعاء `ConfirmLeaveAsync` والحارس المركزي معًا، وعدم
   تسجيل أي محتوى W6 على نافذة Shell.

## 5) ما بقي مصنفًا ولم تتغير دلالته

- ربط W1 في W1-final: `RouteRequested` مشترك فيه لكل
  محتوى/صفحة W6، وdirtySource/OnShellDispose ممرران
  للإعدادات وAIChat وعناصر القوالب والفرعيات، وقُلبت
  CashFlow/التدقيقان إلى Hosted بمحتواهما المستخرج،
  و`OnShellRefresh` بالمعاملات عند التفعيل وتغير المعامل
  و«أنت هنا» بنية/قسم. الحوارات (مساعدة/حول/إعدادات
  AI/تعارضات) في WrapExistingContent/RouteKeyForContent/
  ReadyContentOf وتبقى حوارات بنافذتها نفسها عند الاعتراض.
- Dashboard خارج استخراج W6؛ يبقى كما هو عند W1.
- مسودة AI غير المرسلة لا حفظ حقيقي لها بلا إرسال أو تخزين
  مسودة جديد؛ الحارس يعلن ذلك ويبقي المستخدم عند اختيار الحفظ.
- تعارضات المزامنة بلا بوابة فتح داخلية جديدة: شارة الرئيسية
  تفتحها بلا فحص ManageSettings قائم، فإضافة بوابة كانت ستغير
  دلالة مسار قائم؛ صلاحية المسار ManageSettings كما هي.
- التقرير المخصص من تقارير الخزينة يبقى حوارًا كما كان.
- رسائل خدمات عربية (`result.Message`، `saveError`، `LastError`)
  ليست `ex.Message` خامًا؛ تبقى كما هي مصنفة. `error: ex.Message`
  داخل سجل تدقيق التصدير ليس عرضًا للمستخدم ويبقى. فرع UNIQUE
  العربي الخاص في عناصر القوالب يبقى، وكشف UNIQUE يقرأ رسالة
  الاستثناء داخليًا فقط ولا يعرضها.
- لا تحقق بصري/طباعة فعلي على Linux؛ Windows CI والاختبار
  الحقيقي على Windows هما الحكم، ولا ادعاء جاهزية نشر.
