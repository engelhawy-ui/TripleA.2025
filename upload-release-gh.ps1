# رفع مثبّت جاهز + بصمته إلى إصدار GitHub واحد عبر gh CLI.
# الطريق المعتمد للإصدار الكامل هو release.ps1 (بناء+مثبّت+بصمة+
# الريبوين+commit)؛ هذا السكربت لرفع يدوي لاحق لمثبّت موجود فقط.
# صيغة الإصدار موحدة مع release.ps1/Setup.iss: مبطّنة 02.16.01،
# وسم v02.16.01، مثبّت triplea.v02.16.01.exe وبصمته .sha256 معه.
param(
    [string]$Version = "",
    [string]$RepoOwner = "ahmedalhawy3",
    [string]$RepoName = "TripleA.2025",
    [string]$ProjectDir = "",
    [string]$ReleaseDir = "",
    # حذف إصدار GitHub قائم بنفس الوسم قبل الرفع: قرار صريح فقط،
    # كان يحدث تلقائيًا فيستبدل إصدارًا منشورًا دون انتباه.
    [switch]$ForceReplace
)

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $false

function Assert-GhSucceeded([string]$StepName) {
    if ($null -eq $LASTEXITCODE -or $LASTEXITCODE -ne 0) {
        Write-Host "✗ توقف: فشلت خطوة «$StepName» (كود الخروج: $LASTEXITCODE). لم يُعتبر الرفع ناجحًا." -ForegroundColor Red
        exit 1
    }
}

# مسارات نسبية لمجلد السكربت، لا مسار جهاز ثابت
if ([string]::IsNullOrEmpty($ProjectDir)) {
    $ProjectDir = if ([string]::IsNullOrEmpty($PSScriptRoot)) { (Get-Location).Path } else { $PSScriptRoot }
}
if ([string]::IsNullOrEmpty($ReleaseDir)) {
    $ReleaseDir = Join-Path $ProjectDir "Releases"
}

if ([string]::IsNullOrEmpty($Version)) {
    $csprojPath = Join-Path $ProjectDir "SimpleAccountingAppNew.csproj"
    $content = [System.IO.File]::ReadAllText($csprojPath, [System.Text.Encoding]::UTF8)
    if ($content -match '<Version>(\d+)\.(\d+)\.(\d+)</Version>') {
        $Version = "$($matches[1]).$($matches[2]).$($matches[3])"
    } else {
        Write-Host "✗ توقف: لم يُعثر على إصدار رقمي ثلاثي في csproj." -ForegroundColor Red
        exit 1
    }
}
if ($Version -notmatch '^[vV]?(\d+)\.(\d+)\.(\d+)$') {
    Write-Host "✗ توقف: صيغة الإصدار يجب أن تكون ثلاثة أرقام مثل 2.16.1 أو v02.16.01، لا: $Version" -ForegroundColor Red
    exit 1
}
$PaddedVersion = '{0:00}.{1:00}.{2:00}' -f [int]$matches[1], [int]$matches[2], [int]$matches[3]
$DisplayVersion = "v$PaddedVersion"
$setupFile = "triplea.v$PaddedVersion.exe"
$setupPath = Join-Path $ReleaseDir $setupFile
$checksumPath = "$setupPath.sha256"

# المثبّت وبصمته معًا قبل أي مساس بإصدار قائم: UpdateService يرفض
# إصدارًا بلا بصمة مرافقة، فرفع المثبّت وحده نجاح كاذب.
foreach ($required in @($setupPath, $checksumPath)) {
    if (-not (Test-Path $required)) {
        Write-Host "✗ توقف: الملف المطلوب غير موجود: $required" -ForegroundColor Red
        Write-Host "ابنِ الإصدار بـrelease.ps1 أولًا (ينشئ المثبّت والبصمة معًا)." -ForegroundColor Yellow
        exit 1
    }
}
$installerHash = (Get-FileHash -Path $setupPath -Algorithm SHA256).Hash.ToLowerInvariant()
$checksumText = [System.IO.File]::ReadAllText($checksumPath, [System.Text.Encoding]::ASCII)
if ($checksumText -notmatch [regex]::Escape($installerHash)) {
    Write-Host "✗ توقف: بصمة $checksumPath لا تطابق المثبّت الحالي؛ أعد إنشاءها قبل الرفع." -ForegroundColor Red
    exit 1
}

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    Write-Host "✗ توقف: GitHub CLI (gh) غير موجود في PATH." -ForegroundColor Red
    exit 1
}
$null = gh auth status 2>&1
Assert-GhSucceeded "التحقق من تسجيل دخول gh"

$releaseNotes = @"
# TRIPLE.A $DisplayVersion - نظام المحاسبة الهندسية المتكامل

- مثبّت Inno Setup: $setupFile
- SHA-256: $installerHash
"@

$null = gh release view $DisplayVersion --repo "$RepoOwner/$RepoName" 2>$null
if ($LASTEXITCODE -eq 0) {
    if (-not $ForceReplace) {
        Write-Host "✗ توقف: الإصدار $DisplayVersion موجود أصلًا في $RepoOwner/$RepoName." -ForegroundColor Red
        Write-Host "لن يُحذف ولا يُستبدل تلقائيًا؛ مرّر -ForceReplace إن كان الاستبدال مقصودًا." -ForegroundColor Yellow
        exit 1
    }
    gh release delete $DisplayVersion --repo "$RepoOwner/$RepoName" --yes
    Assert-GhSucceeded "حذف الإصدار القائم $DisplayVersion"
}

gh release create $DisplayVersion $setupPath $checksumPath `
    --repo "$RepoOwner/$RepoName" `
    --title "TRIPLE.A $DisplayVersion" --notes $releaseNotes
Assert-GhSucceeded "إنشاء إصدار $DisplayVersion ورفع المثبّت والبصمة"

Write-Host "✓ تم رفع $setupFile وبصمته إلى $RepoOwner/$RepoName ($DisplayVersion)." -ForegroundColor Green
Write-Host "Release URL: https://github.com/$RepoOwner/$RepoName/releases/tag/$DisplayVersion" -ForegroundColor Cyan
