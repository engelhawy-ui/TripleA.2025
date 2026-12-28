# خريطة المديولات والعقود وحقن التبعيات (DI)

> مسار المديولات بعقود وDI فقط — 2026-12-28. أقل تغيير
> آمن: لا إعادة كتابة واسعة، لا حذف، لا تغيير سلوك قائم،
> لا بيانات حقيقية، لا نشر. حدود الطبقات العامة باقية في
> `docs/ARCHITECTURE-LAYERS.md` وهذه الوثيقة تكملها بحدود
> المديولات وجذر التركيب.

## ما كان قائمًا قبل هذه الموجة (فحص فعلي)

- **سجل مديولات نقي** في `Services/Plan4/Modules/`:
  `ModuleDefinition`/`ModuleRegistry` (مفاتيح وتفعيل لكل
  مكتب وكشف تعارض ذرّي)، `ModuleBoundaries` (حدود بأنواع
  وعقود واجهات وكشف دورات)، `ModuleCatalogSeed` يشتق
  الكتالوج من `ShellRouteRegistry` نفسه بلا قائمة موازية،
  و`ModuleShellGate` ينفذ التفعيل داخل `CanAccess`.
  لكن `Boundaries()` كانت بلا أي عقد واجهة مُصدَّر.
- **عقود متفرقة بلا حاوية**: `IUserNotifier`
  (`Services/Contracts/`، تسجيل ساكن من المضيف)،
  `IDialogService` (`Views/Ui/`، واجهة ساكنة `AppDialogs`)،
  `ITodoService`، `IReportWriter`/`IExportAuditSink`،
  `IDbContextFactory<AppDbContext>` بمصنع `Default` ساكن،
  وعقود بوابة/ETA/Portal داخل أقسامها.
- **لا DI container إطلاقًا**: لا `ServiceCollection` ولا
  تسجيلات؛ الإنشاء `new` مبعثر والمنافذ ساكنة. حزمة
  `Microsoft.Extensions.DependencyInjection` كانت تصل
  متعدية عبر EF Core 9.0.8 فقط.

## ما أُضيف/فُعّل في هذه الموجة

### عقود نواة مختارة (جديدة)

| العقد | مكانه | التنفيذ | ملحوظة حدّ |
|---|---|---|---|
| `IAppLogger` | `Services/Contracts/IAppLogger.cs` | `RotatingAppLogger` (محوّل) | عقد نقي BCL؛ المخرج الموثق لاعتماد الخدمات على تسجيل المضيف |
| `IPermissionChecker` | `Services/IPermissionChecker.cs` | `PermissionChecker` (محوّل) | بجانب تنفيذه لأن `AppPermission` في فضاء الخدمات؛ قراءة فقط فوق المصفوفة الواحدة، بلا حوارات |
| `IExportService` | `Services/Export/IExportService.cs` | `ExportService` القائم | توليد/صيغ/اسم ملف فقط؛ حوار الحفظ WPF خارج العقد قصدًا |

عقود قائمة دخلت الجذر كما هي: `IUserNotifier`،
`IDialogService`، `ITodoService`، `IExportAuditSink`،
`IDbContextFactory<AppDbContext>`.

### جذر التركيب الواحد

`Services/Composition/AppCompositionRoot.cs` (+ محوّلات في
`CoreServiceAdapters.cs`). الحزمة صارت مرجعًا مباشرًا
معلنًا بنفس نسخة EF المتعدية (9.0.8، MIT، إشعارها في
`THIRD-PARTY-NOTICES.txt`) حتى لا ينكسر استعمال مباشر
بتغير تبعية غيره.

| التسجيل | العمر | المصدر |
|---|---|---|
| `IDbContextFactory<AppDbContext>` | Singleton | `AppDbContextFactory.Default` القائم نفسه |
| `IAppLogger` | Singleton | محوّل فوق السجل المدوّر الواحد |
| `IPermissionChecker` | Singleton | محوّل فوق مصفوفة الصلاحيات الواحدة |
| `IExportAuditSink` | Singleton | `ExportAuditLog.DefaultSink` القائم |
| `IExportService` | Transient | `ExportService` بمصرف ومسجّل محقونين (نفس الوجهتين القائمتين) |
| `ITodoService` | Scoped | سياق واحد لكل نطاق؛ إغلاق النطاق يغلق الخدمة فسياقها (`TodoService.Dispose` أُضيف، وملكية السياق موثقة فيه) |
| `IUserNotifier` / `IDialogService` | Singleton (من المضيف) | تنفيذات WPF يمرّرها `App`؛ طبقة الخدمات لا تعرف `Views` |

قواعد الجذر:

- كل تسجيل نواة `TryAdd`: ما سجّله المضيف/الاختبار أولًا
  يغلب — هكذا تُستبدل قاعدة الاختبار (InMemory) ومصرف
  التدقيق دون لمس بيانات حقيقية.
- `ValidateScopes` دائمًا: خدمة النطاق لا تُحلّ من الجذر.
  `ValidateOnBuild` اختياري للاختبارات فقط، حتى لا يمنع
  خطأ تسجيل مستقبلي إقلاع البرنامج قبل بواباته.
- `Initialize` مرة واحدة للعملية من أول
  `RunPreStartupGates` (قبل أي مجدول كما كان)؛ نفس نسختَي
  الإشعار والحوارات تُنشران في المنفذين الساكنين القائمين
  (`UserNotifier.Register` و`AppDialogs.Current`) فلا
  يتغير سلوك أي مستدعٍ قائم. `Build` المستقل للاختبارات
  والمضيف البديل ولا يلمس `Current`.
