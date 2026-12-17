# TRIPLE.A smoke test — بوابة جودة سريعة قبل الإصدار (ويندوز)
#
# يفحص بعد البناء أو التثبيت:
#   1. ملف البرنامج موجود وبنسخة متوقعة (اختياري).
#   2. فحص معزول داخل البرنامج (--smoke-test): قاعدة جديدة تنشأ
#      وتترحّل، مدير أول يُنشأ وتسجيل دخوله يتحقق، وموارد
#      الصفحات الأساسية موجودة. لا يلمس قاعدة البيانات الحقيقية
#      ولا الإعدادات ولا المزامنة.
#   3. اختصار واحد فقط للبرنامج (سطح المكتب + قائمة ابدأ).
#   4. اختياريًا (-LaunchRealApp): فتح البرنامج فعليًا والتأكد أن
#      نافذته ظهرت وأنه لم ينهار صامتًا، ثم إغلاقه رشيقًا.
#      تنبيه: هذا يفتح البرنامج على بياناته الحقيقية؛ استخدمه على
#      جهاز نظيف أو بعد نسخة احتياطية، ولا تستخدمه والبرنامج مفتوح.
#
# الاستخدام:
#   powershell -ExecutionPolicy Bypass -File tools\smoke-test.ps1
#   powershell -ExecutionPolicy Bypass -File tools\smoke-test.ps1 -ExePath "C:\...\TRIPLE.A.exe"
#   powershell -ExecutionPolicy Bypass -File tools\smoke-test.ps1 -LaunchRealApp
#
# كود الخروج: 0 = كل الفحوص ناجحة، 1 = فشل فحص أو أكثر.

param(
    [string]$ExePath = "",
    [string]$ExpectedVersion = "",
    [switch]$LaunchRealApp,
    [switch]$SkipShortcutCheck,
    [int]$TimeoutSeconds = 60
)

$ErrorActionPreference = 'Stop'
$failures = @()

function Pass($name) { Write-Host "[PASS] $name" -ForegroundColor Green }
function Fail($name, $detail) {
    Write-Host "[FAIL] $name - $detail" -ForegroundColor Red
    $script:failures += $name
}

# --- 1. تحديد ملف البرنامج ---
if ([string]::IsNullOrWhiteSpace($ExePath)) {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA "Programs\TRIPLE.A\TRIPLE.A.exe"),
        (Join-Path (Split-Path $PSScriptRoot -Parent) "bin\Release\net8.0-windows\win-x64\TRIPLE.A.exe")
    )
    $publish = Get-ChildItem (Split-Path $PSScriptRoot -Parent) -Directory -Filter "publish_v*" -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | Select-Object -First 1
    if ($publish) { $candidates += (Join-Path $publish.FullName "TRIPLE.A.exe") }
    $ExePath = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}

if ([string]::IsNullOrWhiteSpace($ExePath) -or -not (Test-Path $ExePath)) {
    Fail "executable found" "لم يُعثر على TRIPLE.A.exe - مرّر -ExePath صراحة"
    Write-Host "SMOKE FAILED" -ForegroundColor Red
    exit 1
}
Pass "executable found: $ExePath"

if (-not [string]::IsNullOrWhiteSpace($ExpectedVersion)) {
    $fileVersion = (Get-Item $ExePath).VersionInfo.FileVersion
    if ($fileVersion -like "$ExpectedVersion*") {
        Pass "version is $fileVersion"
    } else {
        Fail "version" "المتوقع $ExpectedVersion والفعلي $fileVersion"
    }
}

