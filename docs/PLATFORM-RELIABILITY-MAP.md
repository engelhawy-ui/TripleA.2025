# موثوقية المنصة والخزينة الموثقة — خريطة موجود / ناقص

> التاريخ: 2026-12-26. النطاق: ويب/موبايل، نسخ مشفر واختبار
> استرجاع، رفع سحابة، تحديث موقع، تدقيق بسلسلة تجزئة، خزينة
> موثقة، صلاحيات مسار×دور، decimal.
> القاعدة: تحقق من الموجود أولًا ولا تكرار؛ ملفات جديدة معزولة
> فقط، لا ترحيلات، لا نشر، لا بيانات حية. كل ما أُضيف أساس
> نقي مختبر بانتظار توصيل المنسق ومراجعة سند.

## الخلاصة

أربعة بنود موجودة وناضجة أصلًا فلم يُكتب لها كود جديد:
النسخ المشفر + تجربة الاسترجاع، التدقيق بسلسلة تجزئة،
مزامنة/رفع قاعدة البيانات سحابيًا، ومصفوفة الدور×الصلاحية
مع صلاحية كل مسار. الناقص الحقيقي كان خمسة أساسات نقية
أُضيفت في `Services/PlatformReliability/` مع اختباراتها في
`SimpleAccountingAppNew.Tests/PlatformReliabilityTests.cs`.

## بندًا ببند

### 1) ويب/موبايل — موجود جزئيًا، أُضيف عقد تحديث الموقع
- موجود: عقود طبقة ويب نقية (`Services/WebApi/`:
  `OfficeServiceContracts.cs` فاعل صريح وDTOs وأوامر بعدم
  تكرار، `IdempotentCommandExecutor.cs`،
  `OfficeConcurrencyToken.cs`، `OfficeCommandPipeline.cs`)
  ووثيقة حدودها `docs/WEB-SERVICE-LAYER.md` — بقرار
  «ويندوز/WPF الآن وبوابة ويب بعدين»، بلا مضيف شبكي عمدًا.
- موجود: بوابة عميل HTML متجاوبة مع الموبايل
  (`Services/ClientPortalPackageBuilder.cs` — viewport في
  السطر 111، قائمة بيضاء بلا هاتف/ملاحظات داخلية) وتجميعها
  النقي `Services/ClientPortalDataAssembler.cs`.
- ناقص وأُضيف: أمر إرسال تحديث موقع من موبايل/ويب
  (`Services/PlatformReliability/MobileSiteUpdateContracts.cs`):
  يومية مسودة + بيانات صور وصفية ببصمة SHA-256، حارس قبول
  بصلاحية Create من المصفوفة نفسها، حدود نصوص مطابقة
  لـ`SiteDailyLog`، صور JPG/PNG بسقف عدد/حجم، بلا حقول GPS
  في العقد أصلًا، والقبول مسودة بانتظار اعتماد
  ApproveDailyLogs القائم (لا اعتماد ذاتي من الموبايل).
- يبقى للمنسق/سند: المضيف الشبكي والمصادقة وقناة بايتات
  الصور وتنفيذ الأمر فوق `SiteDailyLogService` — قرارات
  أمنية مستقلة كما في وثيقة طبقة الويب.

### 2) نسخ مشفر واختبار استرجاع — موجود كاملًا، لا جديد
- تشفير AES-256-GCM بقطع ووسم لكل قطعة ومفتاح PBKDF2
  ‏600 ألف جولة: `Services/BackupFileEncryption.cs`،
  ووثيقته `docs/SECURITY-BACKUP-ENCRYPTION.md`.
- نسخ كامل بالمرفقات وبيان بصمات واستعادة بمراحل أمان:
  `Services/BackupService.cs` و`Services/BackupFileStore.cs`.
- تجربة استعادة دون مساس بالبيانات مع فحوص سلامة/مخطط/
  بصمات مرفقات، وتسجيل آخر تجربة ناجحة وتنبيه قدمها شهريًا:
  `Services/RestoreTrialService.cs` (`TrialRestore` سطر 171،
  `IsTrialStale` سطر 507) و`Services/BackupSchedulerService.cs`.
- اختبارات قائمة: `BackupEncryptionAndLoginLimitTests.cs`،
  `FullBackupTests.cs`، وجزء الاسترجاع في
  `Item6AuditRestoreTests.cs` (مشفر بكلمة خاطئة/صحيحة،
  تالف، شامل ببصمات مرفقات).

