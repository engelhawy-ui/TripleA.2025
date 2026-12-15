# حالة إعادة الهيكلة - TRIPLE.A

**تاريخ البدء:** 2026-12-07
**الإصدار الحالي:** 1.2.1

---

## المرحلة الأولى: الإصلاحات الحرجة (مكتملة ✅)

### 1. version.json و .gitignore ✅
- **الحالة:** مكتملة
- **الوصف:** إضافة `!version.json` كاستثناء في `.gitignore` بعد `*.json`
- **التغييرات:**
  - نقل `!version.json` لتحت `*.json` في `.gitignore`
  - إضافة `version.json` إلى Git باستخدام `git add -f`
- **Commit:** `f308315`

### 2. حذف الحزم غير المستخدمة ✅
- **الحالة:** مكتملة
- **الوصف:** إزالة الحزم غير المستخدمة لتقليل حجم المشروع والتزامات الترخيص
- **الحزم المحذوفة:**
  - NAudio و NAudio.Wasapi (صوت)
  - Syncfusion.XlsIO.Wpf (تجارية)
  - EntityFramework 6 (قديم)
  - Microsoft.AspNetCore.Identity.EntityFrameworkCore (غير مستخدم)
  - Extended.Wpf.Toolkit (غير مستخدم)
  - System.Threading.Tasks 4.3.0 (قديم)
  - itext7 (رخصة AGPL)
  - Microsoft.EntityFrameworkCore.SqlServer (غير مستخدم)
  - Microsoft.Win32.Registry (مضمن في .NET 8)
  - System.Net.Http.Json (مضمن في .NET 8)
- **الحزم المحتفظ بها:**
  - iTextSharp.LGPLv2.Core (مستخدم في AccountsForm و AdvancedReportsWindow)
- **Commit:** `658fb26` و `f308315`

### 3. تجاهل تحذير النموذج ✅
- **الحالة:** مكتملة
- **الوصف:** إزالة تجاهل `PendingModelChangesWarning` من `AppDbContext`
- **التحقق:** `dotnet ef migrations has-pending-model-changes` - لا توجد تغييرات معلقة
- **Commit:** `658fb26`

### 4. نظافة الريبو ✅
- **الحالة:** مكتملة
- **الوصف:** حذف مجلدات `publish_v*` وتصحيح `.gitignore`
- **التغييرات:**
  - حذف 12 مجلد `publish_v*`
  - إضافة `publish_v*/` و `Releases/` إلى `.gitignore`
  - إزالة التكرار في `.gitignore`
- **Commit:** `658fb26`

### 5. تصحيح .gitignore ✅
- **الحالة:** مكتملة
- **الوصف:** إزالة التكرار وتصحيح السطر المكسور
- **التغييرات:**
  - تصحيح السطر الأول من `ss#` إلى `#`
  - إزالة التكرار (bin/, obj/)
- **Commit:** `658fb26`

---

## المرحلة الثانية: الاختبارات و CI (مكتملة ✅)

### اختبارات الدمج الآلية (xUnit) ✅
- **الحالة:** مكتملة
- **الوصف:** إنشاء مشروع xUnit لاختبارات الدمج الثلاثي
- **السيناريوهات:**
  1. إضافة من الطرفين - يجب دمج كلا الجانبين
  2. حذف مقابل تعديل - يجب إعطاء الأولوية للحذف
  3. تصادم معرفات - يجب إعادة ترقيم المفاتيح الخارجية
  4. تغيير بعد اللقطة - يجب اكتشاف التغيير
- **الملفات:**
  - `SimpleAccountingAppNew.Tests/SimpleAccountingAppNew.Tests.csproj`
  - `SimpleAccountingAppNew.Tests/ThreeWayMergeTests.cs`
- **Commit:** `9599500`

### GitHub Actions CI ✅
- **الحالة:** مكتملة
- **الوصف:** إنشاء CI workflow على `windows-latest`
- **الملف:** `.github/workflows/ci.yml`
- **الوظائف:**
  - Restore dependencies
  - Build
  - Test
- **Commit:** `9599500`

---

## المرحلة الثالثة: الإصلاحات المصغرة (معلقة ⏳)

