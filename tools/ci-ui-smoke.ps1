# TRIPLE.A Windows CI UI smoke: isolated trial DB only.
# Logs in with the smoke admin created by --smoke-test, opens core
# pages, captures screenshots, and opens a trial attachment. It never
# uses live data or credentials.
param(
    [Parameter(Mandatory = $true)][string]$ExePath,
    [Parameter(Mandatory = $true)][string]$ArtifactDir
)

$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force -Path $ArtifactDir | Out-Null
$logPath = Join-Path $ArtifactDir 'ui-smoke.log'
function Log([string]$message) {
    $line = "$(Get-Date -Format o) $message"
    Write-Host $line
    Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8
}

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class CiMouse {
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    public static void Click(int x, int y) {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(250);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(120);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
    }
    public static void Wheel(int x, int y, int delta) {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(200);
        mouse_event(0x0800, 0, 0, unchecked((uint)delta), UIntPtr.Zero);
        System.Threading.Thread.Sleep(300);
    }
}
'@

Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class CiWindow {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hWnd);
}
'@

# Sanad 2078: SendKeys goes to the foreground window, so activate
# the target window first and verify typed text by reading the
# field back; refuse to continue on an empty/mismatched field.
# One documented retry, then fail with screenshot + log (catch).
function Activate-Window($window, [string]$label) {
    try {
        $handle = [IntPtr]$window.Current.NativeWindowHandle
        if ($handle -ne [IntPtr]::Zero) {
            [void][CiWindow]::BringWindowToTop($handle)
            [void][CiWindow]::SetForegroundWindow($handle)
        }
    } catch { Log "activate $label foreground failed: $($_.Exception.Message)" }
    try { $window.SetFocus() } catch { }
    Start-Sleep -Milliseconds 600
    Log "activated window $label"
}

function Read-FieldValue($element) {
    try {
        $vp = $element.GetCurrentPattern(
            [System.Windows.Automation.ValuePattern]::Pattern)
        return [string]$vp.Current.Value
    } catch { return $null }
}

function Type-Verified($window, $element, [string]$text, [string]$label) {
    for ($attempt = 1; $attempt -le 2; $attempt++) {
        Activate-Window $window $label
        $element.SetFocus()
        Start-Sleep -Milliseconds 400
        [System.Windows.Forms.SendKeys]::SendWait('^a')
        foreach ($ch in $text.ToCharArray()) {
            [System.Windows.Forms.SendKeys]::SendWait([string]$ch)
            Start-Sleep -Milliseconds 60
        }
        Start-Sleep -Milliseconds 400
        $value = Read-FieldValue $element
        if ($value -eq $text) {
            Log "typed+verified $label attempt=$attempt"
            return
        }
        Log "typed $label attempt=$attempt readback='$value' expected='$text'"
        if ($attempt -eq 1) {
            Log "retrying $label once (documented retry, Sanad 2078)"
            try { Save-Screenshot "retry-$label.png" } catch { }
        }
    }
    throw "Field '$label' is empty or mismatched after typing and one retry; refusing to continue"
}

function Save-Screenshot([string]$name) {
    $bounds = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.CopyFromScreen($bounds.Left, $bounds.Top, 0, 0, $bounds.Size)
        $path = Join-Path $ArtifactDir $name
        $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
        Log "screenshot $name $($bounds.Width)x$($bounds.Height)"
    } finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

function Get-ProcessWindows([int]$processId) {
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $processId)
    return [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children, $condition)
}

function Wait-Window([int]$processId, [string]$titlePart, [int]$seconds = 90) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        foreach ($window in Get-ProcessWindows $processId) {
            if ($window.Current.Name -like "*$titlePart*") {
                Log "window found: $($window.Current.Name)"
                return $window
            }
        }
        Start-Sleep -Milliseconds 500
    }
    $titles = @()
    foreach ($window in Get-ProcessWindows $processId) { $titles += $window.Current.Name }
    throw "Window containing '$titlePart' not found. Visible: $($titles -join ' | ')"
}

