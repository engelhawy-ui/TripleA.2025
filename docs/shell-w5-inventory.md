> **تحديث 2026-12-26 — إزالة الشكل الكلاسيكي:** أُلغي الشكل الكلاسيكي
> كاملًا بأمر الباشمهندس: لا `HomePage` ولا `SidebarControl` ولا
> أغلفة نوافذ لوجهات مستضافة ولا احتياطي تنقل كلاسيكي. كل وجهة
> رئيسية مستضافة داخل Shell، والحوارات المركزة والطباعة باقية.
> ما يلي عقد/جرد تاريخي لمرحلة التحويل؛ أي ذكر فيه لغلاف أو
> احتياطي كلاسيكي لم يعد يصف الكود الحالي.

# جرد W5 — الحسابات (Shell conversion)

الأساس: `eb01351` على `ci/shell-w5-accounts`. الجرد من قراءة الكود فقط (لا بناء WPF على Linux: لا `dotnet` والهدف `net8.0-windows10.0.17763.0`)، فلا ادعاء اختبار حي. الصورة المعتمدة: مجموعة «الحسابات» = الخزينة، الموردون والمقاولون، فواتير الشراء، مصروفات المكتب.

## تصنيف الصفحات والنوافذ

| الملف/النوع الحالي | التصنيف | نقطة الدخول الحالية | معاملات التهيئة | الصلاحية |
|---|---|---|---|---|
| `TreasuryWindow` (Window) + `TreasuryPage` (Page داخل Frame) | محتوى مستضاف (الصفحة أصلًا Page) + wrapper | Home/Sidebar/Dashboard/Notifications | لا شيء | لا بوابة دخول في الصفحة؛ الإيداع/السحب/التحويل dialogs |
| `SuppliersPage` (Window) | محتوى مستضاف + wrapper | Home/Sidebar/GlobalSearch/Dashboard/Notifications | `preselectedSupplierId?` | حذف: `AppPermission.Delete` |
| `PurchaseInvoicesPage` (Window) | محتوى مستضاف + wrapper | Home/Sidebar/GlobalSearch؛ من AccountsForm بـ`clientDirect` | `preselectedClientId?`, `clientDirect`, `preselectedInvoiceId?` | حذف Delete؛ تعديل/اعتماد Edit |
| `OfficeAccountsForm` (Window) | محتوى مستضاف + wrapper | Home/Sidebar/GlobalSearch | `preselectedExpenseId?` | شخصي: ViewFinancialRecords؛ رواتب: مدير/محاسب؛ إنشاء/تعديل/حذف Create/Edit/Delete |
| `AccountsForm` (Window) | محتوى مستضاف + wrapper | Home/Sidebar/GlobalSearch/Dashboard/Notifications | `preselectedClientId?` | إنشاء Create؛ حذف Delete؛ تصدير/رابط Export |
| `SupplierPaymentsPage` (Window) | محتوى مستضاف + wrapper | Home/Sidebar | لا شيء | حفظ Create/Edit؛ تكرار Create؛ حذف Delete |
| `SupplierAccountStatementPage` (Window) | محتوى مستضاف + wrapper | Home/Sidebar/Dashboard | لا شيء (اختيار مورد داخلها) | لا بوابة صريحة في الملف |
| `PartnersPage` (Window) | محتوى مستضاف + wrapper | Home/Sidebar؛ من تفاصيل مشروع بمشروع بعينه | `projectId?` | مدير فقط (Admin/Manager)؛ تصدير Export؛ طباعة Print |
| `TreasuryHistoryWindow` (Window) | محتوى مستضاف + wrapper | TreasuryPage (ShowDialog)؛ ReportsCenter/TreasuryReports (W6) | لا شيء | لا بوابة صريحة في الملف |
| `ServiceExpensesWindow` (Window) | **dialog مركّز يبقى** (مصروفات عقد ترخيص بعينه) | ProfessionalContractsPage (ShowDialog) | `licenseContractId`, `contractNumber?` | لا بوابة صريحة في الملف |
| `DirectDeposit/DirectTransfer/DirectWithdrawalWindow` | **dialogs إدخال مركّز تبقى** | TreasuryPage؛ الإيداع أيضًا TreasuryReports (W6) | لا شيء | داخل الحوارات نفسها |
| `EditTransactionWindow` | **dialog يبقى** | AccountsForm | `Transaction` | — |
| `EmployeeCommitmentWindow` | **dialog عرض يبقى** | TreasuryPage | لا شيء | — |

`EmployeesPage`/`UserManagementPage`: ملك W6، لم تُلمس.

## الأزرار والفلاتر والمخرجات (محفوظة كما هي)

