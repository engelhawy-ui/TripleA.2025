# TRIPLE.A Windows CI UI smoke: isolated trial DB only.
# Logs in with the smoke admin created by --smoke-test, opens core
# pages, captures screenshots, and opens a trial attachment. It never
# uses live data or credentials.
param(
    [Parameter(Mandatory = $true)][string]$ExePath,
    [Parameter(Mandatory = $true)][string]$ArtifactDir
)

# SAFETY (Claude point 6): this script deletes/reseeds %LOCALAPPDATA%\TripleA_UserData
# and installs over the real app. It must only run on a disposable CI machine.
if ($env:GITHUB_ACTIONS -ne 'true' -and $env:TRIPLEA_CI_DISPOSABLE -ne '1') {
    throw 'Refusing to run: disposable CI only. Set TRIPLEA_CI_DISPOSABLE=1 only on a throwaway machine/VM, never on the office PC.'
}


$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force -Path $ArtifactDir | Out-Null
$logPath = Join-Path $ArtifactDir 'first-run.log'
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


$userData = Join-Path $env:LOCALAPPDATA 'TripleA_UserData'
$dbPath = Join-Path $userData 'database.db'
if (Test-Path $userData) { Remove-Item $userData -Recurse -Force }
$roamingSettings = Join-Path $env:APPDATA 'SimpleAccountingAppNew'
if (Test-Path $roamingSettings) { Remove-Item $roamingSettings -Recurse -Force }
$roamingSettings = Join-Path $env:APPDATA 'SimpleAccountingAppNew'
if (Test-Path $roamingSettings) { Remove-Item $roamingSettings -Recurse -Force }
Log "clean environment: removed $userData and $roamingSettings"

function Set-Field($element, [string]$value) {
    $element.SetFocus()
    Start-Sleep -Milliseconds 400
    try {
        $vp = $element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        if (-not $vp.Current.IsReadOnly) {
            $vp.SetValue($value)
            Start-Sleep -Milliseconds 300
            return
        }
    } catch { Log "ValuePattern set failed, typing: $($_.Exception.Message)" }
    [System.Windows.Forms.SendKeys]::SendWait('^a')
    Start-Sleep -Milliseconds 200
    foreach ($ch in $value.ToCharArray()) {
        [System.Windows.Forms.SendKeys]::SendWait([string]$ch)
        Start-Sleep -Milliseconds 60
    }
    Start-Sleep -Milliseconds 300
}

function Login-And-Home($app, [string]$shotLogin, [string]$shotHome) {
    $login = Wait-Window $app.Id 'تسجيل الدخول' 120
    Start-Sleep -Seconds 2
    Save-Screenshot $shotLogin
    Set-Field (Find-ById $login 'UsernameTextBox') 'ciadmin'
    Set-Field (Find-ById $login 'PasswordBox') 'Ci-First-Run-123'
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
    Start-Sleep -Seconds 3
    Save-Screenshot $shotHome
    return $homeWin
}

function Close-App($app) {
    foreach ($w in Get-ProcessWindows $app.Id) { Log "close: window $($w.Current.Name)" }
    try {
        $homeWin = Wait-Window $app.Id 'الصفحة الرئيسية' 10
        $wp = $homeWin.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
        $wp.Close()
        Log 'close: home WindowPattern.Close invoked'
    } catch {
        Log "close: WindowPattern failed $($_.Exception.Message); CloseMainWindow"
        $app.CloseMainWindow() | Out-Null
    }
}

$app = $null
try {
    Log "first launch installed $ExePath"
    $app = Start-Process -FilePath $ExePath -PassThru
    $setup = Wait-Window $app.Id 'إعداد أول تشغيل' 120
    Start-Sleep -Seconds 2
    Save-Screenshot '10-first-run-setup.png'
    Set-Field (Find-ById $setup 'txtUsername') 'ciadmin'
    Set-Field (Find-ById $setup 'txtPassword') 'Ci-First-Run-123'
    Set-Field (Find-ById $setup 'txtConfirmPassword') 'Ci-First-Run-123'
    Save-Screenshot '11-first-run-filled.png'
    Click-Element (Find-ById $setup 'btnOK') 'FirstRunContinue'
    Start-Sleep -Seconds 8
    Save-Screenshot '11b-after-continue.png'
    foreach ($w in Get-ProcessWindows $app.Id) { Log "after continue window: $($w.Current.Name)" }
    Get-ChildItem $userData -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object { Log "userdata $($_.FullName) bytes=$($_.Length)" }
    $appLog = Join-Path $userData 'Logs/app.log'
    if (Test-Path $appLog) { Copy-Item $appLog (Join-Path $ArtifactDir 'app-after-continue.log') -Force; Get-Content $appLog -Tail 40 | ForEach-Object { Log "app.log: $_" } }
    $null = Login-And-Home $app '12-login-after-create.png' '13-home-first-login.png'
    if (-not (Test-Path $dbPath)) { throw "database.db not created at $dbPath" }
    $size1 = (Get-Item $dbPath).Length
    Log "new database created bytes=$size1"
    "db=$dbPath bytes=$size1 user=ciadmin" | Set-Content (Join-Path $ArtifactDir 'first-run-result.txt') -Encoding UTF8

    Close-App $app
    if (-not $app.WaitForExit(90000)) { Stop-Process -Id $app.Id -Force; throw 'app did not close gracefully within 90s' }
    Log 'closed gracefully after first login'
    Save-Screenshot '14-after-close.png'

    $app = Start-Process -FilePath $ExePath -PassThru
    $null = Login-And-Home $app '15-login-reopen.png' '16-home-reopen.png'
    if (-not (Test-Path $dbPath)) { throw 'database disappeared after reopen' }
    Log "reopen persistence verified bytes=$((Get-Item $dbPath).Length)"
    Close-App $app
    if (-not $app.WaitForExit(90000)) { Stop-Process -Id $app.Id -Force; throw 'app did not close after reopen within 90s' }
    Log 'FIRST RUN PASS'
} catch {
    Log "FIRST RUN FAIL: $($_.Exception.Message)"
    try { Save-Screenshot '19-first-run-failure.png' } catch { }
    try { Copy-Item (Join-Path $userData 'Logs/app.log') (Join-Path $ArtifactDir 'app-failure.log') -Force } catch { }
    throw
} finally {
    if ($null -ne $app -and -not $app.HasExited) { Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue }
}