# --- 2. فحص معزول: قاعدة جديدة + مدير أول + دخول + صفحات أساسية ---
$workDir = Join-Path ([System.IO.Path]::GetTempPath()) ("triplea-smoke-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $workDir | Out-Null
try {
    $proc = Start-Process -FilePath $ExePath -ArgumentList @("--smoke-test", "`"$workDir`"") -PassThru -WindowStyle Hidden
    if (-not $proc.WaitForExit($TimeoutSeconds * 1000)) {
        $proc.Kill()
        Fail "isolated smoke" "تجاوز المهلة $TimeoutSeconds ثانية"
    } else {
        $resultFile = Join-Path $workDir "smoke-result.txt"
        if (Test-Path $resultFile) {
            Get-Content $resultFile | ForEach-Object { Write-Host "  $_" }
        }
        if ($proc.ExitCode -eq 0) {
            Pass "isolated smoke (fresh DB, first admin, login, core pages)"
        } else {
            Fail "isolated smoke" "كود خروج البرنامج $($proc.ExitCode)"
        }
    }
} catch {
    Fail "isolated smoke" $_.Exception.Message
} finally {
    Remove-Item $workDir -Recurse -Force -ErrorAction SilentlyContinue
}

# --- 3. اختصار واحد فقط ---
if (-not $SkipShortcutCheck) {
    $shortcutDirs = @(
        [Environment]::GetFolderPath('Desktop'),
        [Environment]::GetFolderPath('CommonDesktopDirectory'),
        (Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"),
        (Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs")
    ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique

    $shortcuts = @()
    foreach ($dir in $shortcutDirs) {
        $shortcuts += Get-ChildItem $dir -Filter "TRIPLE.A*.lnk" -Recurse -ErrorAction SilentlyContinue
    }
    if ($shortcuts.Count -eq 1) {
        Pass "exactly one shortcut: $($shortcuts[0].FullName)"
    } elseif ($shortcuts.Count -eq 0) {
        Fail "exactly one shortcut" "لا يوجد اختصار - هل ثُبّت البرنامج؟ (تخطَّ بـ -SkipShortcutCheck بعد بناء فقط)"
    } else {
        Fail "exactly one shortcut" ("يوجد $($shortcuts.Count) اختصارات: " + (($shortcuts | ForEach-Object FullName) -join "; "))
    }
}

# --- 4. فتح فعلي اختياري: نافذة ظاهرة ولا انهيار صامت ---
if ($LaunchRealApp) {
    $already = Get-Process -Name "TRIPLE.A" -ErrorAction SilentlyContinue
    if ($already) {
        Fail "real launch" "البرنامج مفتوح أصلًا - أغلقه أولًا حتى يكون الفحص نظيفًا"
    } else {
        try {
            $proc = Start-Process -FilePath $ExePath -PassThru
            $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
            $windowSeen = $false
            while ((Get-Date) -lt $deadline) {
                $proc.Refresh()
                if ($proc.HasExited) { break }
                if ($proc.MainWindowHandle -ne 0 -and $proc.MainWindowTitle) {
                    $windowSeen = $true
                    break
                }
                Start-Sleep -Milliseconds 500
            }
            if ($proc.HasExited) {
                Fail "real launch" "البرنامج أُغلق وحده قبل ظهور نافذة (انهيار صامت؟) كود الخروج $($proc.ExitCode)"
            } elseif ($windowSeen) {
                Pass "real launch window appeared: $($proc.MainWindowTitle)"
                $null = $proc.CloseMainWindow()
                if (-not $proc.WaitForExit(20000)) {
                    Fail "real launch close" "لم يُغلق رشيقًا خلال 20 ثانية"
                    $proc.Kill()
                } else {
                    Pass "real launch closed gracefully"
                }
            } else {
                Fail "real launch" "لا نافذة خلال $TimeoutSeconds ثانية"
                $proc.Kill()
            }
        } catch {
            Fail "real launch" $_.Exception.Message
        }
    }
}

if ($failures.Count -eq 0) {
    Write-Host "SMOKE OK" -ForegroundColor Green
    exit 0
}
Write-Host ("SMOKE FAILED: " + ($failures -join ", ")) -ForegroundColor Red
exit 1