### 3) رفع سحابة — مزامنة قاعدة موجودة؛ رفع ملف نسخة ناقص ومؤجل بقرار
- موجود: مزامنة قاعدة البيانات مع Google Drive بحارس منع
  رفع أعمى وأجيال ودمج ثلاثي وتشفير عند الرفع
  (`Services/GoogleDriveSyncService.cs` — `SyncAsync` سطر
  802، رفع الملف داخليًا، و`UploadSharedHtmlAsync` لروابط
  الكشف/البوابة)، ونسخ ملفات نسخ لمجلد محلي وسيط صرّح أنه
  ليس سحابة (`Services/CloudSyncService.cs`).
- قرار قائم: الأرشيف الشامل بالمرفقات يبقى محليًا ولا رفع
  سحابي للمرفقات (`Services/BackupSchedulerService.cs`).
- ناقص وأُضيف كمنطق قرار فقط
  (`Services/PlatformReliability/CloudBackupUploadLogic.cs`): أهلية
  رفع ملف نسخة ككائن سحابي مستقل — مشفر فقط
  (.db.enc/.zip.enc)، بصمة صالحة، تجربة استعادة ناجحة
  حديثة قبل الرفع، مفتاح كائن حتمي بالبصمة فلا تكرار،
  واحتفاظ لا يحذف أحدث نسخة ولا آخر نسخة مجربة. لا شبكة
  ولا حساب ولا رفع فعلي حتى قرار الباشمهندس/سند بتفعيل
  القناة وخصوصيتها وتكلفتها.

### 4) تحديث موقع — سطح مكتب موجود؛ إرسال موبايل أُضيف في (1)
- موجود: مشاريع مواقع ومراحل ويوميات باعتماد ومنع اعتماد
  ذاتي ومرفقات بصور وبصمة محتوى وتقارير عميل
  (`Models/SiteManagement/` و`Services/SiteManagement/` —
  `SiteDailyLogService` و`SiteAttachmentService` و
  `SiteProjectService.UpdateProjectAsync`).
- الناقص كان عقد الإرسال من خارج سطح المكتب، وهو مضاف في
  البند 1. لا تحديث موقع جغرافي (GPS) في أي مسار، ولم
  يُضف: العقد الجديد بلا إحداثيات قصدًا.

### 5) تدقيق بسلسلة تجزئة — موجود كاملًا، لا جديد
- سجل تغييرات بيانات بسلسلة SHA-256 لكل جهاز/مقطع
  (Sequence + PrevHash/Hash) وحجب أسرار وتقنيع هاتف/بطاقة:
  `Models/AuditEntry.cs` و`Services/DataAuditService.cs`
  (ربط السلسلة سطر 649، `ComputeHash` سطر 667،
  `VerifyChains` سطر 707 مع فحص رأس السلسلة المحفوظ).
- سجل أحداث جهاز بسلسلة مماثلة وبدء مقطع جديد بعد
  الاستعادة: `Services/DeviceAuditLog.cs`؛ وسجل تصدير
  `Services/Export/ExportAuditLog.cs`؛ واستعلام موحد
  وتحقق من كل السلاسل `Services/AuditTrailQueryService.cs`.
- اختبارات قائمة: `Item6AuditRestoreTests.cs` و
  `ExportAuditTests.cs`.

### 6) خزينة موثقة — ناقص، أُضيف منطق التوثيق النقي
- موجود: حركة خزينة بأرصدة وتقارير ومن سجّلها
  (`TreasuryTransaction.cs` و`Services/TreasuryBalanceService.cs`)
  وتدقيق تغييراتها بسلسلة التجزئة (ضمن قائمة
  `DataAuditService` المراقبة).
- ناقص: لا حقل لمستند مؤيد (رقم سند قبض/صرف/تحويل/شيك/
  فاتورة) ولا لمرفقه في حركة الخزينة اليوم.
- أُضيف (`Services/PlatformReliability/TreasuryDocumentLogic.cs`):
  عقد دليل توثيق (نوع/رقم/جهة/تاريخ/مبلغ decimal/بصمة
  مرفق) وسياسة إلزام بعتبة مبلغ وإعفاء تحويل داخلي، وحكم
  موثقة/جزئية/بلا مستند/غير مطلوبة مع مطابقة مبلغ بسماحية
  قرش وكشف تكرار رقم مستند بعد تطبيع الأرقام العربية،
  وملخص فترة لشارة التقارير.
- يبقى للمنسق/سند: أعمدة الحقول على كيان الخزينة بترحيل
  مستقل (ممنوع في هذه الموجة) وشاشة الإدخال وسياسة
  الإلزام الفعلية بقرار الباشمهندس.

