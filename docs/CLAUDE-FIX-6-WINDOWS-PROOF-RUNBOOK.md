# نقطة 6 — Runbook إثبات ويندوز (جاهز للتنفيذ عند الضوء الأخضر، غير منفَّذ)

التاريخ: 2026-12-28 | الحالة: **ورق فقط — لم يُشغَّل شيء، الجهاز أوفلاين**
المرجع: `تحقق-12-نقطة-Claude-20261228.md` نقطة 6 + متابعة سند
(Telegram 2877، 2026-12-28 20:18 القاهرة).

## الحكم الذي يعالجه هذا الـRunbook

صفر دليل اختبارات، لا فشل اختبارات: آخر 24 تشغيل Actions كلها
`steps=0`، الـjob لم يبدأ أصلًا (حد دفع/إنفاق)، وآخرها على
`94b6c41`. إذن لا يوجد إثبات ويندوز حديث لهذا الكود إطلاقًا،
والبديلان: جهاز المكتب عند الضوء الأخضر (هذا الملف)، أو Actions
بعد 1 يناير 2027.

## الرسالة التي تصل سند قبل كلامه مع الباشمهندس صباحًا

> ما سيُشغَّل بالضبط على جهاز المكتب، بترتيبه: (1) بصمة قراءة فقط
> لملف القاعدة الحقيقية قبل/بعد لإثبات عدم لمسها؛ (2) `dotnet build`
> Release للبرنامج ثم للاختبارات في **نسخة مصدر منفصلة** لا في
> التثبيت الحالي؛ (3) `dotnet test` كامل مع ملف `.trx`؛
> (4) `--smoke-test` المعزول (قاعدة جديدة مؤقتة + مدير أول + تحقق
> دخول + موارد الصفحات)؛ (5) نشر برتابل تجريبي بعلامة
> `TRIPLEA-PORTABLE-TRIAL.txt` وأول تشغيل على `TrialData` نظيفة
> بجانبه + إعادة فتح؛ (6) لقطات فاتح/داكن ومعاينة طباعة/تصدير PDF
> من بيانات التجربة الوهمية فقط؛ (7) حزمة أدلة مضغوطة ببصمتها.
> **لن يُشغَّل**: `release.ps1`، المثبّت، `tools/ci-ui-smoke.ps1`،
> `tools/ci-first-run.ps1`، `tools/ci-installer-smoke.ps1`، ولا فتح
> البرنامج الحقيقي، ولا أي ترحيل/مزامنة/تحديث على بيانات المكتب.
> المدة: **45–75 دقيقة عمل فعلي، ونحجز نافذة 90 دقيقة** (التفصيل
> والمبرر أدناه). **لا يلزم Devin أونلاين في اللحظة نفسها**: البوابات
> هي كلمة الباشمهندس + الجهاز أونلاين ومفتوح + مصدر عند commit
> محدد + .NET 8 SDK. Devin بديل احتياطي فقط إن تعذّر وصول Muse
> للجهاز، أو لتشخيص فشل بناء محليًا.

## لماذا لا تُشغَّل سكربتات CI كما هي على جهاز المكتب (مهم)

السكربتات الحالية مصممة لجهاز CI نظيف يُرمى بعد التشغيل، وتشغيلها
على جهاز المكتب يدمّر بيانات حقيقية:

| السكربت | ما يفعله فعلًا | الحكم على جهاز المكتب |
|---|---|---|
| `.github/workflows/windows-test.yml` | بناء + اختبارات + `.trx` (سطور 26–44)، ثم دخان معزول، ثم **نسخ `smoke.db` فوق `%LOCALAPPDATA%\TripleA_UserData\database.db`** (سطور 57–64) ثم UI smoke | خطوات البناء/الاختبار/الدخان تُنسخ؛ خطوة النسخ فوق القاعدة **ممنوعة** |
| `tools/ci-first-run.ps1` | كتلة «clean environment»: **حذف `%LOCALAPPDATA%\TripleA_UserData` كله وإعدادات Roaming** ثم أول تشغيل | **ممنوع** على جهاز المكتب؛ مكانه VM/جهاز نظيف أو Actions |
| `tools/ci-ui-smoke.ps1` | نشر self-contained + بناء مثبّت + **تثبيت فوق `%LocalAppData%\Programs\TRIPLE.A`** + استدعاء `ci-first-run` + إعادة زرع قاعدة الدخان فوق الحقيقية | **ممنوع** على جهاز المكتب |
| `tools/ci-installer-smoke.ps1` | تثبيت فعلي بالمثبّت المخصص | **ممنوع** في هذه الجولة (لا تثبيت فوق الحالي) |
| `tools/smoke-test.ps1` | `--smoke-test` معزول في مجلد مؤقت؛ خيار `-LaunchRealApp` يفتح الحقيقي | آمن **بلا** `-LaunchRealApp` ومع `-SkipShortcutCheck` بعد بناء فقط |
| `release.ps1` | رفع نسخة + commit/push + نشر Release | **ممنوع** — ليست جولة إصدار |

البديل الآمن لأول تشغيل نظيف على جهاز المكتب هو البرتابل التجريبي:
علامة `TRIPLEA-PORTABLE-TRIAL.txt` بجانب الـexe تفرض بروفايل
Trial وبيانات `TrialData` بجانبه، وأي بروفايل متعارض فشل مغلق
(`Services/AppProfile.cs:24-47`، و`docs/TRIAL-RELEASE-3.5.0.md`
قسم عزل التجربة). أول تشغيل المثبّت على جهاز نظيف تمامًا يبقى
بندًا منفصلًا لـActions/VM نظيفة ولا يُدَّعى من هذه الجولة.

## البوابات قبل أول أمر (كلها لازمة)

1. كلمة الباشمهندس الصريحة صباحًا (الضوء الأخضر) — لا تشغيل قبلها.
2. الجهاز أونلاين، مفتوح، والبرنامج الحقيقي **مغلق** طوال الجولة
   (منع خلط لقطات/أقفال ملفات، وبصمة قبل/بعد نظيفة).
3. مصدر عند commit محدد بالاسم (المتوقع `94b6c41` أو ما يحل محله
   بقرار) في مجلد منفصل، مثلًا `C:\TripleA-Proof\<التاريخ>-<shortsha>\src`،
   والأدلة في `...\artifacts` بجانبه. لا عمل داخل مجلد التثبيت
   ولا داخل `%LocalAppData%\TripleA_UserData`.
4. .NET 8 SDK موجود (`dotnet --info` في الخطوة 1 يثبته؛ غيابه =
   توقف وتقرير، لا تثبيت صامت).
5. مساحة قرص كافية للنشر self-contained (مئات الميجا؛ حجم مجلد
   النشر التاريخي ~355 MB بحسب `AGENTS.md`).

## المدة التقديرية ومبررها

| الخطوة | تقدير | مبرر |
|---|---|---|
| بوابات + بصمة قبل + هوية مصدر/بيئة | 3–5 د | أوامر قراءة فقط |
| بناء البرنامج + الاختبارات (Release، بارد) | 8–15 د | WPF كبير + استعادة حزم؛ ساخنًا أقل بكثير |
| `dotnet test` كامل + `.trx` | 10–20 د | مئات ملفات اختبار xUnit؛ العدد الفعلي يظهر في `.trx` |
| `--smoke-test` المعزول | 1–3 د | قاعدة جديدة + ترحيلات + بذر صغير |
| نشر برتابل self-contained | 5–10 د | مجلد ~355 MB |
| أول تشغيل تجريبي + إعادة فتح + لقطات فاتح/داكن | 10–15 د | يدوي بفحص بصري، لا أتمتة CI |
| بيانات وهمية + معاينة طباعة + PDF | 5–10 د | عميل/حركة وهمية واحدة وكشفها |
| بصمة بعد + حزمة أدلة وبصمتها | 3–5 د | ضغط لقطات/سجلات/`.trx` (بلا قاعدة) |
| **المجموع** | **45–75 د** | **احجز 90 د** لأي بطء قرص/شبكة استعادة |