- **غير مسجّل عمدًا**: `ModuleRegistry` — بوابة الشل تملك
  نسختها وحالة تفعيلها، ونسخة ثانية من الجذر تتباعد عنها.
  يُسجَّل عندما تقرأ البوابة وصفحة المديولات من نسخة
  الجذر نفسها (خطوة لاحقة أدناه).

## خريطة المديولات وحدودها

مصدر الحقيقة `ShellRouteRegistry` عبر `ModuleCatalogSeed`:
مديول لكل مجموعة Shell، والرئيسية هي النواة.

| المديول | مفتاحه | يعتمد على | بادئة الحدّ اليوم | عقود مُصدَّرة |
|---|---|---|---|---|
| النواة/الاستضافة | `shell` (أساسي) | — | `Modules.Shell` (هدف) + `Services.Navigation` (فعلي) | `IUserNotifier` و`IAppLogger` في `Services.Contracts` (خارج بادئة الحدّ بعد) |
| العملاء | `clients` | `shell` استضافة فقط | `Modules.Clients` (هدف، بلا كود منقول) | لا بعد |
| المواقع | `sites` | `shell` استضافة فقط | `Modules.Sites` (هدف) | لا بعد (`ITodoService` بلا بادئة مديول) |
| الحسابات | `accounts` | `shell` استضافة فقط | `Modules.Accounts` (هدف) | لا بعد (`IExportService` في `Services.Export`) |
| التقارير | `reports` | `shell` استضافة فقط | `Modules.Reports` (هدف) | لا بعد |
| الإدارة | `admin` | `shell` استضافة فقط | `Modules.Admin` (هدف) | لا بعد |
| الإعدادات | `settings` | `shell` استضافة فقط | `Modules.Settings` (هدف) | لا بعد |
| خطة 4 | `plan4` | `shell` استضافة فقط | `Modules.Plan4` (هدف) + `Services.Plan4` (فعلي) | عقود أقسامها الداخلية (ETA/Portal/…) غير مُعلنة في `Boundaries()` بعد |

حقائق حدّ لا تُجمَّل:

- تبعيات البيانات بين الأقسام **غير معلنة** حتى تحملها
  عقود واجهات حقيقية؛ المعلن اعتماد استضافة فقط، ووجهات
  الإجراء (خروج/إغلاق) بملكية النواة حتى لا يحجب تعطيل
  مديول الخروجَ من البرنامج.
- كود الأقسام القديم في جذر المشروع و`Services` المشترك
  لا يدّعيه أي حدّ: خارجي عند محلّل الحدود حتى يُنقل
  فعلًا، فلا ملكية وهمية ولا بادئات متداخلة.
- `ModuleDecompositionCatalog` يملّك أقسامًا مهنية
  لمديولات فرعية (`gl`/`compliance`/`finance`/`crm`/
  `hr-partners`/`site`/`pricing`/`licenses`/`assistant`/
  `core`) هي ملكية أقسام ومسارات، **ليست** مديولات سجلّ
  بعد؛ توحيد الخريطتين قرار لاحق لا يُخترع هنا.
- الصلاحيات معرّفة مرة واحدة على النواة
  (`permission.<kebab>`) والإنفاذ باقٍ في
  `PermissionService`/`ModuleShellGate` كما هو.

## ما تبقى (مرتبًا، كل خطوة عند لمس قسمها)

1. تبنّي الشاشات/الخدمات للجذر عند لمسها (حقن منشئ بدل
   `new`/`Default`/الساكن)، وخفض سقوف الوصول المباشر
   لقاعدة البيانات تبعًا — لا نقل جماعي.
2. تسجيل `ModuleRegistry` في الجذر بعد تحويل
   `ModuleShellGate` وصفحة المديولات لقراءة نسخة الجذر
   نفسها، وإعلان عقود الأقسام المُصدَّرة في
   `ModuleCatalogSeed.Boundaries()` عقدًا عقدًا مع فحص
   `ModuleBoundaryAnalyzer` على الأنواع الحقيقية.
3. فصل مصفوفة الصلاحية النقية عن جلسة سطح المكتب والعرض
   (شرط مضيف الويب)، ونقل `AppPermission` لطبقة العقود
   معها؛ وعقد إعدادات نقي قبل مضيف متعدد الشركات.
4. عقود أقسام عند الحاجة الحقيقية فقط (عملاء/حسابات/
   مواقع…) بصيغة قراءة أولًا وDTOs، لا واجهة لكل صنف.
5. إغلاق مزود الجذر عند خروج البرنامج عند لمس مسار
   الخروج؛ اليوم مفرداته بلا موارد تُغلق فلا أثر.
6. توحيد خريطة `ModuleDecompositionCatalog` الفرعية مع
   مديولات السجلّ أو إعلانها طبقة أقسام نهائيًا.

## أدلة وحدود هذه الموجة

- اختبارات جديدة `AppCompositionRootTests`: حلّ العقود
  وأعمارها، تجاوز المضيف/الاختبار، `ITodoService`
  نطاقية ولا تُحلّ من الجذر، مطابقة `IPermissionChecker`
  للمصفوفة، و`Initialize` مرة واحدة — بمصنع InMemory
  ومصرف/منبّه وهميين، بلا بيانات حقيقية.
- لم يُشغَّل بناء رئيسي ولا اختبارات في هذه الموجة
  تجنبًا لبناء متزامن مع مسارات متوازية؛ التحقق بناءً
  واختبارًا على عاتق موجة الدمج التالية، ولا يُدّعى
  نجاح لم يُقَس.
- لا commit ولا نشر في هذه الموجة.