- **الخزينة**: أرصدة كاش/بنك/محفظة/عهدة = وارد `ToAccount` − منصرف `FromAccount` لكل حساب (مطابقة نصية لاسم الحساب، والعهدة بـ`Contains`)؛ أزرار إيداع/سحب/تحويل/سجل كامل/تقارير مالية/عهدة موظفين؛ جدول أحدث الحركات؛ مؤقّت ساعة يُنظَّف عند `Unloaded`.
- **الموردون**: بحث نصي، إضافة/تعديل/حذف/حفظ/إلغاء، نموذج (اسم/نوع/هاتف/عنوان/بريد/ضريبي/بنكي/ملاحظات)، dirty guard قائم.
- **فواتير الشراء**: إضافة/تعديل/حذف/بحث، بنود فاتورة، مرفق (رفع/عرض)، اقتراح سعر (تأكيد/تجاهل)، استيراد Excel، حساب إجمالي، تصدير/طباعة فاتورة، اعتماد استلام، dirty guard + اختصارات لوحة مفاتيح (`IKeyboardShortcutHost`).
- **مصروفات المكتب**: تكرار الشهر الماضي، تحديث/طباعة/تصدير، حفظ/حفظ وإضافة أخرى/إلغاء/مسح، فلاتر نوع/سنة/شهر/فئة/بحث، إجمالي الفلتر من `ComputeFilterTotal` نفسه المستخدم في مستند التصدير، رسم فئات. الإجمالي المعروض = إجمالي الفلتر المطبق.
- **حسابات العملاء**: اختيار عميل، نوع معاملة (واردات/مصروفات/تكلفة مشتريات)، طريقة دفع (كاش/محفظة/بنك/عهدة) وموظف للعهدة، إضافة/حفظ وإضافة أخرى/فاتورة خامات دفعها العميل (مفصلة وسريعة)، بحث حركات، تعديل/تكرار/حذف، طباعة كشف وإيصال، واتساب كشف، رابط كشف آمن وإلغاء روابطه، تصدير. الإجماليات: وارد/منصرف/متبقٍّ للعميل المختار من حركاته.
- **مدفوعات الموردين**: إضافة/تعديل/حذف، طباعة كشف وإيصال، تصدير، فلاتر من/إلى تاريخ وأقل مبلغ (تُصفّي الجدول المعروض وقائمة المستحق)، نموذج دفعة (مورد/عميل/فاتورة/طريقة/مبلغ/تاريخ/موظف). إجمالي المستحق وعدد فواتيره معروضان.
- **كشف حساب المورد**: اختيار مورد وفترة وفلتر عميل/مشروع، تطبيق/مسح، طباعة/تصدير/مستخلص. مدين = فواتير، دائن = دفعات، رصيد نهائي = افتتاحي + مدين − دائن.
- **الشركاء**: تبويبات شركاء/عضويات/توزيع؛ إضافة شريك وحفظ أسهم ونموذج جديد، عضوية مشروع، معاينة/تثبيت توزيع (مشروع أو فترة مكتب، بالأسهم أو رأس المال)، مسحوب/تسوية، تقرير عرض/تصدير/طباعة، تحديث، إظهار كل المشروعات عند التهيئة بمشروع. dirty guard قائم.
- **سجل الخزينة**: فلاتر فترة/نوع/حساب/موظف/بحث نصي، تطبيق/مسح، تصدير التقرير (المعروض بعد الفلاتر المطبقة وإجمالياته)، رجوع للخزينة/لمركز التقارير. الإجماليات من `FinancialSummaryService.SummarizeTreasury`.
- **مصروفات خدمة (dialog)**: إضافة/تعديل/حذف/إغلاق، إجمالي ومسترد لعقد بعينه.
- كل صفحة رئيسية تحمل حاليًا SidebarControl مكررًا وأزرار «الرئيسية»/«الخروج من البرنامج» (عدا سجل الخزينة: رجوعان + رئيسية + خروج؛ والشركاء: رئيسية بلا خروج) — تُخفى في وضع الاستضافة فقط، وتبقى في الـwrapper الكلاسيكي.

## عيوب وملاحظات مصنفة (بالأدلة، بلا إصلاح دلالي صامت)

