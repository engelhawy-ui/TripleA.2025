# TRIPLE.A Release Script
# يقوم بكل خطوات بناء الإصدار ونشره ورفعه تلقائياً

param(
    [Parameter(Mandatory=$false)]
    [string]$Version = ""
)

# الألوان للإخراج
function Write-ColorOutput($ForegroundColor) {
    $fc = $host.UI.RawUI.ForegroundColor
    $host.UI.RawUI.ForegroundColor = $ForegroundColor
    if ($args) {
        Write-Output $args
    }
    $host.UI.RawUI.ForegroundColor = $fc
}

# أي خطأ في أوامر PowerShell الداخلية (Set-Location/Get-Content/Copy-Item...)
# يوقف السكربت فوراً بدل الاستمرار وطباعة نجاح كاذب. أما الأوامر الخارجية
# (git/gh/dotnet/ISCC) فلا يوقفها هذا الإعداد في Windows PowerShell، لذا
# تُفحص أكواد خروجها صراحةً بعد كل أمر عبر Assert-StepSucceeded.
$ErrorActionPreference = 'Stop'
# في PowerShell 7 قد يجعل هذا الإعداد فشل الأمر الخارجي خطأً مُنهياً قبل أن
# تصل إليه دالة الفحص؛ نعطّله حتى تتولى الدالة الرسالة العربية وكود الخروج.
$PSNativeCommandUseErrorActionPreference = $false

# فحص كود خروج آخر أمر خارجي: عند الفشل يوقف السكربت فوراً برسالة عربية
# تسمي الخطوة وكود خروجها، ويخرج بنفس الكود. لا تُستدعى إلا مباشرةً بعد
# الأمر الخارجي المقصود، قبل أي أمر خارجي آخر يغيّر $LASTEXITCODE.
function Assert-StepSucceeded {
    param(
        [Parameter(Mandatory = $true)][string]$StepName,
        [string]$Hint = ""
    )
    $exitCode = $LASTEXITCODE
    if ($null -eq $exitCode -or $exitCode -ne 0) {
        $shownCode = if ($null -eq $exitCode) { "غير معروف" } else { $exitCode }
        Write-ColorOutput Red "✗ توقف: فشلت خطوة «$StepName» (كود الخروج: $shownCode)."
        Write-ColorOutput Red "لم تكتمل بقية الخطوات، ولم يُعتبر الإصدار ناجحاً."
        if (-not [string]::IsNullOrEmpty($Hint)) {
            Write-ColorOutput Yellow $Hint
        }
        if ($null -eq $exitCode) { exit 1 } else { exit $exitCode }
    }
}

# الانتقال إلى مجلد المشروع
$projectPath = "E:\014\edit\SimpleAccountingAppNew"
if (-not (Test-Path $projectPath)) {
    Write-ColorOutput Red "✗ توقف: مجلد المشروع غير موجود: $projectPath"
    exit 1
}
Set-Location $projectPath

# 0. حارس أمان: توقف قبل أي بناء/نشر/رفع إذا وُجد ملف حساس قد يبتلعه
# git add . (نسخة قاعدة بيانات *.abk، شهادة *.pfx، أسرار .env*، مفاتيح،
# ملفات Google OAuth/حالة المزامنة). الملفات المتجاهلة في .gitignore لا
# تظهر هنا ولا تُرفع؛ هذا الحارس يمسك ما لو غاب التجاهل أو تتبّع ملف حساس.
$sensitivePattern = '(?i)(\.(abk|pfx|p12|pem|key|snk|db|sqlite|sqlite3|bak)$|(^|/)\.env|client_secret[^/]*\.json$|credentials[^/]*\.json$|(^|/)token\.json$|(^|/)sync-state\.json$)'
# كل أمر git يُفحص وحده فوراً: لو فشل أحدهما داخل تعبير واحد لاختفى كود
# خروجه خلف نجاح الآخر، ولفرغت القائمة فمرّ الحارس وكأنه لا ملفات حساسة.
$trackedFiles = @(git ls-files)
Assert-StepSucceeded "فحص الملفات الحساسة المتتبعة (git ls-files)"
$untrackedFiles = @(git ls-files --others --exclude-standard)
Assert-StepSucceeded "فحص الملفات الحساسة غير المتتبعة (git ls-files --others)"
$allCandidateFiles = @($trackedFiles) + @($untrackedFiles)
$sensitiveFiles = @($allCandidateFiles | Where-Object { $_ -match $sensitivePattern })
if ($sensitiveFiles.Count -gt 0) {
    Write-ColorOutput Red "✗ توقف: ملفات حساسة قد تُرفع مع الإصدار:"
    $sensitiveFiles | ForEach-Object { Write-ColorOutput Red "   $_" }
    Write-ColorOutput Red "انقلها خارج مجلد المشروع أو أضفها إلى .gitignore ثم أعد المحاولة."
    exit 1
}

