> **تحديث 2026-12-26 — إزالة الشكل الكلاسيكي:** أُلغي الشكل الكلاسيكي
> كاملًا بأمر الباشمهندس: لا `HomePage` ولا `SidebarControl` ولا
> أغلفة نوافذ لوجهات مستضافة ولا احتياطي تنقل كلاسيكي. كل وجهة
> رئيسية مستضافة داخل Shell، والحوارات المركزة والطباعة باقية.
> ما يلي عقد/جرد تاريخي لمرحلة التحويل؛ أي ذكر فيه لغلاف أو
> احتياطي كلاسيكي لم يعد يصف الكود الحالي.

# W3 — العملاء والعقود والتراخيص: جرد وتحويل Shell (موجة أولى)

الأساس `eb01351`. النطاق: صفحات العملاء/العقود/التراخيص فقط.
لا تغيير في منطق حسابات/أتعاب/صلاحيات/مزامنة. الربط بالـShell
عبر route/action keys وعقود W1؛ لا تنقّل موازٍ هنا.

## تصنيف الصفحات

| الصفحة | قبل | التصنيف | بعد الموجة |
|---|---|---|---|
| ClientsPage | Window + Sidebar + رئيسية/خروج | hosted | `ClientsPageContent` (UserControl) + wrapper رقيق `ClientsPage` بنفس الاسم/العقد للمستدعين القائمين |
| ClientsSummaryPage | Window + Sidebar + رئيسية/خروج | hosted | `ClientsSummaryPageContent` + wrapper `ClientsSummaryPage` |
| ProfessionalContractsPage | UserControl + Sidebar + رئيسية/خروج | hosted | UserControl بلا chrome مكرر؛ `ProfessionalContractsWindow` wrapper قائم |
| LicenseContractForm | Window محرر | dialog/editor | يبقى نافذة (ShowDialog، DialogResult، حارس تغييرات) |
| SupervisionContractForm | Window محرر | dialog/editor | يبقى نافذة |
| IndicativeLicenseCostsWindow | Window عرض | dialog | يبقى نافذة |
| ManageClientModelsPage | Page + Sidebar + رئيسية/خروج | hosted (Page) | بلا Sidebar/رئيسية/خروج؛ يبقى Page لعقد `GuardPageOnLoad(Page)` المشترك |
| ManageEngineersPage | Page + Sidebar + رئيسية/خروج | hosted (Page) | مثل أعلاه |
| ManageLicenseCostsPage | Page + Sidebar + رئيسية/خروج | hosted (Page) | مثل أعلاه |
| MaterialPricesPage | Page + رئيسية | hosted (Page) | زر الرئيسية يبقى مؤقتًا: النافذة الحاملة الحالية (NavigateToHostedPage) بلا سايدبار، فهو المخرج الوحيد؛ يُزال مع عقد استضافة W1 |
| AutoCADImportPage | Page + رئيسية/خروج | hosted (Page) | بلا خروج؛ الرئيسية تبقى مؤقتًا لنفس سبب الخامات؛ يبقى Page لعقد `NavigateToHostedPage(Page)` في Sidebar (W1) |

## جرد الأزرار والمداخل (قبل إزالة chrome)

- **العملاء (13 زرًا):** رئيسية، خروج، إضافة عميل، إضافة قطعة لنفس
  العميل، تعديل، حذف، فتح ملف العميل، طباعة ملفات (ينتقل لملفات
  Excel للعميل المحدد)، تكاليف استرشادية (حوار)، استيراد Excel،
  إظهار كلمة مرور البوابة، حفظ، إلغاء. بحث شامل (اسم/كود/قطعة/هاتف،
  تطبيع عربي `GlobalSearchService.MatchesListQuery`)، قائمة عملاء
  يسارًا/تفاصيل يمينًا (RTL)، اختيار عميل يعرض تفاصيله ويقيّد
  الأزرار التابعة. صلاحيات: Viewer ممنوع من الإضافة/الحذف/الاستيراد؛
  إظهار كلمة المرور Admin/Manager/Accountant. حارس تغييرات غير
  محفوظة + اختصارات (حفظ/جديد/بحث/طباعة/إلغاء).