مرجع خارجي للسقف: الـworkflow نفسه مهلته 45 دقيقة لجهاز CI
سريع (`windows-test.yml:19`) شاملًا تثبيتًا ولقطات آلية؛ جهاز
مكتب + فحص بصري يدوي أبطأ، فلا يُوعَد بأقل من ذلك. عند أول
احمرار: توقف وتقرير بالخطأ الحرفي — لا إصلاح صامت وإعادة،
ولا «إعادة محاولة» إلا لتعثر واجهة آلي موثق (غير مستخدم هنا).

## الأوامر بالترتيب (PowerShell على جهاز المكتب)

كل الأوامر داخل مجلد الإثبات المنفصل. `$Proof` و`$Src` و`$Art`
تُعرَّف مرة واحدة؛ كل خطوة تُسجَّل بسجلها وكود خروجها.

### 0) تعريف المسارات وإغلاق الحقيقي

```powershell
$Proof = 'C:\TripleA-Proof\2026-12-29-94b6c41'   # التاريخ والـsha الفعليان
$Src   = Join-Path $Proof 'src'
$Art   = Join-Path $Proof 'artifacts'
New-Item -ItemType Directory -Force -Path $Art | Out-Null
Get-Process -Name 'TRIPLE.A' -ErrorAction SilentlyContinue
# أي عملية ظاهرة = أغلق البرنامج الحقيقي يدويًا أولًا، لا قتل قسري
```

### 1) بصمة القاعدة الحقيقية قبل (قراءة فقط، إثبات عدم اللمس)

```powershell
$RealDb = Join-Path $env:LOCALAPPDATA 'TripleA_UserData\database.db'
if (Test-Path $RealDb) {
  $f = Get-Item $RealDb
  "before size=$($f.Length) mtime=$($f.LastWriteTimeUtc.ToString('o')) sha256=$((Get-FileHash $RealDb -Algorithm SHA256).Hash)" |
    Set-Content (Join-Path $Art 'real-db-fingerprint-before.txt') -Encoding UTF8
} else { 'before: no default real database file' |
    Set-Content (Join-Path $Art 'real-db-fingerprint-before.txt') -Encoding UTF8 }
```

تنبيه صدق: هذا يبصم المسار الافتراضي فقط؛ إن كان للمكتب مسار
قاعدة مخصص في الإعدادات فلا يُنقَّب عنه — الضمان الأساسي هو
علامة البرتابل ومسارات `TrialData` الظاهرة في اللقطات، والبصمة
شاهد إضافي لا وحيد. لا تُنسخ القاعدة الحقيقية ولا تدخل الأدلة.

### 2) هوية المصدر والبيئة (الإثبات مربوط بما شُغِّل فعلًا)

```powershell
Set-Location $Src
git rev-parse HEAD            | Tee-Object (Join-Path $Art 'source-identity.txt')
git branch --show-current     | Tee-Object -Append (Join-Path $Art 'source-identity.txt')
git status --porcelain=v1     | Tee-Object -Append (Join-Path $Art 'source-identity.txt')
dotnet --info                 | Tee-Object (Join-Path $Art 'dotnet-info.txt')
[System.Environment]::OSVersion.VersionString |
  Tee-Object (Join-Path $Art 'os-version.txt')
```

شرط: شجرة نظيفة (`status` فارغ). إن لم تكن نظيفة فالإثبات يخص
الشجرة المتسخة لا الـcommit وحده: يُرفق `git diff --stat` وبصمة
`git diff` إلى الأدلة ويُقال ذلك صراحة في التقرير — لا ادعاء
إثبات commit نظيف.

### 3) البناء Release (نفس أوامر الـworkflow)