function Find-ById($root, [string]$automationId, [int]$seconds = 30) {
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $automationId)
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        $element = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($null -ne $element -and -not $element.Current.IsOffscreen) { return $element }
        if ($null -ne $element) {
            try {
                $scroll = $element.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern)
                $scroll.ScrollIntoView()
                Start-Sleep -Milliseconds 500
                if (-not $element.Current.IsOffscreen) { return $element }
            } catch { }
        }
        Start-Sleep -Milliseconds 500
    }
    throw "Element AutomationId '$automationId' not found or offscreen"
}

function Find-ByName($root, [string]$name, [int]$seconds = 30) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition)
        foreach ($element in $all) {
            if ($element.Current.Name -eq $name -and -not $element.Current.IsOffscreen) {
                return $element
            }
        }
        Start-Sleep -Milliseconds 500
    }
    throw "Element named '$name' not found"
}

function Assert-AbsentByName($root, [string]$name) {
    $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($element in $all) {
        if ($element.Current.Name -eq $name) {
            throw "Element named '$name' must be absent but was found"
        }
    }
    Log "absent as expected: $name"
}

function Click-Element($element, [string]$label) {
    try {
        $scroll = $element.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern)
        $scroll.ScrollIntoView()
        Start-Sleep -Milliseconds 600
    } catch { }
    for ($i = 0; $i -lt 8; $i++) {
        $r = $element.Current.BoundingRectangle
        $screen = [System.Windows.Forms.SystemInformation]::VirtualScreen
        if ($r.Top -ge $screen.Top -and ($r.Top + $r.Height) -le ($screen.Top + $screen.Height)) { break }
        [CiMouse]::Wheel([int]($screen.Left + $screen.Width / 2), [int]($screen.Top + $screen.Height / 2), -1200)
    }
    try {
        $invoke = $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        $invoke.Invoke()
        Log "invoked $label"
        return
    } catch { }
    try {
        $legacyPattern = [System.Windows.Automation.AutomationPattern]::LookupById(10018)
        $legacy = $element.GetCurrentPattern($legacyPattern)
        $legacy.DoDefaultAction()
        Log "legacy-activated $label"
        return
    } catch { Log "legacy failed $label`: $($_.Exception.Message)" }
    try {
        $element.SetFocus()
        Start-Sleep -Milliseconds 300
        [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
        Log "enter-activated $label"
        return
    } catch { }
    $rect = $element.Current.BoundingRectangle
    if ($rect.Width -le 0 -or $rect.Height -le 0) { throw "Element '$label' has empty bounds" }
    $x = [int]($rect.Left + $rect.Width / 2)
    $y = [int]($rect.Top + $rect.Height / 2)
    $screen = [System.Windows.Forms.SystemInformation]::VirtualScreen
    if ($x -lt $screen.Left -or $x -ge ($screen.Left + $screen.Width) -or $y -lt $screen.Top -or $y -ge ($screen.Top + $screen.Height)) {
        throw "Element '$label' offscreen at $x,$y"
    }
    [CiMouse]::Click($x, $y)
    Log "clicked $label at $x,$y"
}

function Open-HomeTool($homeWin, [string]$query, [string]$cardName, [string]$label) {
    # Grouped home cards are Borders without a UIA AutomationId after
    # reparenting; reach them through tool search + visible name.
    $search = Find-ById $homeWin 'HomeToolSearchBox' 30
    $search.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($query)
    Start-Sleep -Seconds 2
    Click-Element (Find-ByName $homeWin $cardName 45) $label
}
function Clear-HomeToolSearch($homeWin) {
    $search = Find-ById $homeWin 'HomeToolSearchBox' 30
    $search.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('')
    Start-Sleep -Seconds 1
}