- **ملخص العملاء (4):** رئيسية، خروج، طباعة (معاينة)، تصدير
  (Excel/HTML/PDF/CSV بنفس فلتر/ترتيب الشاشة). بحث عربي مطبّع
  (اسم/كود/قطعة/حي/مجاورة)، إجماليات وارد/منصرف/رصيد على المعروض.
  لا حارس صلاحية داخل الصفحة؛ الوجهة في Sidebar بـViewReports.
- **العقود المهنية (12 زرًا + بطاقتا نوع):** رئيسية، خروج، بطاقة
  عقد إشراف، بطاقة عقد تراخيص (تفتحان المحررين حوارًا)، تعديل،
  طباعة، تصدير Word، تصدير PDF، حذف، أرشفة، تحديث، مصروفات
  الخدمة، ربط دفعة أتعاب، بحث + مسح + عدّاد، إظهار المؤرشفة.
  صلاحيات: Edit للتعديل/الأرشفة، Delete للحذف، Export للتصدير.
  تحميل async مع إلغاء عند المغادرة؛ تحديد مسبق بالمعرف+المصدر
  (ترخيص/إشراف) لأن المعرفات تتكرر بين الجدولين.
- **عقد التراخيص (9) / عقد الإشراف (11):** محرران حواريان؛ تحديث
  من العميل/المهندس، نص افتراضي، حفظ/إلغاء/رجوع (=إغلاق يمر
  بحارس التغييرات)، رئيسية/خروج (chrome قديم داخل محرر — يُترك
  في هذه الموجة حتى لا يتغير سلوك حوار قائم؛ يُزال عند ربط Shell).
  صلاحية Edit عند الحفظ؛ تسجيل الدفعة الأولى في الخزينة (تراخيص).
- **نماذج العملاء (9) / المهندسون (10) / تكاليف التراخيص (21):**
  إدارة داخل الإعدادات (SettingsFrame)، حارس ManageSettings على
  التحميل، رجوع للإعدادات يبقى (تنقّل داخل الإعدادات لا chrome
  Shell). المهندسون: استعراض ختم/توقيع (OpenFileDialog).
  تكاليف التراخيص: أسعار مدينة×نشاط + مدن + أنشطة + تكاليف
  استرشادية (حفظ/استعادة افتراضي تملأ الحقول فقط).
- **أسعار الخامات (7):** بحث، حفظ تعديل، إضافة كخامة جديدة، حذف
  المخصصة، حاسبة استرشادية (حساب/نسخ ملخص/تصفير). ManageSettings.
- **AutoCAD (36):** استعراض/استيراد DWG/DXF، جداول حوائط/خصومات،
  حاسبات طوب/محارة/سيراميك/دهانات/خرسانة، تعرّف رسم، مقايسة
  (تصدير/فاتورة مشتريات/مسح)، حفظ حصر/جلسة/إعدادات. لا حارس
  داخل الصفحة؛ وجهة Sidebar بـCreate.
- **التكاليف الاسترشادية (1):** إغلاق فقط؛ عرض على الشاشة.

## باب عميل واحد

داخل ملكية W3 لا مدخل عميل مكرر بعد إزالة Sidebar/الرئيسية من
المحتوى المستضاف. التكرار القائم خارج الملكية (SidebarControl،
W1): «حسابات العملاء» + «إدارة العملاء» + «ملخص أرصدة العملاء»
ثلاثة أبواب متجاورة. المطلوب من W1: مجموعة واحدة «العملاء»
قابلة للتوسيع في الـShell (إدارة/ملخص/عقود مهنية تحتها)،
وبلا زر عميل ثانٍ في الرئيسية/البحث/الإضافة السريعة إلا كإجراء
(إضافة عميل) لا كباب قائمة.

## عقود مطلوبة من W1 (لا تُخترع هنا)

1. Route registry بمفاتيح مقترحة في `ClientsContractsRoutes`
   (clients, client-balances, contracts, manage-client-models,
   manage-engineers, manage-license-costs, material-prices,
   autocad-import — كما ثبتت في سجل W1)
   مع صلاحيات الوجهات القائمة نفسها (ViewFinancialRecords
   للإدارة/العقود، ViewReports للملخص، ManageSettings
   للنماذج/المهندسين/التكاليف/الخامات، Create لـAutoCAD).