```powershell
dotnet build SimpleAccountingAppNew.csproj -c Release --nologo -p:EnableWindowsTargeting=true 2>&1 |
  Tee-Object (Join-Path $Art 'build-app.log')
if ($LASTEXITCODE -ne 0) { throw "build app failed: $LASTEXITCODE" }
dotnet build SimpleAccountingAppNew.Tests/SimpleAccountingAppNew.Tests.csproj -c Release --nologo -p:EnableWindowsTargeting=true 2>&1 |
  Tee-Object (Join-Path $Art 'build-tests.log')
if ($LASTEXITCODE -ne 0) { throw "build tests failed: $LASTEXITCODE" }
```

### 4) الاختبارات كاملة + `.trx`

```powershell
New-Item -ItemType Directory -Force -Path (Join-Path $Art 'test-results') | Out-Null
dotnet test SimpleAccountingAppNew.Tests/SimpleAccountingAppNew.Tests.csproj -c Release --no-build --nologo -p:EnableWindowsTargeting=true --logger "trx;LogFileName=xunit.trx" --results-directory (Join-Path $Art 'test-results') 2>&1 |
  Tee-Object (Join-Path $Art 'test-console.log')
$testExit = $LASTEXITCODE
[xml]$trx = Get-Content (Join-Path $Art 'test-results\xunit.trx')
$trx.TestRun.ResultSummary.Counters |
  Format-List | Tee-Object (Join-Path $Art 'test-counters.txt')
if ($testExit -ne 0) { throw "tests failed: $testExit (see xunit.trx)" }
```

يُحفظ `xunit.trx` كما هو داخل حزمة الأدلة (قاعدة سند: الـ`.trx`
داخل الحزمة؛ هنا لا رقم CI لأن التشغيل محلي، فيُستبدل به معرّف
التشغيل = التاريخ + shortsha في اسم مجلد الإثبات وبيان الأدلة).

### 5) الدخان المعزول (قاعدة نظيفة مؤقتة، بلا واجهة)

```powershell
$Exe = Get-ChildItem $Src -Recurse -Filter 'TRIPLE.A.exe' |
  Where-Object { $_.FullName -match '\\bin\\Release\\' } |
  Select-Object -First 1 -ExpandProperty FullName
$SmokeDir = Join-Path $Art 'smoke'
New-Item -ItemType Directory -Force -Path $SmokeDir | Out-Null
$p = Start-Process -FilePath $Exe -ArgumentList @('--smoke-test', "`"$SmokeDir`"") -PassThru -Wait
Get-Content (Join-Path $SmokeDir 'smoke-result.txt')
if ($p.ExitCode -ne 0) { throw "isolated smoke failed: $($p.ExitCode)" }
```

هذا ينشئ قاعدة جديدة داخل `$SmokeDir` وحده، يرحّلها، ينشئ
مديرًا أول ويتحقق من دخوله ومن موارد الصفحات الأساسية
(`Services/SmokeTest.cs`)، ولا يلمس إعدادات أو قاعدة حقيقية.
بديل مكافئ: `tools\smoke-test.ps1 -ExePath $Exe -SkipShortcutCheck`
(**بلا** `-LaunchRealApp` إطلاقًا).

### 6) برتابل تجريبي + أول تشغيل على قاعدة نظيفة/مؤقتة

```powershell
$Portable = Join-Path $Art 'portable'
dotnet publish SimpleAccountingAppNew.csproj -c Release -r win-x64 --self-contained true -o $Portable --nologo 2>&1 |
  Tee-Object (Join-Path $Art 'publish-portable.log')