### 7) صلاحيات مسار×دور — موجودة؛ أُضيف تدقيق المصفوفة الشاملة
- موجود: مصفوفة دور×صلاحية واحدة
  (`Services/PermissionService.cs` — Admin كل شيء، Manager
  الكل عدا إدارة المستخدمين والاستعادة للمسؤول وحده،
  محاسب/موظف/مشاهد بحدود موثقة) وصلاحية كل مسار Shell
  وفحص فتحه وسبب رفضه (`Services/Navigation/ShellRouteRegistry.cs`
  — `CanAccess`/`DeniedReason`) يستهلكه الشريط والقوائم.
- ناقص وأُضيف (`Services/PlatformReliability/RouteRoleMatrixAudit.cs`):
  اشتقاق مصفوفة كل مسار × كل دور من السجل والمصفوفة
  القائمين (لا مصدر صلاحية ثانٍ) وتدقيقها: مفاتيح مكررة،
  مسار لا يفتحه أحد/المسؤول، صلاحيات المسؤول وحده أو
  المسؤول والمدير تفتحها أدوار أدنى، وسجلات مالية يفتحها
  موظف/مشاهد. اختبار الانحدار يثبت أن السجل الحالي نظيف
  وأن مسارات المستخدمين/الخزينة/النسخ بأدوارها المقصودة.

### 8) decimal — الأغلب مضبوط؛ بقي REAL وdouble نسب، أُضيف مصنّف
- موجود: أغلب المبالغ decimal، عرض بلا تقريب فاقد
  (`DecimalText` في `Services/SaveFailureCleanup.cs` و
  `Converters/LosslessDecimalConverter.cs`)، وبوابة صفوف
  غير رقمية قبل ترحيل يمس أعمدة الفلوس
  (`Services/MoneyColumnAuditService.cs` يكتشف الأعمدة من
  نموذج EF).
- باقٍ فعليًا في الشجرة: مبلغ حركة الخزينة decimal مخزن
  REAL (`TreasuryTransaction.cs:66`)، وراتبا الموظف
  الأساسي والصافي decimal مخزنان REAL (`Employee.cs:30`
  و`Employee.cs:34`)، ونسب أتعاب double
  (`SupplierPayment.cs:55` و`Models/NewContract.cs:93` و
  `Models/ContractPayment.cs:47`). وثيقة الجرد القديمة
  `docs/DECIMAL_AMOUNTS_INVENTORY.md` خلصت «لا حاجة
  لتغيير» — لم تعد دقيقة لهذه الأعمدة.
- أُضيف (`Services/PlatformReliability/DecimalMoneyColumnLogic.cs`):
  مصنّف نقي لوصف عمود مال (جدول/عمود/نوع CLR/نوع تخزين)
  إلى مضبوط/decimal-مخزن-REAL/double/نسبة-double مع سبب
  عربي وخطوة تالية، يُغذى من نموذج EF عند المنسق.
- يبقى للمنسق/سند: ترحيل REAL→تخزين عشري نصي و
  double→decimal ببوابة `MoneyColumnAuditService` القائمة
  قبلها — ترحيل ممنوع في هذه الموجة فلم يُلمس كيان.

## ملفات هذه الموجة (جديدة فقط)

- `Services/PlatformReliability/MobileSiteUpdateContracts.cs`
- `Services/PlatformReliability/TreasuryDocumentLogic.cs`
- `Services/PlatformReliability/CloudBackupUploadLogic.cs`
- `Services/PlatformReliability/RouteRoleMatrixAudit.cs`
- `Services/PlatformReliability/DecimalMoneyColumnLogic.cs`
- `SimpleAccountingAppNew.Tests/PlatformReliabilityTests.cs`
- `docs/PLATFORM-RELIABILITY-MAP.md` (هذا الملف)

لا تعديل على أي ملف قائم، لا ترحيلات، لا نشر، لا بيانات
حية. الاختبار: harness معزول خارج الشجرة جمع الملفات
الجديدة مع تبعياتها النقية الحقيقية وبدائل WPF صغيرة
(لا بناء متوازٍ لمشروع WPF الكامل)؛ تعذر اتصال testhost
في بيئة Linux هذه، فنُفذت اختبارات xUnit نفسها عبر runner
انعكاس صغير: **26/26 ناجحة**. يبقى على المنسق تشغيلها
ضمن مشروع الاختبارات الكامل على Windows/CI كالمعتاد.
