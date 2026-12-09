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

# الانتقال إلى مجلد المشروع
$projectPath = "E:\014\edit\SimpleAccountingAppNew"
Set-Location $projectPath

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

# 2. إيقاف البرنامج إذا كان يعمل
Write-ColorOutput Yellow "1. إيقاف البرنامج إذا كان يعمل..."
try {
    Get-Process -Name "TRIPLE.A" -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 2
    Write-ColorOutput Green "✓ تم إيقاف البرنامج"
} catch {
    Write-ColorOutput Yellow "- البرنامج لا يعمل"
}

# 3. تحديث الإصدار في الملفات الثلاثة
Write-ColorOutput Yellow "2. تحديث الإصدار في الملفات..."

# csproj
$csprojContent = Get-Content "SimpleAccountingAppNew.csproj" -Raw
$csprojContent = $csprojContent -replace '<Version>.*?</Version>', "<Version>$Version</Version>"
Set-Content "SimpleAccountingAppNew.csproj" $csprojContent -NoNewline

# version.json
$jsonContent = @{
    Version = $Version
    ReleaseDate = (Get-Date).ToString("yyyy-MM-dd")
    ReleaseNotes = "الإصدار $Version"
} | ConvertTo-Json
Set-Content "version.json" $jsonContent

# Setup.iss
$setupContent = Get-Content "Setup.iss" -Raw
$setupContent = $setupContent -replace 'MyAppVersion ".*?"', "MyAppVersion ""$Version"""
Set-Content "Setup.iss" $setupContent -NoNewline

Write-ColorOutput Green "✓ تم تحديث الإصدار إلى $Version"

# 4. بناء المشروع
Write-ColorOutput Yellow "3. بناء المشروع..."
dotnet build
if ($LASTEXITCODE -ne 0) {
    Write-ColorOutput Red "✗ فشل البناء"
    exit 1
}
Write-ColorOutput Green "✓ تم البناء بنجاح"

# 5. نشر الإصدار
Write-ColorOutput Yellow "4. نشر الإصدار..."
$publishPath = "publish_v$Version"
if (Test-Path $publishPath) {
    Remove-Item $publishPath -Recurse -Force
}
dotnet publish -c Release -r win-x64 --self-contained -o $publishPath
if ($LASTEXITCODE -ne 0) {
    Write-ColorOutput Red "✗ فشل النشر"
    exit 1
}
Write-ColorOutput Green "✓ تم النشر بنجاح"

# 6. نسخ version.json
Write-ColorOutput Yellow "5. نسخ version.json..."
Copy-Item "version.json" $publishPath
Write-ColorOutput Green "✓ تم نسخ version.json"

# 7. إنشاء ملف التثبيت
Write-ColorOutput Yellow "6. إنشاء ملف التثبيت..."
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" "Setup.iss"
if ($LASTEXITCODE -ne 0) {
    Write-ColorOutput Red "✗ فشل إنشاء ملف التثبيت"
    exit 1
}
Write-ColorOutput Green "✓ تم إنشاء ملف التثبيت"

# 8. رفع إلى GitHub
Write-ColorOutput Yellow "7. رفع إلى GitHub..."

# الريبو الرئيسي
Write-ColorOutput Cyan "   - رفع إلى TripleA.2025..."
gh release create v$Version "./Releases/triplea.v$Version.exe" --notes "الإصدار $Version"

# ريبو التحديثات
Write-ColorOutput Cyan "   - رفع إلى TripleA-Releases..."
gh release create v$Version "./Releases/triplea.v$Version.exe" --repo ahmedalhawy3/TripleA-Releases --notes "الإصدار $Version"

Write-ColorOutput Green "✓ تم الرفع بنجاح"

# 9. Git commit
Write-ColorOutput Yellow "8. حفظ التغييرات في Git..."
git add .
git commit -m "Release v$Version"
git push origin main

Write-ColorOutput Green "✓ تم حفظ التغييرات"

Write-ColorOutput Green "=========================================="
Write-ColorOutput Green "تم إنشاء الإصدار $Version بنجاح!"
Write-ColorOutput Green "=========================================="
Write-ColorOutput Yellow "مسار ملف التثبيت: Releases\triplea.v$Version.exe"