if ($LASTEXITCODE -ne 0) { throw "publish failed: $LASTEXITCODE" }
Copy-Item (Join-Path $Src 'version.json') $Portable -Force
Set-Content (Join-Path $Portable 'TRIPLEA-PORTABLE-TRIAL.txt') 'portable trial - isolated TrialData' -Encoding UTF8
Test-Path (Join-Path $Portable 'TrialData')   # يجب أن يكون False قبل أول تشغيل
```

كلمة سر حساب التجربة تُضبط في جلسة PowerShell نفسها دون أن
تظهر في أي سجل/أدلة (البرنامج يقرأ `TRIPLEA_TRIAL_PASSWORD`
وإلا ولّدها وحفظها داخل جذر التجربة — `Services/TrialModeService.cs:11-63`):

```powershell
$sec = Read-Host 'Trial password (throwaway, device only)' -AsSecureString
$env:TRIPLEA_TRIAL_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringAuto(
  [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec))
Start-Process -FilePath (Join-Path $Portable 'TRIPLE.A.exe')
```

يدويًا بعدها، بالترتيب، مع لقطة عند كل محطة (التسمية في القسم
التالي): شاشة الدخول وعليها ما يدل على النسخة التجريبية ← دخول
بحساب التجربة ← الرئيسية وشريط «نسخة تجربة معزولة» ظاهر ← إغلاق
رشيق من داخل البرنامج ← إعادة تشغيل ودخول ثانٍ ← الرئيسية.
ثم في PowerShell:

```powershell
Remove-Item Env:\TRIPLEA_TRIAL_PASSWORD
Get-Item (Join-Path $Portable 'TrialData\database.db') |
  Select-Object FullName, Length, LastWriteTimeUtc |
  Tee-Object (Join-Path $Art 'trial-db.txt')
```

إن ظهرت شاشة «إعداد أول تشغيل» بدل دخول تجريبي جاهز، تُوثَّق
كما ظهرت ويُنشأ مدير تجريبي ببيانات مؤقتة على الجهاز فقط —
لا يُفرض سيناريو، والملاحظة تدخل التقرير حرفيًا.

### 7) لقطات فاتح/داكن (نفس الصفحات، الوضعان)

التبديل من زر/قائمة المظهر داخل البرنامج (الوضع محفوظ داخل
بروفايل التجربة وحده — `Views/Ui/ThemeService.cs:24-25,105-117`)،
لا من إعدادات ويندوز. النافذة مكبّرة، دقة الشاشة ونسبة التحجيم
تُكتبان في بيان الأدلة. الحد الأدنى، بترتيب الالتقاط:

| # | اللقطة | فاتح | داكن |
|---|---|---|---|
| 1 | الرئيسية (شريط التجربة + الشريط الجانبي مفتوح مجموعة) | `10-home-light.png` | `10-home-dark.png` |
| 2 | العملاء (جدول كتابة/قائمة) | `11-clients-light.png` | `11-clients-dark.png` |
| 3 | حسابات/خزينة (جدول مالي) | `12-accounts-light.png` | `12-accounts-dark.png` |
| 4 | الإعدادات | `13-settings-light.png` | `13-settings-dark.png` |
| 5 | قائمة علوية مفتوحة + قائمة منسدلة مفتوحة | `14-menus-light.png` | `14-menus-dark.png` |
| 6 | شاشة دخول التجربة (قبل الدخول أو بعد خروج) | `09-login-light.png` | `09-login-dark.png` |

فحص كل لقطة قبل اعتمادها (قواعد الباشمهندس الثابتة): نص أبيض
نقي على الداكن وأسود نقي على الفاتح في كل صفحة وقائمة ومنسدلة؛
جداول الكتابة بلا تظليل؛ لا أسود على داكن ولا أبيض على فاتح؛
عربي RTL سليم غير معكوس؛ لا قصّ/تراكب عند التكبير؛ زر الخروج
واضح أسفل الشريط الجانبي؛ شريط النسخة التجريبية ظاهر في كل
لقطة داخلية (شاهد العزل). أي عيب = لقطة كما هي + سطر في
التقرير، لا إصلاح في نفس الجولة دون قرار.

### 8) طباعة/تصدير من بيانات وهمية فقط

داخل التجربة وحدها: عميل وهمي واحد + حركة قبض وهمية واحدة، ثم
كشف حسابه: معاينة طباعة (لقطة `20-print-preview.png`) وتصدير
PDF إلى `$Art` (`20-statement-trial.pdf`). فحص الـPDF: عربي
سليم الاتجاه، ترويسة/تذييل، إجمالي يطابق الحركة الوهمية، عدد
صفحات معقول، لا قصّ أعمدة. **لا إرسال لطابعة فعلية** في هذه
الجولة إلا بإذن صريح بورقة واحدة؛ المعاينة+PDF تثبتان التصيير،
والطباعة الفعلية على طابعة المكتب بند منفصل يُقال إنه لم يُثبت
إن لم يُنفَّذ. (مسار الطباعة عبر النظام نفسه يفحص صلاحية Print
مركزيًا — `Services/ShellPrintService.cs:45-57` — لكنه يرسل
للتطبيق المقترن، فلا يُستدعى هنا.)

### 9) بصمة بعد + حزمة الأدلة

```powershell
# تكرار خطوة 1 باسم real-db-fingerprint-after.txt ثم:
Compare-Object (Get-Content (Join-Path $Art 'real-db-fingerprint-before.txt')) `
               (Get-Content (Join-Path $Art 'real-db-fingerprint-after.txt'))
# لا مخرجات = البصمة لم تتغير
```

