# TRIPLE.A Release Script — طريقة الإصدار الحالية (من v02.18.00)
#
# خطوات الإصدار كاملة كما ينفذها هذا السكربت:
#   1. فحوص مسبقة: أدوات (git/dotnet/gh)، فرع main، تسجيل دخول gh،
#      وحارس ملفات حساسة قد يبتلعها git add.
#   2. رفع النسخة: مصدرها الواحد csproj الرئيسي (Version)
#      ومنه يولّد SDK سمات التجميع؛ والسكربت يشتق منه
#      version.json وInstaller (csproj + Program.cs).
#      ملحوظة: ReleaseNotes في version.json تُكتب بصيغة عامة؛
#      عدّلها يدويًا قبل التشغيل إن أردت نصًا خاصًا بالإصدار،
#      واكتب CHANGELOG-<النسخة>.md بنفسك (السكربت لا يخترع نصًا).
#   3. بناء التطبيق ونشره مجلد ملفات self-contained
#      (publish_vX.Y.Z، بلا PublishSingleFile للتطبيق).
#   4. بيان التحديث الجزئي manifest.json: كل ملفات مجلد النشر
#      بمسارات نسبية وبصمة SHA-256 وحجم لكل ملف + نسخة الإصدار،
#      وحزمة triplea.vX.Y.Z.delta.zip بالملفات المتغيرة عن
#      الإصدار السابق فقط. أساس المقارنة: بيان الإصدار السابق
#      يُجلب من GitHub (TripleA-Releases) تلقائيًا، أو يُمرَّر
#      -PreviousManifestPath لملف بيان محلي، أو
#      -PreviousPublishDir لمجلد نشر الإصدار السابق (لازم عند
#      الانتقال من إصدار قبل v02.18.00 لم ينشر بيانًا). إن تعذر
#      الأساس كله خرجت الحزمة الجزئية فارغة بتحذير صريح، وعندها
#      يرجع العملاء تلقائيًا للحزمة الكاملة — لا تحديث ناقص.
#   5. payload.zip من مجلد النشر إلى Installer/ وبناء المثبّت
#      المخصص WPF ملفًا واحدًا self-contained بمكتباته الأصلية
#      مضمّنة (IncludeNativeLibrariesForSelfExtract في csproj —
#      غيابها أسقط v02.16.09 صامتًا)، والتحقق أنه ملف واحد بلا
#      ملفات جانبية، وتسميته Releases/triplea.vX.Y.Z.exe.
#   6. بصمة .sha256 مرافقة لكل أصل: المثبّت والبيان والحزمة
#      الجزئية (البرنامج يرفض أي أصل بلا بصمة أو ببصمة مخالفة).
#   7. git commit وpush إلى origin/main (مع فحص staged حساس).
#   8. نشر GitHub Release على ahmedalhawy3/TripleA-Releases
#      بالأصول الستة، ثم التحقق أن latest هو هذا الإصدار.
#
# انتقال التحديث الجزئي: من هم على نسخة قبل v02.18.00 يصلهم
# الإصدار بالحزمة الكاملة كالمعتاد؛ الجزئي يعمل من التحديث
# التالي لمن صار على v02.18.00 أو أحدث وحدّث إصدارًا بإصدار.
#
# كل أمر خارجي (git/gh/dotnet) يُفحص كود خروجه فورًا عبر
# Assert-StepSucceeded ويتوقف السكربت عند أول فشل برسالة عربية
# تسمي الخطوة — لا نجاح كاذب ولا إصدار نصف منشور بصمت.
# مكتبات مجانية فقط: لا أداة هنا سوى .NET وgit وgh.
#
# تنبيه حجم الجزئي: ابنِ بنفس نسخة SDK/حزمة تشغيل الإصدار
# السابق؛ اختلافها يغيّر بصمات ملفات التشغيل كلها (~443 ملفًا)
# فينتفخ delta.zip من بضعة ميجابايت إلى عشراتها (يبقى صحيحًا
# وأصغر من الكاملة، لكنه يهزم الغرض). global.json الموجود
# يضع حدًا أدنى 8.0.100 مع rollForward=latestFeature، فلا
# يثبّت نسخة SDK بعينها ولا يضمن تطابقها بين إصدارين؛
# التطابق مسؤولية جهاز الإصدار (تحقق بـdotnet --version).