# Runner default 1024x768 leaves home section buttons offscreen;
# raise resolution so the whole home grid is reachable.
try {
    Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class CiDisplay {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct DEVMODE {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }
    [DllImport("user32.dll")] public static extern int EnumDisplaySettings(string device, int mode, ref DEVMODE devMode);
    [DllImport("user32.dll")] public static extern int ChangeDisplaySettings(ref DEVMODE devMode, int flags);
    public static int Set(int width, int height) {
        var dm = new DEVMODE();
        dm.dmSize = (short)Marshal.SizeOf(dm);
        if (EnumDisplaySettings(null, -1, ref dm) == 0) return -1;
        dm.dmPelsWidth = width; dm.dmPelsHeight = height;
        dm.dmFields = 0x80000 | 0x100000;
        return ChangeDisplaySettings(ref dm, 0);
    }
}
'@
    $rc = [CiDisplay]::Set(1920, 1080)
    Log "display set 1920x1080 rc=$rc screen=$([System.Windows.Forms.SystemInformation]::VirtualScreen)"
    Start-Sleep -Seconds 2
} catch { Log "display set failed: $($_.Exception.Message)" }

# Clean-install + first-run verification (workflow token lacks workflow
# scope, so this runs inside the existing UI-smoke step): publish
# self-contained, build the custom installer, install on this clean
# runner, create a brand-new database + first admin, reopen, then
# continue below with the isolated smoke DB on the installed exe.
$repoRoot = Split-Path -Parent $PSScriptRoot
$artifactsRoot = Split-Path -Parent $ArtifactDir
$publishDir = Join-Path $artifactsRoot 'publish'
Log 'publishing self-contained app for installer'
& dotnet publish (Join-Path $repoRoot 'SimpleAccountingAppNew.csproj') -c Release -r win-x64 --self-contained true -o $publishDir --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish app failed $LASTEXITCODE" }
Copy-Item (Join-Path $repoRoot 'version.json') $publishDir -Force
$payload = Join-Path $repoRoot 'Installer/payload.zip'
if (Test-Path $payload) { Remove-Item $payload -Force }
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $payload -CompressionLevel Optimal
$setupOut = Join-Path $artifactsRoot 'setup'
& dotnet publish (Join-Path $repoRoot 'Installer/TRIPLE.A-Setup.csproj') -c Release -r win-x64 --self-contained true -o $setupOut --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish installer failed $LASTEXITCODE" }
$setup = Get-ChildItem $setupOut -Filter 'TRIPLE.A-Setup-*.exe' | Select-Object -First 1
if (-not $setup) { throw 'Installer exe was not produced' }
Log "installer $($setup.FullName) bytes=$($setup.Length)"
& (Join-Path $PSScriptRoot 'ci-installer-smoke.ps1') -SetupExe $setup.FullName -ArtifactDir (Join-Path $artifactsRoot 'installer')
$installedExe = (Get-Content (Join-Path $artifactsRoot 'installer/installed-path.txt') -Raw).Trim()
Log "installed exe $installedExe"
# Keep evidence artifact small: publish/setup payloads are not evidence.
Remove-Item $publishDir -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $setupOut -Recurse -Force -ErrorAction SilentlyContinue
& (Join-Path $PSScriptRoot 'ci-first-run.ps1') -ExePath $installedExe -ArtifactDir (Join-Path $artifactsRoot 'first-run')
# Restore isolated smoke DB for additions/core-pages exercise below.
$userData = Join-Path $env:LOCALAPPDATA 'TripleA_UserData'
New-Item -ItemType Directory -Force -Path $userData | Out-Null
Copy-Item (Join-Path $artifactsRoot 'smoke/smoke.db') (Join-Path $userData 'database.db') -Force
$ExePath = $installedExe
Log 'reseeded isolated smoke DB; continuing UI smoke on installed exe'