بيان أدلة `evidence-manifest.txt` داخل `$Art`: التاريخ/الوقت،
الـcommit والفرع وحالة الشجرة، نسخة .NET وويندوز، أكواد خروج
كل خطوة، عدّادات `.trx` (إجمالي/ناجح/فاشل)، نتيجة الدخان،
قائمة اللقطات والـPDF، نتيجة مقارنة البصمة، وما **لم** يُثبت
(مثبّت نظيف، طباعة فعلية، PostgreSQL إنتاجي). ثم:

```powershell
$Zip = Join-Path $Proof 'windows-proof-evidence.zip'
Compress-Archive -Path (Join-Path $Art '*') -DestinationPath $Zip -CompressionLevel Optimal
Get-FileHash $Zip -Algorithm SHA256 | Format-List
```

ممنوع دخول الحزمة: أي قاعدة بيانات (حقيقية أو تجريبية)، كلمات
سر، لقطات من البرنامج الحقيقي، مجلد النشر نفسه. الحزمة =
سجلات + `.trx` + لقطات تجربة + PDF وهمي + بيان وبصمات.

## معيار نجاح/فشل الجولة (يُقال كما هو)

- **إثبات كامل**: بناء 0 أخطاء، اختبارات كلها خضراء بعدّادات
  `.trx`، دخان معزول `SMOKE OK`، أول تشغيل تجريبي نظيف +
  إعادة فتح ناجحة، لقطات الوضعين بلا عيب مانع، PDF سليم،
  بصمة الحقيقية ثابتة.
- **إثبات جزئي**: أي بند أحمر يُسمّى باسمه وخطئه الحرفي، وما
  نجح قبله يبقى مثبتًا بحدوده — لا تعميم.
- **لا يُدَّعى من هذه الجولة**: تثبيت نظيف بالمثبّت، ترقية فوق
  نسخة قائمة، قاعدة المكتب الحقيقية أو ترحيلها، PostgreSQL
  الإنتاجي، طباعة فعلية، توقيع تحديثات، ETA. كلها بنود أخرى.

## بديل Actions بعد 1 يناير 2027

عند عودة الحصة: تشغيل `windows-test.yml` كما هو على الـcommit
نفسه (جهاز CI نظيف يحتمل خطواته المدمرة محليًا)، وأرشفة
`artifacts/` (`.trx` + لقطات + سجلات) مع رقم التشغيل. ذلك
يثبت أيضًا المثبّت وأول تشغيل نظيفًا (`ci-first-run`)، وهو ما
لا تثبته جولة جهاز المكتب الآمنة أعلاه.