1. **متوسط — كود ميت في AccountsForm**: `CustomClose_Click` و`TitleBar_MouseLeftButtonDown` و`HeaderControl_Loaded` (فارغ) غير مربوطة بأي XAML في النطاق؛ `DragMove`/`Close` بقايا شريط عنوان. تُحذف في التحويل (لا سلوك مرئي).
2. **متوسط — عقود مشتركة مقيدة بـWindow**: `DirtyTracking.Attach(Window,…)`, `UnsavedChangesGuard.Register(Window,…)`, `ConfirmLeaveAsync(Window?)`, `WindowStateService.Navigate(Window?,Window)`, `PermissionService.RequireOrWarn(…,Window?)`, وفحص `window is IKeyboardShortcutHost/ICompanyInfoContainer`. المحتوى المستضاف لا يستطيع تمرير نفسه. الحل المؤقت داخل النطاق: التمرير عبر `Window.GetWindow(this)`، والتسجيل عند `Loaded` على نافذة الاستضافة في الوضع الكلاسيكي فقط، وتمرير الواجهتين من الـwrapper. **طلب عقد W1** أدناه.
3. ~~**منخفض — لا virtualization صريحة**~~ **حُلّ في التحويل**: كل جداول المحتوى المستضاف تحمل `EnableRowVirtualization=True` + `VirtualizingPanel.IsVirtualizing=True` صراحة (تحقق آلي 2026-12-26).
4. **منخفض — أسماء ملفات بمسافات** (`Supplier Payments Page XAML.xaml`) باقية كما هي تجنبًا لكسر مراجع/اختبارات نصية؛ المحتوى الجديد بأسماء نظيفة.
5. **معلومة — لا بوابة صلاحية دخول** في TreasuryPage/SupplierStatement/TreasuryHistory/ServiceExpenses داخل ملفاتها؛ الاعتماد على بوابة نقطة الدخول/القائمة. لم تُغيَّر دلالة صلاحية؛ على W1 فرض صلاحية المسار في السجل المركزي.
6. **معلومة — تكرار**: أزرار رئيسية/خروج وSidebar في 8 صفحات؛ معالجات خروج/رئيسية منسوخة. يزول أثرها بصريًا في الاستضافة؛ حذفها نهائيًا بعد ربط W1 وإلغاء الكلاسيكي.
7. لا أزرار بلا معالج في النطاق (فحص آلي: كل Click/SelectionChanged… في XAML له دالة)، عدا ما في (1).

## حالة التنفيذ (2026-12-26، الكاتب البديل)

- الصفحات التسع مستضافة: 8 محتوى `*Content` (UserControl) + `TreasuryPage` (Page) بوضع `IsHostedInShell`، وwrappers كلاسيكية رفيعة بنفس الأسماء/المعاملات، و`AccountsShellHosting` داخلي (إخفاء chrome، ربط نافذة مرة واحدة، حارس مغادرة). `ServiceExpensesWindow` و`TreasuryWindow` محسومان: الأول dialog مركّز (ShowDialog من عقود التراخيص بعقد بعينه) والثاني wrapper قائم حول Page.
- عيب وُجد وأُصلح أثناء الإكمال (**عالٍ، كان سيكسر البناء**): `TreasuryHistoryContent.xaml` حمل `x:Class` القديم `Views.TreasuryHistoryWindow` وملف Shell كان في namespace الجذر بينما المحتوى في `Views` — كلاسان منفصلان بنفس الاسم. صُحّح الثلاثي (x:Class/namespace/using الـwrapper) وتحقّق آليًا تطابق x:Class مع الكود في 18 ملفًا.
- الاختبارات النصية القائمة (17 ملفًا) أُعيد توجيهها لملفات المحتوى حيث انتقل الكود؛ وأُضيف `ShellW5AccountsHostingTests` (استضافة/صلاحيات/إجماليات/حوارات/constructors). لا بناء WPF على Linux (لا dotnet، الهدف windows) — التحقق محاكاة مصدر آلية، والبناء/الاختبار الفعلي على Windows CI.

## طلبات عقود W1 (دقيقة، للمشرف)

1. سجل مسارات يستهلك محتوى W5: `TreasuryPage` (Page) و`*Content` (UserControl) مع ضبط `IsHostedInShell=true` قبل العرض، وتمرير معاملات التهيئة الحالية نفسها (client/supplier/expense/invoice/project ids) إلى constructors المحتوى.
2. دورة حياة: استدعاء `RefreshData()` عند التفعيل، وسؤال `HasUnsavedChanges`/`ConfirmLeaveAsync()` قبل مغادرة المسار (المحتوى ذو dirty: Suppliers/PurchaseInvoices/Partners؛ الباقي false صراحة)، و`Cleanup()` عند الإزالة النهائية (يفك اشتراكات/سياقات؛ لا يُستدعى عند مجرد إخفاء إن حُفظت الحالة).
3. توسيع `DirtyTracking.Attach` و`UnsavedChangesGuard` لقبول `FrameworkElement`/`IUnsavedChangesSource` بلا Window، حتى يعمل الحارس داخل Shell وعند التنقل الداخلي لا عند إغلاق النافذة فقط.
4. تنقل داخلي بدل `WindowStateService.Navigate(GetWindow(this), new X())` في معالجات «الرئيسية»/الرجوع المخفية استضافيًا (Accounts→PurchaseInvoices clientDirect، Treasury→Reports/History، History→Treasury/ReportsCenter) — حاليًا تبقى كما هي في الكلاسيكي وتُخفى أزرارها في الاستضافة عدا Accounts→PurchaseInvoices التي تفتح نافذة كلاسيكية فوق Shell حتى يتوفر مسار.
5. فرض صلاحية المسار مركزيًا للصفحات بلا بوابة داخلية (بند 5 أعلاه) دون تغيير دلالات الأزرار الداخلية.