### 6. شاشة أول تشغيل (الأولوية القصوى)
- **الحالة:** 🔄 قيد التنفيذ
- **الوصف:** شاشة إعداد أول تشغيل بدل الحسابات الافتراضية
- **النطاق المعدّل (حسب تحليل كلاود):**
  - الخياران: "إنشاء قاعدة جديدة" أو "الاتصال بالسحابة وتنزيل القاعدة الموجودة"
  - شرط الظهور: **ملف القاعدة الحية غير موجود قبل Migrate** (التثبيت الجديد فقط)
  - أهمية: جهاز جديد بيعمل أول تشغيل ينتج هوية قاعدة مختلفة، فحارس القاعدة الغريبة هيمنع المزامنة
- **الملفات المعدلة:**
  - `FirstRunSetupWindow.xaml` (تم إنشاؤها)
  - `FirstRunSetupWindow.xaml.cs` (تم إنشاؤها)
  - `App.xaml.cs` (أضيف كشف التثبيت الجديد وتطبيق بيانات المدير)
  - `Services/GoogleDriveSyncService.cs` (أضيف دوال أول تشغيل)
  - `Services/DatabaseSeeder.cs` (حذف العملاء والمهندسين الوهميين)
- **التغييرات المنفذة:**
  - إضافة FirstRunSetupWindow.xaml و .cs
  - كشف التثبيت الجديد: `!File.Exists(GoogleDriveSyncService.GetLiveDatabasePath())`
  - إضافة CloudDatabaseInfo class
  - إضافة FindCloudDatabaseAsync, DownloadDatabaseAsync, VerifyDatabaseIntegrityAsync, InitializeCloudSyncStateAsync
  - تطبيق بيانات المدير من firstrun_temp.json في OnStartup
  - حذف العملاء والمهندسين الوهميين من DatabaseSeeder
  - إضافة DefaultAccountantHash و DefaultViewerHash عامة
- **الاختبارات المضافة:**
  - FirstRunSetupTests.cs (6 اختبارات)
  - IsNewInstall_ShouldReturnTrue_WhenDatabaseNotExists
  - IsNewInstall_ShouldReturnFalse_WhenDatabaseExists
  - ApplyFirstRunAdmin_ShouldUpdateAdminPassword
  - ApplyFirstRunAdmin_ShouldDeleteDefaultAccounts
  - AdoptDatabaseFile_ShouldMoveStagedToLive
  - AdoptDatabaseFile_ShouldRejectCorruptedFile
  - جميع الاختبارات نجحت: 13/13 (7 merge tests + 6 first-run tests)
- **الملفات المتبقية:**
  - اختبار يدوي على قاعدة جديدة وعلى قاعدة موجودة
- **الـ Commits:**
  - `410e1e3` - Add FirstRunSetupWindow and detect new install in OnStartup
  - `8f54147` - Add GoogleDriveSyncService methods and apply first-run admin credentials
  - `fe7faf8` - Add xUnit tests for first-run setup
- **الملاحظات:**
  - التثبيتات الحالية تعمل بشكل طبيعي (لا شاشة)
  - البناء نجح: 0 أخطاء، 448 تحذير

### 7. المكتبات المتداخلة
- **الحالة:** ✅ مكتملة (لا حاجة للتغيير)
- **الوصف:** توحيد المكتبات (Excel و PDF)
- **النطاق المعدّل (حسب تحليل كلاود):**
  - **لا تستبدل الكل فوراً** - خطير وممكن يكسب بيانات أو ميزات
  - **فحص Interop.Excel:**
    - `PreviewWindow` - يستخدم ClosedXML للقراءة والمعاينة، Interop.Excel للطباعة فقط
    - `ExcelFilesPage` - يستخدم ClosedXML للتعديل، Interop.Excel للطباعة فقط
    - قالب `client_template.xlsm` يحتوي على ماكرو (مؤكد باختبار)
  - **الاستنتاج:**
    - لا يمكن استبدال Interop.Excel بالكامل بسبب:
      1. الطباعة تحتاج Excel Automation لإظهار نافذة إعدادات الطباعة
      2. القالب يحتوي على ماكرو
    - الوضع الحالي محسّن بالفعل:
      - ClosedXML للقراءة والتعديل
      - Interop.Excel للطباعة فقط