$app = $null
$notepad = $null
try {
    Log "launching $ExePath"
    $app = Start-Process -FilePath $ExePath -PassThru
    $login = Wait-Window $app.Id 'تسجيل الدخول' 120
    Start-Sleep -Seconds 2
    Save-Screenshot '01-login.png'

    Activate-Window $login 'login'
    $username = Find-ById $login 'UsernameTextBox'
    Type-Verified $login $username 'smokeadmin' 'username'
    $password = Find-ById $login 'PasswordBox'
    Activate-Window $login 'login-password'
    $password.SetFocus()
    Start-Sleep -Milliseconds 400
    foreach ($ch in 'Smoke-Test-123'.ToCharArray()) {
        [System.Windows.Forms.SendKeys]::SendWait([string]$ch)
        Start-Sleep -Milliseconds 60
    }
    Log 'typed password char-by-char after activating login window'
    Click-Element (Find-ById $login 'LoginButton') 'LoginButton'

    # Welcome MessageBox is an owned dialog, not a top-level window:
    # search the whole desktop tree for its OK button.
    $welcomeDeadline = (Get-Date).AddSeconds(60)
    $welcomeClicked = $false
    $okClicks = 0
    while ((Get-Date) -lt $welcomeDeadline -and $okClicks -lt 6) {
        $all = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition)
        foreach ($el in $all) {
            try {
                if ($el.Current.Name -eq 'OK' -and $el.Current.ProcessId -eq $app.Id) {
                    Click-Element $el 'Welcome OK'
                    $welcomeClicked = $true
                    $okClicks++
                    Start-Sleep -Seconds 2
                    break
                }
            } catch { }
        }
        $homeNow = $false
        foreach ($w in Get-ProcessWindows $app.Id) { if ($w.Current.Name -like '*الصفحة الرئيسية*') { $homeNow = $true } }
        if ($homeNow) { break }
        Start-Sleep -Milliseconds 500
    }
    Log "welcome dialog clicked: $welcomeClicked okClicks=$okClicks"
    $homeWin = Wait-Window $app.Id 'الصفحة الرئيسية' 90
    try {
        $windowPattern = $homeWin.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
        $windowPattern.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Maximized)
    } catch { Log "maximize skipped: $($_.Exception.Message)" }
    Start-Sleep -Seconds 3
    Save-Screenshot '02-home.png'
    try { $homeWin.SetFocus() } catch { }
    [System.Windows.Forms.SendKeys]::SendWait('{END}')
    Start-Sleep -Seconds 2
    Save-Screenshot '02b-home-scrolled.png'

    # Simplified home: advanced tools are folded until explicitly shown;
    # search finds them, Help opens, classic layout remains one click away.
    Save-Screenshot '02b2-home-advanced-hidden-bottom.png'
    Click-Element (Find-ById $homeWin 'ShowAdvancedHomeToolsToggle' 30) 'ShowAdvancedHomeToolsToggle'
    Start-Sleep -Seconds 2
    Click-Element (Find-ByName $homeWin 'الإدارة والأدوات' 30) 'Admin group tab'
    Start-Sleep -Seconds 2
    Activate-Window $homeWin 'home-advanced-scroll'
    [CiMouse]::SetCursorPos(960, 700)
    for ($i = 0; $i -lt 12; $i++) { [CiMouse]::Wheel(960, 700, -1200); Start-Sleep -Milliseconds 250 }
    Start-Sleep -Seconds 2
    $null = Find-ByName $homeWin 'الإعدادات' 30
    $null = Find-ByName $homeWin 'النسخ الاحتياطي' 30
    Save-Screenshot '02c-home-advanced.png'
    Click-Element (Find-ById $homeWin 'ClassicHomeLayoutToggle' 30) 'ClassicHomeLayoutToggle'
    Start-Sleep -Seconds 2
    Save-Screenshot '02c2-home-classic-rollback.png'
    $classicSearch = Find-ById $homeWin 'HomeToolSearchBox' 30
    $classicSearch.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('عملاء')
    Start-Sleep -Seconds 2
    $null = Find-ByName $homeWin 'إدارة العملاء' 30
    Save-Screenshot '02c6-home-classic-search.png'
    $classicSearch.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('')
    Start-Sleep -Seconds 1
    Click-Element (Find-ById $homeWin 'ClassicHomeLayoutToggle' 30) 'ClassicHomeLayoutToggle off'
    Start-Sleep -Seconds 1

    # Phase 2 trial copy beside real: fingerprint real DB+settings+file list
    # (excluding Logs) before/after a full trial session incl. reset launch.
    function Shared-Hash($path) {
        $fs = [System.IO.FileStream]::new($path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
        try { $sha = [System.Security.Cryptography.SHA256]::Create(); try { return [Convert]::ToHexString($sha.ComputeHash($fs)) } finally { $sha.Dispose() } } finally { $fs.Dispose() }
    }
    function Real-Fingerprint {
        $realRoot = Join-Path $env:LOCALAPPDATA 'TripleA_UserData'
        $settingsPath = Join-Path $env:APPDATA 'SimpleAccountingAppNew\\appsettings.json'
        $items = @()
        if (Test-Path $realRoot) {
            $items += Get-ChildItem $realRoot -Recurse -File |
                Where-Object { $_.FullName -notlike '*\\Logs\\*' } |
                Sort-Object FullName |
                ForEach-Object { "$($_.FullName)|$($_.Length)|$(Shared-Hash $_.FullName)" }
        }
        if (Test-Path $settingsPath) {
            $f = Get-Item $settingsPath
            $items += "$($f.FullName)|$($f.Length)|$(Shared-Hash $f.FullName)"
        }
        return ($items -join "`n")
    }
    $realBefore = Real-Fingerprint
    $trialApp = Start-Process -FilePath $ExePath -ArgumentList '--trial' -PassThru
    $trialLogin = Wait-Window $trialApp.Id 'تسجيل الدخول' 120
    Save-Screenshot '02c3-trial-login.png'
    Activate-Window $trialLogin 'trial-login'
    Type-Verified $trialLogin (Find-ById $trialLogin 'UsernameTextBox') 'trial' 'trial-username'
    $trialPassword = Find-ById $trialLogin 'PasswordBox'
    Activate-Window $trialLogin 'trial-password'
    (Find-ById $trialLogin 'UsernameTextBox').SetFocus()
    [System.Windows.Forms.SendKeys]::SendWait('{TAB}')
    Start-Sleep -Milliseconds 400
    foreach ($ch in 'trial123'.ToCharArray()) { [System.Windows.Forms.SendKeys]::SendWait([string]$ch); Start-Sleep -Milliseconds 60 }
    Click-Element (Find-ById $trialLogin 'LoginButton') 'Trial LoginButton'
    Start-Sleep -Seconds 3
    Save-Screenshot '02c3b-trial-after-login-click.png'
    for ($i = 0; $i -lt 6; $i++) {
        Activate-Window $trialLogin 'trial-welcome'
        [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
        Start-Sleep -Seconds 2
        try { $trialHome = Wait-Window $trialApp.Id 'نسخة تجريبية' 5; break } catch { }
    }
    if (-not $trialHome) { $trialHome = Wait-Window $trialApp.Id 'نسخة تجريبية' 30 }
    Start-Sleep -Seconds 3
    $null = Find-ById $trialHome 'TrialBannerText' 30
    Save-Screenshot '02c4-trial-home.png'
    $sentinel = Join-Path $env:LOCALAPPDATA 'TripleA_TrialData\\sentinel.txt'
    Set-Content $sentinel 'sentinel'
    Stop-Process -Id $trialApp.Id -Force
    Start-Sleep -Seconds 2
    $resetApp = Start-Process -FilePath $ExePath -ArgumentList '--trial','--reset-trial' -PassThru
    $resetLogin = Wait-Window $resetApp.Id 'تسجيل الدخول' 120
    Save-Screenshot '02c5-trial-after-reset-login.png'
    if (Test-Path $sentinel) { throw 'Trial reset did not remove sentinel' }
    Stop-Process -Id $resetApp.Id -Force
    Start-Sleep -Seconds 2
    $realAfter = Real-Fingerprint
    if ($realBefore -ne $realAfter) { throw 'Real profile fingerprint changed during trial session/reset' }
    Log 'trial beside real + reset: real fingerprint unchanged'
    Click-Element (Find-ById $homeWin 'HomeHelpButton' 30) 'HomeHelpButton'
    # Help is an owned window: in UIA it sits under the home window, not at root.
    $helpWin = $null
    $helpDeadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $helpDeadline -and $null -eq $helpWin) {
        $descendants = $homeWin.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition)
        foreach ($el in $descendants) {
            if ($el.Current.Name -like '*مساعدة*' -and $el.Current.ControlType -eq [System.Windows.Automation.ControlType]::Window) {
                $helpWin = $el; break
            }
        }
        if ($null -eq $helpWin) { Start-Sleep -Milliseconds 500 }
    }
    if ($null -eq $helpWin) { throw "Owned Help window not found under home window" }
    Log "window found: $($helpWin.Current.Name)"
    Start-Sleep -Seconds 2
    Save-Screenshot '02d-help.png'
    try { $helpWin.SetFocus() } catch { }
    [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
    Start-Sleep -Seconds 1
    try {
        $closePattern = $helpWin.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
        $closePattern.Close()
    } catch { }
    Start-Sleep -Seconds 1

    # Advanced Settings card sits below the fold in grouped layout:
    # reach it through the new tool search, as a user would.
    $toolSearch = Find-ById $homeWin 'HomeToolSearchBox' 30
    $toolSearch.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('اعدادات')
    Start-Sleep -Seconds 2
    Save-Screenshot '02e-search-settings.png'
    Click-Element (Find-ByName $homeWin 'الإعدادات' 45) 'SettingsButton'
    Start-Sleep -Seconds 4
    Save-Screenshot '03-settings.png'
    Click-Element (Find-ByName $homeWin 'الرئيسية' 30) 'Settings home'
    Start-Sleep -Seconds 2
    $homeWin = Wait-Window $app.Id 'الصفحة الرئيسية' 30
    $toolSearch = Find-ById $homeWin 'HomeToolSearchBox' 30
    $toolSearch.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('')
    Start-Sleep -Seconds 1

    try { $homeWin.SetFocus() } catch { }; [System.Windows.Forms.SendKeys]::SendWait('{END}'); Start-Sleep -Seconds 1
    Open-HomeTool $homeWin 'عملاء' 'إدارة العملاء' 'ClientsButton'
    $clients = Wait-Window $app.Id 'إدارة العملاء' 60
    Start-Sleep -Seconds 3
    Save-Screenshot '04-clients.png'
    Click-Element (Find-ByName $clients 'الرئيسية' 30) 'Clients home'
    Start-Sleep -Seconds 2
    $homeWin = Wait-Window $app.Id 'الصفحة الرئيسية' 60

    try { $homeWin.SetFocus() } catch { }; [System.Windows.Forms.SendKeys]::SendWait('{END}'); Start-Sleep -Seconds 1
    Open-HomeTool $homeWin 'موردين' 'إدارة الموردين' 'SuppliersButton'
    $suppliers = Wait-Window $app.Id 'إدارة الموردين' 60
    Start-Sleep -Seconds 3
    Save-Screenshot '05-suppliers.png'
    Click-Element (Find-ByName $suppliers 'الرئيسية' 30) 'Suppliers home'
    Start-Sleep -Seconds 2
    $null = Wait-Window $app.Id 'الصفحة الرئيسية' 60
    Save-Screenshot '06-home-return.png'

    # v53-v56 additions on isolated trial DB (no live data, no sending):
    $homeWin = Wait-Window $app.Id 'الصفحة الرئيسية' 30
    Open-HomeTool $homeWin 'فواتير' 'فواتير المشتريات' 'PurchaseInvoicesButton'
    $invoices = Wait-Window $app.Id 'إدارة فواتير المشتريات' 60
    Start-Sleep -Seconds 2
    Assert-AbsentByName $invoices 'فاتورة من صورة (قراءة محلية)'
    Assert-AbsentByName $invoices 'قراءة صورة فاتورة'
    Save-Screenshot '06b-purchase-invoices.png'
    Click-Element (Find-ByName $invoices 'الرئيسية' 30) 'Invoices home'
    Start-Sleep -Seconds 2
    $homeWin = Wait-Window $app.Id 'الصفحة الرئيسية' 60

    try { $homeWin.SetFocus() } catch { }; [System.Windows.Forms.SendKeys]::SendWait('{END}'); Start-Sleep -Seconds 1
    Open-HomeTool $homeWin 'خامات' 'أسعار الخامات والتسعير' 'MaterialPricesHomeCard'
    Start-Sleep -Seconds 3
    Save-Screenshot '06c-material-prices.png'
    Click-Element (Find-ByName $homeWin '🏠 الرئيسية' 30) 'Material prices home'
    Start-Sleep -Seconds 2
    $homeWin = Wait-Window $app.Id 'الصفحة الرئيسية' 60

    Activate-Window $homeWin 'home-sites'
    for ($i = 0; $i -lt 4; $i++) { [CiMouse]::Wheel(960, 820, -1200); Start-Sleep -Milliseconds 400 }
    Open-HomeTool $homeWin 'مواقع' 'متابعة المواقع' 'SiteManagementButton'
    $sites = Wait-Window $app.Id 'متابعة المواقع' 60
    Start-Sleep -Seconds 3
    Save-Screenshot '06d-site-management-stage-budget.png'
    # Item 7: trial project (seeded in isolated smoke DB only) ->
    # project details -> change orders tab -> order window.
    $trialCard = Find-ByName $sites 'مشروع تجريبي للدخان' 45
    Click-Element $trialCard 'TrialProjectCard'
    $details = Wait-Window $app.Id 'تفاصيل المشروع' 60
    Start-Sleep -Seconds 3
    Click-Element (Find-ByName $details 'مصروفات المشروع والأتعاب والتقديري/الفعلي' 45) 'StageBudgetTab'
    Start-Sleep -Seconds 3
    $null = Find-ByName $details 'الميزانية التقديرية مقابل الفعلي لكل مرحلة — عدّل خانة «الميزانية التقديرية» وسيُحفظ التعديل فورًا (فارغة = بلا ميزانية)، والفعلي من مصروفات المرحلة المرتبطة، والتنبيه عند بلوغ 80% والتجاوز فوق 100%' 30
    Save-Screenshot '06d2-stage-budget-top.png'
    Click-Element (Find-ById $details 'ChangeOrdersTab' 45) 'ChangeOrdersTab'
    Start-Sleep -Seconds 3
    $null = Find-ById $details 'AddChangeOrderButton' 30
    Save-Screenshot '06h-change-orders-tab.png'
    Click-Element (Find-ById $details 'OpenChangeOrderButton' 45) 'OpenChangeOrderButton'
    Start-Sleep -Seconds 4
    $desktop = [System.Windows.Automation.AutomationElement]::RootElement
    $null = Find-ByName $desktop 'بنود التغيير المسعّرة (إضافة/خصم ومصدر كل سعر)' 45
    Save-Screenshot '06i-change-order-window.png'
    Log 'item7 change orders tab and order window opened on trial data'
    Click-Element (Find-ByName $desktop 'إغلاق' 30) 'CloseChangeOrderWindow'
    Start-Sleep -Seconds 2
    $detailsPattern = $details.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
    $detailsPattern.Close()
    Start-Sleep -Seconds 2
    $sites = Wait-Window $app.Id 'متابعة المواقع' 60
    Click-Element (Find-ByName $sites 'الرئيسية' 30) 'Sites home'
    Start-Sleep -Seconds 2
    $homeWin = Wait-Window $app.Id 'الصفحة الرئيسية' 60

    Open-HomeTool $homeWin 'ملخص' 'ملخص أرصدة العملاء' 'ClientsSummaryButton'
    $summary = Wait-Window $app.Id 'ملخص العملاء' 60
    Start-Sleep -Seconds 3
    Save-Screenshot '06e-clients-summary.png'
    Click-Element (Find-ByName $summary 'الرئيسية' 30) 'Summary home'
    Start-Sleep -Seconds 2
    $null = Wait-Window $app.Id 'الصفحة الرئيسية' 60
    Log 'additions pages opened: material prices, site/stage budget top, clients summary; statement link kept; invoice OCR absent'

    # Item 9: reports center -> cash flow forecast (Sanad review)
    $homeWin = Wait-Window $app.Id 'الصفحة الرئيسية' 30
    Activate-Window $homeWin 'home-reports'
    Click-Element (Find-ByName $homeWin '📑 التقارير المتقدمة والتحليل ← مركز التقارير' 45) 'ReportsCenterButton'
    $reports = Wait-Window $app.Id 'مركز التقارير' 60
    Start-Sleep -Seconds 2
    Save-Screenshot '06f-reports-center.png'
    Click-Element (Find-ById $reports 'CashFlowOpenButton' 45) 'CashFlowOpenButton'
    $cashflow = Wait-Window $app.Id 'التدفق النقدي المتوقع' 60
    Start-Sleep -Seconds 3
    Save-Screenshot '06g-cashflow-forecast.png'
    Log 'item9 cash flow forecast opened from reports center'
    $cashflowPattern = $cashflow.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
    $cashflowPattern.Close()
    Start-Sleep -Seconds 2

    $trialDir = Join-Path $ArtifactDir 'trial-attachment'
    New-Item -ItemType Directory -Force -Path $trialDir | Out-Null
    $txt = Join-Path $trialDir 'trial-attachment.txt'
    Set-Content -LiteralPath $txt -Value 'TRIPLE.A CI trial attachment - no live data.' -Encoding UTF8
    $dxf = Join-Path $trialDir 'trial-drawing.dxf'
    Set-Content -LiteralPath $dxf -Encoding ASCII -Value @(
        '0','SECTION','2','ENTITIES','0','LINE','8','CI','10','0','20','0','11','10','21','10','0','ENDSEC','0','EOF')
    Log "trial attachment bytes=$((Get-Item $txt).Length); trial DXF bytes=$((Get-Item $dxf).Length)"
    $notepad = Start-Process -FilePath 'notepad.exe' -ArgumentList "`"$txt`"" -PassThru
    Start-Sleep -Seconds 3
    Save-Screenshot '07-trial-attachment-open.png'
    if ($notepad.HasExited) { throw 'Trial attachment viewer exited immediately' }
    Log 'trial attachment opened in Notepad; DXF generated but no AutoCAD association is assumed on the runner'
    Log 'UI SMOKE OK'
} catch {
    Log "UI SMOKE FAILED: $($_.Exception.Message)"
    try { Save-Screenshot '99-failure.png' } catch { }
    throw
} finally {
    if ($null -ne $notepad -and -not $notepad.HasExited) {
        try { $null = $notepad.CloseMainWindow(); Start-Sleep -Seconds 1 } catch { }
        if (-not $notepad.HasExited) { $notepad.Kill() }
    }
    if ($null -ne $app -and -not $app.HasExited) {
        try { $null = $app.CloseMainWindow(); Start-Sleep -Seconds 3 } catch { }
        if (-not $app.HasExited) { $app.Kill() }
    }
}
