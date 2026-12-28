param([Parameter(Mandatory=$true)][string]$SetupExe,[Parameter(Mandatory=$true)][string]$ArtifactDir)

# SAFETY (Claude point 6): this script deletes/reseeds %LOCALAPPDATA%\TripleA_UserData
# and installs over the real app. It must only run on a disposable CI machine.
if ($env:GITHUB_ACTIONS -ne 'true' -and $env:TRIPLEA_CI_DISPOSABLE -ne '1') {
    throw 'Refusing to run: disposable CI only. Set TRIPLEA_CI_DISPOSABLE=1 only on a throwaway machine/VM, never on the office PC.'
}

$ErrorActionPreference='Stop'
New-Item -ItemType Directory -Force -Path $ArtifactDir | Out-Null
$log=Join-Path $ArtifactDir 'installer-smoke.log'
function Log($m){$l="$(Get-Date -Format o) $m";Write-Host $l;Add-Content $log $l -Encoding UTF8}
Add-Type -AssemblyName UIAutomationClient;Add-Type -AssemblyName UIAutomationTypes;Add-Type -AssemblyName System.Drawing;Add-Type -AssemblyName System.Windows.Forms
function Shot($n){$b=[System.Windows.Forms.SystemInformation]::VirtualScreen;$bmp=New-Object System.Drawing.Bitmap $b.Width,$b.Height;$g=[System.Drawing.Graphics]::FromImage($bmp);try{$g.CopyFromScreen($b.Left,$b.Top,0,0,$b.Size);$bmp.Save((Join-Path $ArtifactDir $n),[System.Drawing.Imaging.ImageFormat]::Png);Log "screenshot $n"}finally{$g.Dispose();$bmp.Dispose()}}
function Elements($root){$root.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)}
function Wait-Name($procId,$name,$sec=60){$d=(Get-Date).AddSeconds($sec);while((Get-Date)-lt $d){$c=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$procId);foreach($w in [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$c)){foreach($e in Elements $w){if($e.Current.Name -eq $name){return $e}}};Start-Sleep -Milliseconds 500};throw "Element '$name' not found"}
$setup=$null
try{
 Log "launching installer $SetupExe"
 $setup=Start-Process -FilePath $SetupExe -PassThru
 $install=Wait-Name $setup.Id 'تثبيت' 90
 Start-Sleep -Seconds 2; Shot '00-installer.png'
 try{$toggle=(Wait-Name $setup.Id 'تشغيل البرنامج بعد التثبيت' 10).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern);if($toggle.Current.ToggleState -eq 'On'){$toggle.Toggle()}}catch{Log "launch checkbox: $($_.Exception.Message)"}
 $install.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
 Log 'install invoked'
 $null=Wait-Name $setup.Id 'اكتمل التثبيت بنجاح ' 300
 Shot '00b-installer-complete.png'
 $installed=Join-Path $env:LOCALAPPDATA 'Programs\TRIPLE.A\TRIPLE.A.exe'
 if(-not (Test-Path $installed)){throw "Installed exe missing: $installed"}
 $v=(Get-Item $installed).VersionInfo.FileVersion
 Log "installed exe=$installed version=$v bytes=$((Get-Item $installed).Length)"
 Set-Content (Join-Path $ArtifactDir 'installed-path.txt') $installed -Encoding UTF8
 Log 'INSTALLER SMOKE OK'
}catch{Log "INSTALLER SMOKE FAILED: $($_.Exception.Message)";try{Shot '00z-installer-failure.png'}catch{};throw}
finally{if($setup -and -not $setup.HasExited){try{$null=$setup.CloseMainWindow();Start-Sleep -Seconds 2}catch{};if(-not $setup.HasExited){$setup.Kill()}}}