- **الملفات المفحوصة:**
  - `PreviewWindow.xaml.cs` - ✅ استخدام صحيح
  - `ExcelFilesPage.xaml.cs` - ✅ استخدام صحيح
  - `ExcelExporter.cs` - يستخدم قالب `.xlsm` يحتوي على ماكرو
- **الاختبارات المضافة:**
  - MacroCheckHelper.cs - Helper للتحقق من وجود ماكرو
  - MacroCheckTests.cs - اختبار للتحقق من ماكرو في client_template.xlsm
  - النتيجة: القالب يحتوي على ماكرو ✅
- **الملاحظات:**
  - `itext7` تم حذفه في commit سابق
  - NPOI محتفظ به لاستخدام Word (وليس Excel)
  - ClosedXML هو المكتبة الأساسية لـ Excel (قراءة وتعديل)
  - Interop.Excel محفوظ للطباعة فقط (ضروري)
- **الـ Commits:**
  - تقرير فحص الماكرو (قيد المراجعة)

### 8. معالجة الأخطاء
- **الحالة:** ✅ مكتملة
- **الوصف:** استبدال الـ catch الفاضي بتسجيل الأخطاء
- **النطاق المعدّل (حسب تحليل كلاود):**
  - **لا تحتاج ILogger ولا تعديل المئات من MessageBox**
  - **المطلوب الفعلي:** 55 `catch` فاضي فقط
  - كل واحد يسجل الخطأ عن طريق `System.Diagnostics.Debug.WriteLine`
  - الـ 328 `catch (Exception)` الباقيين غالباً بيعالجوا أو بيسجلوا بالفعل
  - **شغل ميكانيكي وصغير**
- **الملفات المعدلة:**
  - App.xaml.cs (1 catch)
  - GoogleDriveSyncService.cs (6 catch)
  - GeminiAIService.cs (9 catch)
  - UpdateService.cs (2 catch)
  - AboutWindow.xaml.cs (1 catch)
  - AutoCADImportService.cs (15 catch)
- **الملاحظات:**
  - استخدام `System.Diagnostics.Debug.WriteLine` لتسجيل الأخطاء
  - Build successful: 0 errors, 442 warnings
- **Commit:** `2c09c84`

### 9. توحيد التواريخ
- **الحالة:** ✅ مكتملة (حقول تقنية فقط)
- **الوصف:** إضافة حقول تقنية UTC للمزامنة (الاحتفاظ بالتواريخ التجارية محلية)
- **النطاق المعدّل (حسب تحليل كلاود):**
  - **لا تستبدل DateTime.Now كلها بـ UtcNow - خطر!**
  - التواريخ التجارية (تاريخ القيد والعقد وغيره) تفضل محلية
  - حقول تقنية جديدة (`UpdatedAtUtc` و `SyncId`) تكون UTC فقط
- **التنفيذ:**
  - إضافة حقول المزامنة للنماذج الأساسية:
    - Transaction
    - TreasuryTransaction
    - Client
    - OfficeExpense
    - PurchaseInvoice
    - SupplierPayment
    - Employee
    - NewContract
  - حقول المزامنة:
    - `UpdatedAtUtc` (DateTime) - timestamp UTC للتحديث الأخير
    - `SyncId` (string) - معرف فريد للمزامنة
- **الملاحظات:**
  - التواريخ التجارية (التي يراها المستخدم) تفضل محلية - لم تتغير
  - حقول المزامنة فنية فقط - لا تؤثر على التواريخ التجارية
  - الفوائد:
    - تحسين حل تعارضات المزامنة
    - التراجع التقني (Audit Trail)
    - تحسين موثوقية المزامنة السحابية
- **Migration:**
  - AddSyncFieldsToCoreModels
  - إضافة الأعمدة لـ 8 جداول
  - تحديث البيانات الموجودة بـ SyncId و UpdatedAtUtc
- **الـ Commits:**
  - `059b7e2` - Add sync fields (UpdatedAtUtc, SyncId) to core models

### 10. المبالغ
- **الحالة:** ✅ مكتملة (لا حاجة للتغيير)
- **الوصف:** استبدال `double` بـ `decimal` للمبالغ
- **النطاق المعدّل (حسب تحليل كلاود):**
  - **الجرد:** يطلع قائمة الـ 85 خاصية double ويصنفها
  - **التصنيف:**
    - محفوظة في قاعدة البيانات: 1 خصيصة
    - في الذاكرة فقط: 84 خصيصة
  - **النتيجة:**
    - لا توجد خصائص `double` للمبالغ المالية محفوظة في قاعدة البيانات
    - جميع المبالغ المالية تستخدم `decimal` بالفعل