2. استضافة UserControl/Page في محتوى Shell مع تمرير parameters:
   `ClientsPageContent(int? clientId)`،
   `ClientsSummaryPageContent(int? clientId)`،
   `ProfessionalContractsPage(contractId, source, clientId)`.
3. حارس تغييرات للمحتوى المستضاف: `UnsavedChangesGuard.Register`
   و`DirtyTracking.Attach` يأخذان Window فقط؛ المحتوى يسجّل نفسه
   على نافذة الاستضافة عند Loaded، لكن التنقل داخل Shell يحتاج
   إلغاء/استبدال تسجيل المحتوى السابق وConfirmLeave قبل تبديل
   المحتوى (وإلا بقي تسجيل قديم على نافذة Shell).
4. اختصارات لوحة المفاتيح: `KeyboardShortcutService` يبحث عن
   IKeyboardShortcutHost على النافذة؛ الـwrapper يمرّرها، وداخل
   Shell يحتاج توجيهها للمحتوى النشط.
5. `PermissionService.GuardPageOnLoad(Page)` و
   `SidebarControl.NavigateToHostedPage(Page)`: تعميمهما إلى
   FrameworkElement/UserControl يسمح بتحويل Manage*/Material/
   AutoCAD من Page إلى UserControl في موجة لاحقة.
6. طباعة ملفات العميل تنتقل حاليًا بـWindowStateService إلى
   ExcelFilesPage (W6)؛ داخل Shell تصبح route بمعرف العميل.

## عيوب ملحوظة (مصنفة، خارج الإصلاح الآمن هنا ما لم يُذكر)

- متوسط: بطاقتا نوع العقد Border بـMouseDown فقط — لا تركيز ولا
  Enter/Space (أُصلح في هذه الموجة: Focusable + KeyDown).
- متوسط: تحميل العملاء والملخص متزامن في المنشئ (DB على UI
  thread)؛ التحويل async يحتاج إعادة ترتيب تحديد/حارس واختبار
  Windows — لم يُلمس.
- منخفض: رئيسية/خروج داخل محرري العقود الحواريين (chrome قديم).
- منخفض: جدول العقود داخل ScrollViewer بارتفاع ثابت 300 —
  افتراضية الصفوف محدودة بالحاوية؛ يُراجع مع تخطيط Shell.

ملحوظة توافق: wrappers القديمة (ClientsPage/ClientsSummaryPage/
ProfessionalContractsWindow) تحمل SidebarControl في النافذة
القديمة فقط حتى لا يُحبس المستخدم قبل ربط Shell؛ المحتوى
المستضاف نفسه بلا سايدبار/رئيسية/خروج، وداخل Shell لا تُستعمل
الـwrappers أصلًا. صفحات Manage* داخل الإعدادات: ترويسة
الإعدادات تحمل الرئيسية وزر الرجوع يبقى في الصفحة.

## أسطر مصنع W1 المطلوبة بعد الدمج (ShellRouteFactory — W1)

المحتوى جاهز؛ التغيير في مصنع/سجل W1 فقط، لا تنقّل موازٍ هنا:

- `clients` و`client-balances`: من LegacyWindow إلى Hosted،
  وحذف جسر `windowType` لهما من السجل، والمصنع:
  `new ClientsPageContent(parameters.GetInt(ShellParameterKeys.ClientId), parameters.GetString(ShellParameterKeys.Intent) == ShellIntents.Add)`
  و`new ClientsSummaryPageContent(parameters.GetInt(ShellParameterKeys.ClientId))`.
- `contracts` مستضافة أصلًا؛ سطر المصنع يمرر نطاق العميل:
  `new ProfessionalContractsPage(parameters.GetInt(ShellParameterKeys.ContractId), ParseContractSource(parameters), parameters.GetInt(ShellParameterKeys.ClientId))`
  بدل المنشئ القديم بمرجع الرئيسية.
- `ClientsPageContent` يعلن واجهة الحارس القائمة
  `IUnsavedChangesSource` حتى يبقى فرع W3 مستقلًا أخضر قبل
  دمج W1؛ بعد الدمج يقلبها المدير العام إلى `IShellDirtySource`
  (يرثها) أو يتعامل محوّل W1 معها كما هي. الملخص والعقود لا
  يعلنان أيًا منهما لعدم وجود dirty فعلي فيهما.
- intent=add للعملاء محروس بصلاحية Create داخل المحتوى نفسه.
