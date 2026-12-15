# TRIPLE.A - دليل سريع للمطورين

## 🔴 القواعد الأساسية

1. **لا تغيّر أي دالة أو ملف خارج نطاق المهمة المطلوبة** - إذا احتاج التعديل لمس كود آخر، اسأل أولاً
2. **قاعدة البيانات دائماً في LocalAppData\TripleA_UserData** - لا تضعها أبداً داخل مجلد التثبيت
3. **MyAppExeName في Setup.iss يجب أن يكون TRIPLE.A.exe** (مع .exe)
4. **لا تحذف ملفات BAML أو .g.cs يدوياً** - استخدم `dotnet clean` بدلاً من ذلك
5. **استخدم release.ps1 للإصدارات** - لا تعدّل الإصدار يدوياً في 3 ملفات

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
- زيادة رقم الإصدار تلقائياً
- تحديث csproj, version.json, Setup.iss
- بناء ونشر المشروع
- إنشاء ملف التثبيت
- الرفع إلى GitHub (الريبوين)
- Git commit و push

---

## 🔧 البناء اليدوي (للاختبار)

```powershell
cd <مجلد المشروع>
dotnet build
dotnet publish -c Release -r win-x64 --self-contained -o publish_v{version}
# {version} مبطّنة ست خانات مثل 02.16.01 مطابقة MyAppVersion في Setup.iss
Copy-Item version.json publish_v{version}
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" "Setup.iss"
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

- **يستخدم:** GitHub API مباشر (ليس Veloppack)
- **التحقق من:** `https://api.github.com/repos/ahmedalhawy3/TripleA-Releases/releases/latest`
- **التحميل:** ملف `.exe` مباشرة
- **التشغيل:** ملف التثبيت تلقائياً

**⚠️ لا تستخدم Veloppack** - الاختلاط يسبب فشل التحديث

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
| `version.json` | ملف الإصدار (يقرأه البرنامج) |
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