- **تفاصيل الجرد:**
  - **محفوظة في قاعدة البيانات:**
    - `ContractPayment.OfficeFeePercentage` (double) - نسبة تقنية، ليست مبلغ نقدي
  - **في الذاكرة فقط:**
    - AutoCADImportService.cs (16 خصيصة) - إحداثيات هندسية، مساحات، أبعاد
    - Models/Quantity/ (26 خصيصة) - نتائج حسابات الطوب، كميات، خصومات
    - Models/OpeningItem.cs (3 خصائص) - أبعاد الفتحات
    - Models/CalculationItem.cs (4 خصائص) - بيانات الحسابات
- **المبالغ المالية الحالية (جميعها decimal):**
  - `Transaction.Amount` (decimal) ✅
  - `ContractPayment.OfficeFeeAmount` (decimal) ✅
  - `NewContract.FixedFeeAmount` (decimal) ✅
  - `LicenseCostItem.UnitPrice` (decimal) ✅
- **التوصية:**
  - لا حاجة لتغيير أي خصائص `double` إلى `decimal`
  - الوضع الحالي محسّن بالفعل
  - تغيير خصائص `double` للنسب والمساحات لن يحسن دقة المبالغ المالية
- **الملفات المضافة:**
  - `docs/DECIMAL_AMOUNTS_INVENTORY.md` - تقرير مفصل للجرد والتصنيف
- **الملاحظات:**
  - الجرد كامل وموثق في DECIMAL_AMOUNTS_INVENTORY.md
  - لا حاجة لـ migration أو تحويل بيانات

---

## ترتيب الجلسات المقترح (حسب كلاود)

1. ✅ **اختبارات الدمج و CI** (شبكة الأمان قبل أي تعديل في الأنواع أو الجداول) - مكتملة
2. ⏳ **النقطة 8 المصغّرة:** الـ 55 catch فاضي - جلسة صغيرة
3. ⏳ **النقطة 6:** شاشة أول تشغيل بالتصميم الواعي بالسحابة - اختبرها على قاعدة جديدة وعلى قاعدة موجودة
4. ⏳ **النقطة 10:** الجرد أولاً، ثم التحويل للمحفوظ فقط، مع migration واختبار
5. ⏳ **النقطة 7:** الفحص أولاً، والاستبدال لو آمن
6. ⏳ **النقطة 9:** مع تصميم `SyncId` و `UpdatedAtUtc`

---

## نصائح ل Devin

- **كل نقطة في جلسة جديدة ورسالة commit منفصلة وفرع منفصل**
- **ابدأ كل جلسة بوصف قصير للنطاق المعدّل أعلاه، مش بالقائمة الأصلية**
- **استخدم هذا الملف كنقطة بداية لكل جلسة جديدة**

---

## حالة النشر

- **الإصدار الحالي:** 1.2.1
- **تاريخ الإصدار:** 2026-12-07
- **الريبو:** https://github.com/ahmedalhawy3/TripleA.2025
- **الملف المنشور وقتها:** `publish_v1.2.1\TRIPLE.A.exe` داخل مجلد المشروع (كان مسار جهاز ثابتًا؛ كل المسارات الآن نسبية لمجلد المشروع)
- **الـ Commits الحديثة:**
  - `c9c421d` - Add REFACTOR_STATUS.md
  - `2c09c84` - Replace 55 empty catch blocks with error logging

---

## ملاحظات عامة

- **أولوية قصوى:** شاشة أول تشغيل (النقطة 6) - مرتبطة بالمزامنة
- **أولوية عالية:** catch فارغ (النقطة 8) - شغل ميكانيكي وصغير
- **أولوية متوسطة:** المبالغ (النقطة 10) - تحتاج جرد وتصنيف
- **أولوية منخفضة:** المكتبات (النقطة 7) - تحتاج فحص أولاً
- **أولوية منخفضة جداً:** التواريخ (النقطة 9) - غير عاجلة، تحتاج تصميم حقول المزامنة
