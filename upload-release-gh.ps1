param(
    [string]$Version,
    
    [string]$RepoOwner = "ahmedalhawy3",
    [string]$RepoName = "TripleA.2025",
    [string]$ProjectDir = "E:\014\edit\SimpleAccountingAppNew",
    [string]$ReleaseDir = "E:\014\edit\SimpleAccountingAppNew\Releases"
)

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = "Stop"

# If version not provided, read from project file
if ([string]::IsNullOrEmpty($Version)) {
    Write-Host "Reading version from project file..." -ForegroundColor Yellow
    $csprojPath = Join-Path $ProjectDir "SimpleAccountingAppNew.csproj"
    if (Test-Path $csprojPath) {
        $content = Get-Content $csprojPath -Raw
        if ($content -match '<Version>([^<]+)</Version>') {
            $Version = $Matches[1]
            Write-Host "   Found version: $Version" -ForegroundColor Green
        } else {
            Write-Host "   ERROR: Version not found in csproj" -ForegroundColor Red
            exit 1
        }
    } else {
        Write-Host "   ERROR: csproj file not found" -ForegroundColor Red
        exit 1
    }
}

# Setup file name
$setupFile = "triplea.v$Version.exe"

# Add GitHub CLI to PATH
$env:Path = [System.Environment]::GetEnvironmentVariable("Path","User") + ";" + [System.Environment]::GetEnvironmentVariable("Path","Machine")

# Release notes
$releaseNotes = @"
# TRIPLE.A v$Version - نظام المحاسبة الهندسية المتكامل

## التغييرات:
- تحديث الإصدار إلى $Version
- معالج تثبيت احترافي باستخدام Inno Setup
- نظام تحديث تلقائي مخصص

## يتضمن:
- $setupFile - معالج تثبيت احترافي
- برنامج TRIPLE.A v$Version كامل مع .NET Runtime والمكتبات
- قوالب Excel وخطوط
- كل الملفات الضرورية

## التثبيت:
1. حمل $setupFile
2. شغله واتبع معالج التثبيت الاحترافي
3. البرنامج سيشتغل تلقائياً

## التحديث التلقائي:
- الإصدارات القديمة ستكتشف الإصدارات الجديدة تلقائياً
- اضغط زر التحديث 🔄 لتحديث البرنامج
"@

Write-Host "=== Uploading Release v$Version to GitHub using CLI ===" -ForegroundColor Cyan

# Check if release exists and delete it
Write-Host "1. Checking if release exists..." -ForegroundColor Yellow
try {
    $existingRelease = gh release view v$Version --repo $RepoOwner/$RepoName 2>$null
    Write-Host "   Release exists, deleting..." -ForegroundColor Yellow
    gh release delete v$Version --repo $RepoOwner/$RepoName --yes
    Write-Host "   OK Deleted old release" -ForegroundColor Green
} catch {
    Write-Host "   Release does not exist, creating new..." -ForegroundColor Green
}

# Create Release
Write-Host "2. Creating Release..." -ForegroundColor Yellow
cd $ReleaseDir
gh release create v$Version --repo $RepoOwner/$RepoName --title "TRIPLE.A v$Version" --notes $releaseNotes $setupFile

Write-Host ""
Write-Host "=== Upload completed successfully! ===" -ForegroundColor Green
Write-Host "Release URL: https://github.com/$RepoOwner/$RepoName/releases/tag/v$Version" -ForegroundColor Cyan