# 1. قراءة الإصدار الحالي من csproj إذا لم يُحدد
if ([string]::IsNullOrEmpty($Version)) {
    $csprojContent = Get-Content "SimpleAccountingAppNew.csproj" -Raw
    if ($csprojContent -match '<Version>(.+?)</Version>') {
        $currentVersion = $matches[1]
        $versionParts = $currentVersion.Split('.')
        $versionParts[2] = [int]$versionParts[2] + 1
        $Version = $versionParts -join '.'
    } else {
        Write-ColorOutput Red "خطأ: لم يتم العثور على الإصدار في csproj"
        exit 1
    }
}

Write-ColorOutput Green "=========================================="
Write-ColorOutput Green "TRIPLE.A Release Script - Version $Version"
Write-ColorOutput Green "=========================================="

# 2. إغلاق البرنامج رشيقًا إذا كان يعمل (نافذة الإغلاق أولًا حتى
# يكمل نسخة الخروج وتحرير الأقفال؛ القتل القسري آخر حل فقط إن
# لم يستجب، مع تحذير صريح)
Write-ColorOutput Yellow "1. إغلاق البرنامج إذا كان يعمل..."
try {
    $runningApp = Get-Process -Name "TRIPLE.A" -ErrorAction SilentlyContinue
    if ($runningApp) {
        foreach ($proc in $runningApp) {
            $null = $proc.CloseMainWindow()
        }
        $deadline = (Get-Date).AddSeconds(15)
        while ((Get-Process -Name "TRIPLE.A" -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 500
        }
        $stillRunning = Get-Process -Name "TRIPLE.A" -ErrorAction SilentlyContinue
        if ($stillRunning) {
            Write-ColorOutput Yellow "- لم يستجب البرنامج للإغلاق الرشيق خلال 15 ثانية؛ سيُقتل قسريًا حتى لا تُقفل ملفاته أثناء البناء"
            $stillRunning | Stop-Process -Force
            Start-Sleep -Seconds 2
        }
        Write-ColorOutput Green "✓ تم إغلاق البرنامج"
    } else {
        Write-ColorOutput Green "✓ البرنامج لا يعمل"
    }
} catch {
    Write-ColorOutput Yellow "- تعذّر إغلاق البرنامج (أو أنه لا يعمل أصلاً)؛ إن كان يعمل فأغلقه يدوياً حتى لا تُقفل ملفاته أثناء البناء"
}

# 3. تحديث الإصدار في الملفات الثلاثة
Write-ColorOutput Yellow "2. تحديث الإصدار في الملفات..."

# صيغة العرض ست خانات v02.14.00، والرقم الرقمي 2.14.0 للمقارنة وcsproj
$versionNumbers = $Version.TrimStart('v').Split('.') | ForEach-Object { [int]$_ }
while ($versionNumbers.Count -lt 3) { $versionNumbers += 0 }
$NumericVersion = "$($versionNumbers[0]).$($versionNumbers[1]).$($versionNumbers[2])"
$PaddedVersion = '{0:00}.{1:00}.{2:00}' -f $versionNumbers[0], $versionNumbers[1], $versionNumbers[2]
$DisplayVersion = "v$PaddedVersion"

# csproj (رقمي)
$csprojContent = Get-Content "SimpleAccountingAppNew.csproj" -Raw
$csprojContent = $csprojContent -replace '<Version>.*?</Version>', "<Version>$NumericVersion</Version>"
Set-Content "SimpleAccountingAppNew.csproj" $csprojContent -NoNewline

# version.json (صيغة العرض؛ UpdateService ينزع v ويقارن رقميًا)
$jsonContent = @{
    Version = $DisplayVersion
    ReleaseDate = (Get-Date).ToString("yyyy-MM-dd")
    ReleaseNotes = "الإصدار $DisplayVersion"
} | ConvertTo-Json
Set-Content "version.json" $jsonContent

# Setup.iss (مبطّنة بلا v؛ اسم ملف المثبت يضيف v فيصبح triplea.v02.14.00)
$setupContent = Get-Content "Setup.iss" -Raw
$setupContent = $setupContent -replace 'MyAppVersion ".*?"', "MyAppVersion ""$PaddedVersion"""
Set-Content "Setup.iss" $setupContent -NoNewline

Write-ColorOutput Green "✓ تم تحديث الإصدار إلى $Version"

# 4. بناء المشروع
Write-ColorOutput Yellow "3. بناء المشروع..."
dotnet build
Assert-StepSucceeded "بناء المشروع (dotnet build)"
Write-ColorOutput Green "✓ تم البناء بنجاح"

# 5. نشر الإصدار
Write-ColorOutput Yellow "4. نشر الإصدار..."
$publishPath = "publish_v$Version"
if (Test-Path $publishPath) {
    Remove-Item $publishPath -Recurse -Force
}
dotnet publish -c Release -r win-x64 --self-contained -o $publishPath
Assert-StepSucceeded "نشر الإصدار (dotnet publish)"
Write-ColorOutput Green "✓ تم النشر بنجاح"

# 6. نسخ version.json
Write-ColorOutput Yellow "5. نسخ version.json..."
Copy-Item "version.json" $publishPath
Write-ColorOutput Green "✓ تم نسخ version.json"

# 7. إنشاء ملف التثبيت
Write-ColorOutput Yellow "6. إنشاء ملف التثبيت..."
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" "Setup.iss"
Assert-StepSucceeded "إنشاء ملف التثبيت (ISCC.exe Setup.iss)"
Write-ColorOutput Green "✓ تم إنشاء ملف التثبيت"

# 7ب. بصمة SHA-256 منشورة مع الإصدار: UpdateService يرفض تثبيت
# أي إصدار بلا أصل بصمة مرافق (triplea.v$Version.exe.sha256)
# أو ببصمة لا تطابق المثبّت المنزَّل. الصيغة قياسية sha256sum:
# "<البصمة>  <اسم الملف>" بترميز ASCII حتى تُقرأ بأي أداة.
$installerPath = "./Releases/triplea.v$Version.exe"
$checksumPath = "$installerPath.sha256"
if (-not (Test-Path $installerPath)) {
    Write-ColorOutput Red "✗ توقف: ملف المثبّت غير موجود بعد إنشائه: $installerPath"
    Write-ColorOutput Red "لن يُرفع إصدار بلا مثبّت ولا بصمة؛ تحقق من مخرجات Inno Setup واسم الملف في Setup.iss."
    exit 1
}
$installerHash = (Get-FileHash -Path $installerPath -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -Path $checksumPath -Value "$installerHash  triplea.v$Version.exe" -Encoding Ascii
Write-ColorOutput Green "✓ بصمة SHA-256 للمثبّت: $installerHash"
Write-ColorOutput Green "✓ ملف البصمة المرافق: $checksumPath"

# 8. رفع إلى GitHub (المثبّت وبصمته معًا في الريبوين)
Write-ColorOutput Yellow "7. رفع إلى GitHub..."

# الريبو الرئيسي
Write-ColorOutput Cyan "   - رفع إلى TripleA.2025..."
gh release create v$Version $installerPath $checksumPath --notes "الإصدار $Version`nSHA-256: $installerHash"
Assert-StepSucceeded "رفع الإصدار إلى TripleA.2025 (gh release create)" `
    -Hint "تنبيه: لم يُرفع شيء إلى TripleA-Releases بعد، ولم تُحفظ تغييرات Git."

# ريبو التحديثات
Write-ColorOutput Cyan "   - رفع إلى TripleA-Releases..."
gh release create v$Version $installerPath $checksumPath --repo ahmedalhawy3/TripleA-Releases --notes "الإصدار $Version`nSHA-256: $installerHash"
Assert-StepSucceeded "رفع الإصدار إلى TripleA-Releases (gh release create)" `
    -Hint "تنبيه: الرفع إلى TripleA.2025 تمّ قبل هذه الخطوة؛ لا تعيد السكربت كاملاً قبل معالجة ذلك، لأن إنشاء نفس الإصدار هناك سيفشل لوجوده، وإعادة التشغيل تزيد رقم الإصدار."

Write-ColorOutput Green "✓ تم الرفع بنجاح"

# 9. Git commit
Write-ColorOutput Yellow "8. حفظ التغييرات في Git..."
git add .
Assert-StepSucceeded "تجهيز التغييرات للحفظ (git add .)" `
    -Hint "تنبيه: الإصدار رُفع إلى GitHub بالفعل، لكن تغييرات Git لم تُحفظ."
# تحقق أخير قبل الـcommit: لا ملف حساس ضمن الـstaged، وإلا فكّ الـstaging وتوقف
# (يُقرأ الـstaged أولاً ويُفحص كود خروج git وحده، حتى لا يفرّغ فشلُه القائمةَ
# فيمرّ التحقق وكأنه لا ملفات حساسة)
$stagedFiles = @(git diff --cached --name-only)
Assert-StepSucceeded "قراءة الملفات المجهزة للحفظ (git diff --cached --name-only)"
$stagedSensitive = @($stagedFiles | Where-Object { $_ -match $sensitivePattern })
if ($stagedSensitive.Count -gt 0) {
    Write-ColorOutput Red "✗ توقف: ملفات حساسة دخلت الـstaging ولن تُحفظ:"
    $stagedSensitive | ForEach-Object { Write-ColorOutput Red "   $_" }
    $null = git reset
    if ($LASTEXITCODE -ne 0) {
        Write-ColorOutput Red "✗ تحذير: فشل فكّ الـstaging أيضاً (كود الخروج: $LASTEXITCODE)؛ نفّذ git reset يدوياً قبل أي commit."
    }
    exit 1
}
git commit -m "Release v$Version"
Assert-StepSucceeded "حفظ التغييرات محلياً (git commit)" `
    -Hint "تنبيه: الإصدار رُفع إلى GitHub بالفعل، لكن الـcommit لم يتم؛ عالج السبب واحفظ يدوياً بدل إعادة السكربت كاملاً."
git push origin main
Assert-StepSucceeded "دفع التغييرات إلى GitHub (git push origin main)" `
    -Hint "تنبيه: الـcommit تمّ محلياً والإصدار رُفع بالفعل؛ عالج سبب فشل الدفع ثم نفّذ git push origin main يدوياً بدل إعادة السكربت كاملاً."

Write-ColorOutput Green "✓ تم حفظ التغييرات"

Write-ColorOutput Green "=========================================="
Write-ColorOutput Green "تم إنشاء الإصدار $Version بنجاح!"
Write-ColorOutput Green "=========================================="
Write-ColorOutput Yellow "مسار ملف التثبيت: Releases\triplea.v$Version.exe"
Write-ColorOutput Yellow "مسار ملف البصمة: Releases\triplea.v$Version.exe.sha256 (SHA-256: $installerHash)"