param(
    [Parameter(Mandatory = $false)]
    [string]$Version = "",
    [Parameter(Mandatory = $false)]
    [string]$PreviousManifestPath = "",
    [Parameter(Mandatory = $false)]
    [string]$PreviousPublishDir = "",
    # بناء الأصول فقط بلا commit/push/نشر (للتجربة والفحص)
    [switch]$SkipPublish
)

function Write-ColorOutput($ForegroundColor) {
    $fc = $host.UI.RawUI.ForegroundColor
    $host.UI.RawUI.ForegroundColor = $ForegroundColor
    if ($args) { Write-Output $args }
    $host.UI.RawUI.ForegroundColor = $fc
}

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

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

$projectPath = if ([string]::IsNullOrEmpty($PSScriptRoot)) {
    (Get-Location).Path
} else { $PSScriptRoot }
if (-not (Test-Path (Join-Path $projectPath "SimpleAccountingAppNew.csproj"))) {
    Write-ColorOutput Red "✗ توقف: لا يوجد SimpleAccountingAppNew.csproj في مجلد السكربت: $projectPath"
    exit 1
}
Set-Location $projectPath

# ---------- 1. فحوص مسبقة قبل تعديل أي ملف ----------
foreach ($tool in @("git", "dotnet", "gh")) {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) {
        Write-ColorOutput Red "✗ توقف: الأداة $tool غير موجودة في PATH."
        exit 1
    }
}
$currentBranch = @(git rev-parse --abbrev-ref HEAD)
Assert-StepSucceeded "قراءة فرع Git الحالي (git rev-parse)"
if ($currentBranch.Count -ne 1 -or $currentBranch[0] -ne "main") {
    Write-ColorOutput Red "✗ توقف: الإصدار يُدفع إلى origin/main لكن الفرع الحالي هو: $($currentBranch -join ', ')"
    exit 1
}
if (-not $SkipPublish) {
    $null = gh auth status 2>&1
    Assert-StepSucceeded "التحقق من تسجيل دخول GitHub CLI (gh auth status)" `
        -Hint "نفّذ gh auth login أولًا ثم أعد السكربت؛ لم يُعدَّل أي ملف إصدار بعد."
}

$sensitivePattern = '(?i)(\.(abk|pfx|p12|pem|key|snk|db|sqlite|sqlite3|bak)$|\.private\.json$|signing-key[^/]*\.json$|(^|/)\.env|client_secret[^/]*\.json$|credentials[^/]*\.json$|(^|/)token\.json$|(^|/)sync-state\.json(\.bak)?$|(^|/)restore-reconciliation\.json$|(^|/)google-token/)'
$trackedFiles = @(git ls-files)
Assert-StepSucceeded "فحص الملفات الحساسة المتتبعة (git ls-files)"
$untrackedFiles = @(git ls-files --others --exclude-standard)
Assert-StepSucceeded "فحص الملفات الحساسة غير المتتبعة (git ls-files --others)"
$sensitiveFiles = @(@($trackedFiles) + @($untrackedFiles) |
    Where-Object { $_ -match $sensitivePattern })
if ($sensitiveFiles.Count -gt 0) {
    Write-ColorOutput Red "✗ توقف: ملفات حساسة قد تُرفع مع الإصدار:"
    $sensitiveFiles | ForEach-Object { Write-ColorOutput Red "   $_" }
    Write-ColorOutput Red "انقلها خارج مجلد المشروع أو أضفها إلى .gitignore ثم أعد المحاولة."
    exit 1
}

# النسخة الحالية (قبل الرفع) هي أساس الحزمة الجزئية
$csprojPath = Join-Path $projectPath "SimpleAccountingAppNew.csproj"
$csprojContent = [System.IO.File]::ReadAllText(
    $csprojPath, [System.Text.Encoding]::UTF8)
if ($csprojContent -notmatch '<Version>(\d+)\.(\d+)\.(\d+)</Version>') {
    Write-ColorOutput Red "✗ توقف: لم يتم العثور على إصدار رقمي ثلاثي في csproj."
    exit 1
}
$previousNumbers = @([int]$matches[1], [int]$matches[2], [int]$matches[3])
# صيغة العرض الموحدة غير مبطّنة (v3.1.5) مطابقة AppVersion.Display
# وversion.json والمثبّت؛ الوسم المبطّن القديم (v02.18.61) يبقى
# مرشحًا احتياطيًا فقط عند جلب بيان الإصدار السابق من GitHub.
$PreviousDisplayVersion = "v$($previousNumbers[0]).$($previousNumbers[1]).$($previousNumbers[2])"
$PreviousPaddedTag = 'v{0:00}.{1:00}.{2:00}' -f `
    $previousNumbers[0], $previousNumbers[1], $previousNumbers[2]

if ([string]::IsNullOrEmpty($Version)) {
    $Version = "$($previousNumbers[0]).$($previousNumbers[1]).$($previousNumbers[2] + 1)"
}
if ($Version -notmatch '^[vV]?(\d+)\.(\d+)\.(\d+)$') {
    Write-ColorOutput Red "✗ توقف: صيغة الإصدار يجب أن تكون ثلاثة أرقام مثل 3.1.5 أو v3.1.5، لا: $Version"
    exit 1
}
$versionNumbers = @([int]$matches[1], [int]$matches[2], [int]$matches[3])
$NumericVersion = "$($versionNumbers[0]).$($versionNumbers[1]).$($versionNumbers[2])"
$DisplayVersion = "v$NumericVersion"

Write-ColorOutput Green "=========================================="
Write-ColorOutput Green "TRIPLE.A Release - $DisplayVersion (السابق $PreviousDisplayVersion)"
Write-ColorOutput Green "=========================================="

# إغلاق البرنامج رشيقًا إن كان يعمل حتى لا تُقفل ملفاته أثناء البناء
try {
    $runningApp = Get-Process -Name "TRIPLE.A" -ErrorAction SilentlyContinue
    if ($runningApp) {
        foreach ($proc in $runningApp) { $null = $proc.CloseMainWindow() }
        $deadline = (Get-Date).AddSeconds(15)
        while ((Get-Process -Name "TRIPLE.A" -ErrorAction SilentlyContinue) `
                -and (Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 500
        }
        $stillRunning = Get-Process -Name "TRIPLE.A" -ErrorAction SilentlyContinue
        if ($stillRunning) {
            Write-ColorOutput Yellow "- لم يستجب البرنامج للإغلاق الرشيق؛ سيُقتل قسريًا حتى لا تُقفل ملفاته أثناء البناء"
            $stillRunning | Stop-Process -Force
            Start-Sleep -Seconds 2
        }
    }
} catch {
    Write-ColorOutput Yellow "- تعذّر إغلاق البرنامج تلقائيًا؛ أغلقه يدويًا إن كان يعمل."
}

# ---------- 2. رفع النسخة في مواضعها كلها ----------
$utf8Bom = New-Object System.Text.UTF8Encoding($true)
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Update-FileText {
    param([string]$Path, [string]$Pattern, [string]$Replacement,
          [string]$What, [bool]$Bom = $true)
    $content = [System.IO.File]::ReadAllText($Path, [System.Text.Encoding]::UTF8)
    if ($content -notmatch $Pattern) {
        Write-ColorOutput Red "✗ توقف: لم يُعثر على $What في $Path لتحديثه."
        exit 1
    }
    $content = $content -replace $Pattern, $Replacement
    $encoding = if ($Bom) { $utf8Bom } else { $utf8NoBom }
    [System.IO.File]::WriteAllText($Path, $content, $encoding)
}

Write-ColorOutput Yellow "1. تحديث النسخة إلى $DisplayVersion في مصدرها الواحد ومشتقاتها..."
Update-FileText $csprojPath '<Version>.*?</Version>' `
    "<Version>$NumericVersion</Version>" "<Version>"
$installerCsproj = Join-Path $projectPath "Installer\TRIPLE.A-Setup.csproj"
Update-FileText $installerCsproj '<AssemblyName>.*?</AssemblyName>' `
    "<AssemblyName>TRIPLE.A-Setup-$DisplayVersion</AssemblyName>" "AssemblyName المثبّت"
Update-FileText $installerCsproj '<ProductName>.*?</ProductName>' `
    "<ProductName>TRIPLE.A $DisplayVersion Setup</ProductName>" "ProductName المثبّت"
Update-FileText $installerCsproj '<Version>.*?</Version>' `
    "<Version>$NumericVersion</Version>" "نسخة المثبّت"
Update-FileText (Join-Path $projectPath "Installer\Program.cs") `
    'VersionDisplay = ".*?"' "VersionDisplay = ""$DisplayVersion""" `
    "VersionDisplay في المثبّت"
$versionJson = [ordered]@{
    Version = $DisplayVersion
    ReleaseDate = (Get-Date).ToString("yyyy-MM-dd")
    ReleaseNotes = "الإصدار $DisplayVersion"
} | ConvertTo-Json
[System.IO.File]::WriteAllText(
    (Join-Path $projectPath "version.json"), $versionJson, $utf8NoBom)
Write-ColorOutput Green "✓ حُدّثت النسخة في csproj (المصدر الواحد) واشتُق منها version.json والمثبّت"

# ---------- 3. بناء التطبيق ونشره ----------
Write-ColorOutput Yellow "2. بناء التطبيق..."
dotnet build -c Release --nologo
Assert-StepSucceeded "بناء التطبيق (dotnet build)"
Write-ColorOutput Yellow "3. نشر التطبيق مجلد ملفات self-contained..."
$publishPath = "publish_v$NumericVersion"
if (Test-Path $publishPath) { Remove-Item $publishPath -Recurse -Force }
dotnet publish -c Release -r win-x64 --self-contained -o $publishPath --nologo
Assert-StepSucceeded "نشر التطبيق (dotnet publish)"
Copy-Item "version.json" $publishPath -Force
$publishFullPath = (Resolve-Path $publishPath).Path
Write-ColorOutput Green "✓ نُشر في $publishPath"

# ---------- 4. البيان والحزمة الجزئية ----------
# بصمات كل ملفات النشر بمسارات نسبية بفواصل /
function Get-PublishFileMap {
    param([string]$Root)
    $map = [ordered]@{}
    Get-ChildItem -Path $Root -Recurse -File | Sort-Object FullName |
        ForEach-Object {
            $relative = $_.FullName.Substring($Root.Length).
                TrimStart('\', '/').Replace('\', '/')
            $map[$relative] = [ordered]@{
                path = $relative
                sha256 = (Get-FileHash -Path $_.FullName -Algorithm SHA256).
                    Hash.ToLowerInvariant()
                size = $_.Length
            }
        }
    return $map
}

Write-ColorOutput Yellow "4. إنتاج بيان التحديث الجزئي والحزمة الجزئية..."
$fileMap = Get-PublishFileMap $publishFullPath

# أساس المقارنة: بيان سابق ممرر، أو مجلد نشر سابق، أو بيان
# الإصدار السابق من GitHub. الغياب الكلي = حزمة فارغة بتحذير.
$previousHashes = @{}
$baseVersion = $null
if (-not [string]::IsNullOrEmpty($PreviousManifestPath)) {
    $previousManifest = Get-Content $PreviousManifestPath -Raw `
        -Encoding UTF8 | ConvertFrom-Json
    foreach ($file in $previousManifest.files) {
        $previousHashes[$file.path] = $file.sha256
    }
    $baseVersion = $previousManifest.version
} elseif (-not [string]::IsNullOrEmpty($PreviousPublishDir)) {
    $previousMap = Get-PublishFileMap (Resolve-Path $PreviousPublishDir).Path
    foreach ($key in $previousMap.Keys) {
        $previousHashes[$key] = $previousMap[$key].sha256
    }
    $baseVersion = $PreviousDisplayVersion
} else {
    $tempManifestDir = Join-Path ([System.IO.Path]::GetTempPath()) `
        ("triplea-prev-manifest-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $tempManifestDir | Out-Null
    # الوسم الحالي غير المبطّن أولًا، ثم المبطّن القديم (قبل v3)
    foreach ($previousTag in @($PreviousDisplayVersion, $PreviousPaddedTag) |
            Select-Object -Unique) {
        gh release download $previousTag `
            --repo ahmedalhawy3/TripleA-Releases `
            --pattern "manifest.json" --dir $tempManifestDir 2>$null
        if ($LASTEXITCODE -eq 0 -and
                (Test-Path (Join-Path $tempManifestDir "manifest.json"))) {
            break
        }
    }
    if ($LASTEXITCODE -eq 0 -and
            (Test-Path (Join-Path $tempManifestDir "manifest.json"))) {
        $previousManifest = Get-Content `
            (Join-Path $tempManifestDir "manifest.json") -Raw `
            -Encoding UTF8 | ConvertFrom-Json
        foreach ($file in $previousManifest.files) {
            $previousHashes[$file.path] = $file.sha256
        }
        $baseVersion = $previousManifest.version
    } else {
        Write-ColorOutput Yellow "⚠ تعذر جلب بيان $PreviousDisplayVersion من GitHub (إصدار قبل التحديث الجزئي؟). ستخرج الحزمة الجزئية فارغة وسيرجع العملاء للحزمة الكاملة. مرّر -PreviousPublishDir لمجلد نشر الإصدار السابق إن وُجد."
    }
    Remove-Item $tempManifestDir -Recurse -Force -ErrorAction SilentlyContinue
}

$deltaFiles = @($fileMap.Keys | Where-Object {
    -not $previousHashes.ContainsKey($_) -or
    $previousHashes[$_] -ne $fileMap[$_].sha256
})
$deltaAssetName = "triplea.$DisplayVersion.delta.zip"
$manifest = [ordered]@{
    version = $DisplayVersion
    baseVersion = $baseVersion
    deltaAsset = $deltaAssetName
    deltaFiles = @($deltaFiles)
    files = @($fileMap.Values)
}

$releasesDir = Join-Path $projectPath "Releases"
New-Item -ItemType Directory -Path $releasesDir -Force | Out-Null
$manifestPath = Join-Path $releasesDir "manifest.json"
[System.IO.File]::WriteAllText($manifestPath,
    ($manifest | ConvertTo-Json -Depth 5), $utf8NoBom)

# حزمة جزئية zip بمسارات نسبية بفواصل / عبر .NET مباشرة
# (Compress-Archive يسطّح المسارات فلا يصلح هنا)
Add-Type -AssemblyName System.IO.Compression.FileSystem
function New-ZipFromFiles {
    param([string]$ZipPath, [string]$Root, [string[]]$RelativePaths)
    if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
    $archive = [System.IO.Compression.ZipFile]::Open(
        $ZipPath, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($relative in $RelativePaths) {
            $source = Join-Path $Root ($relative.Replace('/', '\'))
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive, $source, $relative,
                [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally { $archive.Dispose() }
}

$deltaZipPath = Join-Path $releasesDir $deltaAssetName
New-ZipFromFiles $deltaZipPath $publishFullPath @($deltaFiles)
$deltaSize = (Get-Item $deltaZipPath).Length
Write-ColorOutput Green "✓ البيان: $($fileMap.Count) ملفًا؛ الحزمة الجزئية: $($deltaFiles.Count) ملفًا متغيرًا عن $baseVersion، حجمها $deltaSize بايت"

# ---------- 5. المثبّت الكامل ملفًا واحدًا ----------
Write-ColorOutput Yellow "5. بناء المثبّت الكامل..."
New-ZipFromFiles (Join-Path $projectPath "Installer\payload.zip") `
    $publishFullPath @($fileMap.Keys)
$setupOutDir = Join-Path $releasesDir "setup-out"
if (Test-Path $setupOutDir) { Remove-Item $setupOutDir -Recurse -Force }
dotnet publish "Installer\TRIPLE.A-Setup.csproj" -c Release -r win-x64 `
    --self-contained -o $setupOutDir --nologo
Assert-StepSucceeded "بناء المثبّت (dotnet publish Installer)"
$setupFiles = @(Get-ChildItem $setupOutDir -File)
if ($setupFiles.Count -ne 1 -or $setupFiles[0].Extension -ne ".exe") {
    Write-ColorOutput Red "✗ توقف: مخرجات المثبّت ليست ملفًا واحدًا بلا ملفات جانبية:"
    $setupFiles | ForEach-Object { Write-ColorOutput Red "   $($_.Name)" }
    Write-ColorOutput Red "تحقق من PublishSingleFile وIncludeNativeLibrariesForSelfExtract في Installer csproj."
    exit 1
}
$installerPath = Join-Path $releasesDir "triplea.$DisplayVersion.exe"
Copy-Item $setupFiles[0].FullName $installerPath -Force
$installerSize = (Get-Item $installerPath).Length
Write-ColorOutput Green "✓ المثبّت ملف واحد: $installerPath ($installerSize بايت)"

# ---------- 6. بصمات الأصول ----------
function Write-ChecksumFile {
    param([string]$AssetPath)
    $hash = (Get-FileHash -Path $AssetPath -Algorithm SHA256).
        Hash.ToLowerInvariant()
    $name = Split-Path $AssetPath -Leaf
    Set-Content -Path "$AssetPath.sha256" -Value "$hash  $name" `
        -Encoding Ascii
    return $hash
}
$installerHash = Write-ChecksumFile $installerPath
$manifestHash = Write-ChecksumFile $manifestPath
$deltaHash = Write-ChecksumFile $deltaZipPath
Write-ColorOutput Green "✓ بصمات SHA-256: المثبّت $installerHash"
Write-ColorOutput Green "✓                 البيان $manifestHash"
Write-ColorOutput Green "✓                 الجزئية $deltaHash"

# ---------- 6ب. سجل المفاتيح وبيان الإصدار الموقّعان ----------
# سلسلة ثقة من مستويين (docs/UPDATE-SIGNING-KEYS.md): سجل
# مفاتيح وقّعته عتبة مفاتيح جذر غير متصلة يأذن بمفتاح إصدار
# يوقّع بيان الإصدار. المتغيرات (مسارات خارج المستودع حتمًا):
#   TRIPLEA_UPDATE_SIGNING_KEY  مفتاح الإصدار الخاص المشفر
#   TRIPLEA_UPDATE_KEYRING      سجل المفاتيح الساري
#   TRIPLEA_UPDATE_KEYRING_SIG  توقيعات عتبة الجذر على السجل
#   TRIPLEA_UPDATE_ROOT_PUBLICS ملفات الجذر العامة (؛-مفصولة)
#                               للتحقق من السلسلة قبل النشر
# قبل مراسم المفاتيح (مفاتيح الجذر فارغة في الكود) غيابها =
# إصدار انتقالي غير موقّع كاليوم مع تحذير صريح. بعد التفعيل
# (مفاتيح جذر مضمّنة) غياب أي منها = توقف صلب قبل النشر:
# إصدار غير موقّع بعد التفعيل لا يخرج بالخطأ أبدًا.
$descriptorPath = Join-Path $releasesDir "release-descriptor.json"
$descriptorSignaturePath = "$descriptorPath.sig"
$keyringPath = Join-Path $releasesDir "update-keyring.json"
$keyringSignaturePath = "$keyringPath.sig"
$signedRelease = $false
$signingVarsSet = -not [string]::IsNullOrWhiteSpace($env:TRIPLEA_UPDATE_SIGNING_KEY) `
    -and -not [string]::IsNullOrWhiteSpace($env:TRIPLEA_UPDATE_KEYRING) `
    -and -not [string]::IsNullOrWhiteSpace($env:TRIPLEA_UPDATE_KEYRING_SIG)
$updateSignatureSource = Get-Content -Raw -Encoding UTF8 `
    (Join-Path $projectPath "Services\UpdateSignature.cs")
# كشف التسليح مغلق عند الشك: مسلّح إن لم تكن القائمة فارغة
# صراحة، أو وُجد أي مفتاح جذر مضمّن (new TrustedKey) مهما
# كانت صياغة التهيئة بعد المراسم — فلا يخرج إصدار غير موقّع
# بعد التفعيل بسبب اختلاف تنسيق.
$signingArmed = ($updateSignatureSource -notmatch `
    'ProductionRootKeys\s*=\s*Array\.Empty') `
    -or ($updateSignatureSource -match 'new\s+TrustedKey\s*\(')
if ($signingVarsSet) {
    foreach ($requiredFile in @($env:TRIPLEA_UPDATE_SIGNING_KEY,
            $env:TRIPLEA_UPDATE_KEYRING, $env:TRIPLEA_UPDATE_KEYRING_SIG)) {
        if (-not (Test-Path $requiredFile)) {
            Write-ColorOutput Red "✗ توقف: ملف توقيع/سجل غير موجود: $requiredFile"
            exit 1
        }
    }
    Copy-Item $env:TRIPLEA_UPDATE_KEYRING $keyringPath -Force
    Copy-Item $env:TRIPLEA_UPDATE_KEYRING_SIG $keyringSignaturePath -Force
    $keyringVersion = (Get-Content -Raw -Encoding UTF8 $keyringPath |
        ConvertFrom-Json).keyringVersion
    if ($null -eq $keyringVersion -or $keyringVersion -lt 1) {
        Write-ColorOutput Red "✗ توقف: رقم سجل مفاتيح التحديث غير صالح."
        exit 1
    }
    $descriptorMinVersion = if ([string]::IsNullOrWhiteSpace($env:TRIPLEA_UPDATE_MIN_VERSION)) { "v2.18.0" } else { $env:TRIPLEA_UPDATE_MIN_VERSION }
    $descriptorDays = if ([string]::IsNullOrWhiteSpace($env:TRIPLEA_UPDATE_DESCRIPTOR_DAYS)) { "90" } else { $env:TRIPLEA_UPDATE_DESCRIPTOR_DAYS }
    dotnet run --project (Join-Path $projectPath "tools\UpdateSigner") -- `
        descriptor $DisplayVersion $descriptorMinVersion $descriptorDays `
        $keyringVersion $descriptorPath $installerPath $manifestPath $deltaZipPath
    Assert-StepSucceeded "بناء بيان الإصدار (UpdateSigner descriptor)"
    dotnet run --project (Join-Path $projectPath "tools\UpdateSigner") -- `
        sign $env:TRIPLEA_UPDATE_SIGNING_KEY $descriptorPath $descriptorSignaturePath
    Assert-StepSucceeded "توقيع بيان الإصدار (UpdateSigner sign)"
    if (-not [string]::IsNullOrWhiteSpace($env:TRIPLEA_UPDATE_ROOT_PUBLICS)) {
        $rootPublics = @($env:TRIPLEA_UPDATE_ROOT_PUBLICS -split ';' |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
        dotnet run --project (Join-Path $projectPath "tools\UpdateSigner") -- `
            verify $keyringPath $keyringSignaturePath `
            $descriptorPath $descriptorSignaturePath @rootPublics
        Assert-StepSucceeded "التحقق من سلسلة ثقة التحديث (UpdateSigner verify)"
    } elseif ($signingArmed) {
        Write-ColorOutput Red "✗ توقف: التوقيع مفعّل وTRIPLEA_UPDATE_ROOT_PUBLICS غير مضبوط؛ لا نشر بلا تحقق سلسلة."
        exit 1
    }
    $signedRelease = $true
    Write-ColorOutput Green "✓ بيان الإصدار موقّع بسجل مفاتيح رقم ${keyringVersion}: $descriptorPath + توقيعه + السجل وتوقيعاته"
} elseif ($signingArmed) {
    Write-ColorOutput Red "✗ توقف: مفاتيح جذر التوقيع مضمّنة (التفعيل تم) ومتغيرات التوقيع/السجل ناقصة؛ إصدار غير موقّع ممنوع بعد التفعيل. انظر docs/UPDATE-SIGNING-KEYS.md §5."
    exit 1
} else {
    Write-ColorOutput Yellow "⚠ متغيرات توقيع التحديث غير مضبوطة: إصدار انتقالي غير موقّع (الأصول الستة كالمعتاد، قبل مراسم المفاتيح)."
}

if ($SkipPublish) {
    Write-ColorOutput Yellow "وضع -SkipPublish: بُنيت الأصول في Releases\ ولم يُحفظ أو يُنشر شيء."
    exit 0
}

# ---------- 7. حفظ ودفع ----------
Write-ColorOutput Yellow "6. حفظ التغييرات ودفعها..."
git add .
Assert-StepSucceeded "تجهيز التغييرات للحفظ (git add .)"
$stagedFiles = @(git diff --cached --name-only)
Assert-StepSucceeded "قراءة الملفات المجهزة للحفظ (git diff --cached --name-only)"
$stagedSensitive = @($stagedFiles |
    Where-Object { $_ -match $sensitivePattern })
if ($stagedSensitive.Count -gt 0) {
    Write-ColorOutput Red "✗ توقف: ملفات حساسة دخلت الـstaging ولن تُحفظ:"
    $stagedSensitive | ForEach-Object { Write-ColorOutput Red "   $_" }
    $null = git reset
    if ($LASTEXITCODE -ne 0) {
        Write-ColorOutput Red "✗ تحذير: فشل فكّ الـstaging أيضاً (كود الخروج: $LASTEXITCODE)؛ نفّذ git reset يدوياً."
    }
    exit 1
}
git commit -m "Release $DisplayVersion"
Assert-StepSucceeded "حفظ التغييرات محلياً (git commit)" `
    -Hint "تنبيه: الأصول بُنيت في Releases\ لكن الـcommit لم يتم؛ عالج السبب واحفظ يدوياً بدل إعادة السكربت كاملاً (إعادته ترفع النسخة مرة أخرى)."
git push origin main
Assert-StepSucceeded "دفع التغييرات إلى GitHub (git push origin main)" `
    -Hint "تنبيه: الـcommit تمّ محلياً؛ عالج سبب فشل الدفع ثم ادفع يدوياً بدل إعادة السكربت كاملاً."
Write-ColorOutput Green "✓ حُفظ ودُفع"

# ---------- 8. نشر الإصدار والتحقق ----------
Write-ColorOutput Yellow "7. نشر الإصدار على TripleA-Releases..."
$releaseNotes = "الإصدار $DisplayVersion`n" +
    "SHA-256 (المثبّت): $installerHash`n" +
    "SHA-256 (manifest.json): $manifestHash`n" +
    "SHA-256 (الحزمة الجزئية): $deltaHash"
$releaseAssets = @($installerPath, "$installerPath.sha256",
    $manifestPath, "$manifestPath.sha256", $deltaZipPath, "$deltaZipPath.sha256")
if ($signedRelease) {
    $releaseAssets += @($descriptorPath, $descriptorSignaturePath,
        $keyringPath, $keyringSignaturePath)
}
gh release create $DisplayVersion @releaseAssets `
    --repo ahmedalhawy3/TripleA-Releases `
    --title "TRIPLE.A $DisplayVersion" --notes $releaseNotes
Assert-StepSucceeded "نشر الإصدار على TripleA-Releases (gh release create)" `
    -Hint "تنبيه: الكود حُفظ ودُفع والأصول في Releases\؛ انشر الإصدار يدويًا بنفس الأصول بدل إعادة السكربت كاملاً."
$latestTag = @(gh release view --repo ahmedalhawy3/TripleA-Releases `
    --json tagName --jq .tagName)
Assert-StepSucceeded "التحقق من أحدث إصدار (gh release view)"
if ($latestTag.Count -ne 1 -or $latestTag[0] -ne $DisplayVersion) {
    Write-ColorOutput Red "✗ توقف: أحدث إصدار على TripleA-Releases هو $($latestTag -join ', ') لا $DisplayVersion."
    exit 1
}

Write-ColorOutput Green "=========================================="
Write-ColorOutput Green "تم إنشاء الإصدار $DisplayVersion ونشره بنجاح!"
Write-ColorOutput Green "المثبّت الكامل: $installerSize بايت؛ الجزئي: $deltaSize بايت ($($deltaFiles.Count) ملفًا)"
Write-ColorOutput Green "=========================================="
