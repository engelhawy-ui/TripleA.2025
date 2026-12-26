# TRIPLE.A - دليل سريع للمطورين

## 🔴 القواعد الأساسية

1. **لا تغيّر أي دالة أو ملف خارج نطاق المهمة المطلوبة** - إذا احتاج التعديل لمس كود آخر، اسأل أولاً
2. **قاعدة البيانات دائماً في LocalAppData\TripleA_UserData** - لا تضعها أبداً داخل مجلد التثبيت
3. **MyAppExeName في Setup.iss يجب أن يكون TRIPLE.A.exe** (مع .exe)
4. **لا تحذف ملفات BAML أو .g.cs يدوياً** - استخدم `dotnet clean` بدلاً من ذلك
5. **استخدم release.ps1 للإصدارات** - رقم الإصدار مصدره الواحد `<Version>` في csproj الرئيسي، والشاشات تقرأ `Services/AppVersion`

---

## 📁 مسارات مهمة

```
المشروع: مجلد هذا الملف نفسه (كل المسارات نسبية له، لا مسار جهاز ثابت)
قاعدة البيانات: %LocalAppData%\TripleA_UserData\database.db
ملف الإصدار: version.json
سكربت الإصدار: release.ps1
```

---

## 🛠️ البناء والنشر (الطريقة السريعة)

```powershell
cd <مجلد المشروع>
.\release.ps1
```

**السكربت يقوم بـ:**
- زيادة رقم الإصدار في مصدره الواحد csproj واشتقاق version.json والمثبّت منه
- بناء ونشر المشروع مجلد ملفات self-contained
- إنتاج manifest.json والحزمة الجزئية delta.zip وبصمات الأصول كلها
- بناء المثبّت المخصص ملفًا واحدًا (Installer/، لا Inno Setup)
- Git commit و push ثم نشر الإصدار بأصوله الستة على TripleA-Releases والتحقق من latest

---

## 🔧 البناء اليدوي (للاختبار)

```powershell
cd <مجلد المشروع>
dotnet build
dotnet publish -c Release -r win-x64 --self-contained -o publish_v{version}
# {version} مبطّنة مثل 02.18.00
Copy-Item version.json publish_v{version}
# ثم manifest.json + delta.zip + payload.zip للمثبّت وبصمات الأصول:
# انظر رأس release.ps1 لخطوات الإصدار الكاملة الموثقة
```

---

## 📦 Inno Setup - نقاط حرجة

```ini
#define MyAppExeName "TRIPLE.A.exe"  ⚠️ يجب أن يحتوي على .exe
DefaultDirName={autopf}\TRIPLE.A   # {autopf} = Program Files (x86) على 64-bit
```

**مشكلة شائعة:** الأيقونات لا تعمل إذا كان `MyAppExeName` بدون `.exe`

---

## 🔄 Migrations

```powershell
# إضافة migration جديد
dotnet ef migrations add MigrationName

# تطبيق migration على قاعدة البيانات
dotnet ef database update

# ⚠️ قاعدة: دائماً احتفظ بنسخة احتياطية من قاعدة البيانات قبل أي migration
```

---

## 🎨 اصطلاحات الكود

- **MVVM:** ViewModels في مجلد `ViewModels/` (أنشئه إذا لم يكن موجوداً)
- **RTL:** جميع النوافذ تحتوي `FlowDirection="RightToLeft"`
- **Resources:** في `App.xaml` - `<ResourceDictionary>`
- **Styles:** في `Styles/CommonStyles.xaml`

---

## 🔐 الأسرار

- **Gemini API Key:** مخزن في Registry (`HKCU\Software\GeminiAI`)
- **لا ترفع** أي ملف يحتوي على مفاتيح API إلى Git
- **القاعدة:** إذا احتجت تخزين سر، استخدم `ProtectedData` أو Registry

---

## 🚀 نظام التحديث

- **يستخدم:** GitHub API مباشر (ليس Velopack)
- **التحقق من:** `https://api.github.com/repos/ahmedalhawy3/TripleA-Releases/releases/latest`
- **جزئي أولًا (من v02.18.00):** كل إصدار ينشر `manifest.json` (كل ملفات التثبيت بمسارات نسبية وبصمة SHA-256 وحجم) وحزمة `triplea.vX.Y.Z.delta.zip` (المتغير عن الإصدار السابق فقط)، ولكل أصل بصمة `.sha256` مرافقة. البرنامج يقارن بصمات المحلي بالبيان؛ إن كانت الملفات اللازمة كلها في الحزمة الجزئية نزّلها وحدها وطبّقها بعد إغلاق رشيق مع نسخة أمان ورجوع عند الفشل، وإلا (غياب بيان/أصل، فشل بصمة، تخطّي إصدار وسيط) رجع تلقائيًا للمثبّت الكامل برسالة عربية واضحة. التفاصيل في `Services/DeltaUpdate.cs`.
- **الكامل:** مثبّت مخصص WPF ملف واحد (`Installer/`) يضم payload.zip ويثبّت في `%LocalAppData%\Programs\TRIPLE.A`؛ يُشغَّل فقط بعد مطابقة بصمته المنشورة وإعادة التحقق لحظة التشغيل (`Services/UpdateService.cs`)، ويستثني عملية الإطلاق من فحص «البرنامج يعمل» ويعيد تسمية الملفات المقفولة بدل الكتابة فوقها.
- **انتقال:** من هم على نسخة قبل v02.18.00 يصلهم الإصدار بالحزمة الكاملة كالمعتاد؛ الجزئي يعمل من التحديث التالي لمن صار على v02.18.00+ وحدّث إصدارًا بإصدار.
- **الإصدار:** `release.ps1` ينتج الأصول الستة كلها (مثبّت + بيان + جزئية وبصماتها) وينشرها؛ خطواته موثقة في رأسه.
- **تأمين التحديثات:** سلسلة ثقة Ed25519 من مستويين (3 مفاتيح جذر غير متصلة بعتبة 2 توقّع `update-keyring.json` الذي يأذن بمفتاح إصدار قصير العمر يوقّع `release-descriptor.json` ببصمات الأصول)، ومفتاح جهاز قابل للإلغاء للخادم الخاص لاحقًا. غير مفعَّل حتى مراسم المفاتيح وتضمين مفاتيح الجذر العامة الثلاثة في `Services/UpdateSignature.cs`؛ بعدها يُرفض غير الموقّع كاملًا بلا رجوع ويتوقف `release.ps1` إن نقص التوقيع. المراسم والتدوير والإلغاء والاسترداد: `docs/UPDATE-SIGNING-KEYS.md`؛ مرحلة أ والخادم الخاص: `docs/UPDATE-SECURITY-PHASE-A.md`. لا مفتاح خاص في الريبو أو الخادم أبدًا، ولا يُكتب إلا مشفرًا خارج أي مستودع.

**⚠️ لا تستخدم Velopack** - الاختلاط يسبب فشل التحديث

**⚠️ هام:**
- **البرنامج قبل v1.0.16** يتحقق من `TripleA.2025/releases/latest` لكن GitHub API يرجع 404 على هذا الريبو
- **البرنامج v1.0.16 وما بعده** يتحقق من `TripleA-Releases/releases/latest` ويعمل بشكل صحيح
- **للتحديث من نسخة قديمة (< v1.0.16):** يجب التثبيت اليدوي من `TripleA-Releases` لأن التحديث التلقائي لن يعمل
- **بعد التثبيت v1.0.16:** التحديث التلقائي سيعمل بشكل صحيح على جميع الإصدارات المستقبلية

---

## ✅ معيار الاختبار

قبل الإصدار، اختبر:
1. فتح البرنامج
2. تسجيل الدخول
3. إضافة قيد
4. تصدير Excel
5. فحص صفحة "حول البرنامج" (الأيقونات، معلومات التواصل)
6. التثبيت والنزول على جهاز نظيف

---

## 🐛 المشاكل الشائعة وحلولها

| المشكلة | الحل |
|---------|------|
| الأيقونات لا تعمل | تأكد أن `MyAppExeName` = `TRIPLE.A.exe` في Setup.iss |
| InitializeComponent error | `dotnet clean` ثم `dotnet build` |
| الملف مقفول أثناء البناء | `taskkill /F /IM TRIPLE.A.exe` |
| التحديث التلقائي لا يعمل | تأكد من استخدام GitHub API مباشر (ليس Veloppack) |
| قاعدة البيانات مفقودة | تحقق من `LocalAppData\TripleA_UserData\` |

---

## 📂 الملفات المهمة

| الملف | الوظيفة |
|------|---------|
| `SimpleAccountingAppNew.csproj` | ملف المشروع (الإصدار) |
| `Setup.iss` | سكربت Inno Setup |
| `version.json` | ملف حزمة التحديث الجزئي (يشتقه سكربت الإصدار من csproj؛ العرض من AppVersion) |
| `release.ps1` | سكربت الإصدار الآلي |
| `RIPLE A.ico` | أيقونة البرنامج |

---

## 🎯 النقاط الحرجة عند العمل

1. **قبل البناء:** أغلق البرنامج (`taskkill /F /IM TRIPLE.A.exe`)
2. **قبل تعديل الكود:** افهم العلاقات بين الملفات - لا تحذف كود مرتبط
3. **قبل النشر:** تأكد من حجم مجلد publish (~355 MB)
4. **قبل الرفع:** تأكد من نفس رقم الإصدار في كلا الريبو
5. **قبل التثبيت:** اختبر على جهاز نظيف

---

## 🌐 الريبو

- **الريبو الرئيسي:** https://github.com/ahmedalhawy3/TripleA.2025
- **ريبو التحديثات:** https://github.com/ahmedalhawy3/TripleA-Releases
- **الرفع:** استخدم `release.ps1` أو `gh release create`

---

## 📞 التواصل

- **البريد الإلكتروني:** eng.elhawy@gmail.com
- **للإبلاغ عن مشكلة:** استخدم البريد الإلكتروني أو GitHub Issues

---

## 🚀 التكنولوجيا

- **اللغة:** C#
- **الإطار:** .NET 8.0 (net8.0-windows)
- **الواجهة:** WPF
- **قاعدة البيانات:** SQLite + Entity Framework Core
- **التثبيت:** Inno Setup
- **AutoCAD:** COM (DWG) + netDxf (DXF)

---

**ملاحظة:** هذا الدليل قصير ومباشر. للمزيد من التفاصيل، راجع الكود أو اسأل.
