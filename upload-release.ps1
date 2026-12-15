# معطَّل صراحةً — لا تستخدم هذا السكربت.
#
# كان سكربت عصر Velopack: ينشئ إصدار GitHub ثم يرفع أصولًا
# (TripleAApp-win-Setup.exe وحزم .nupkg) لا ينتجها نظام الإصدار
# الحالي أصلًا، ويطبع «Upload completed successfully» حتى لو غابت
# كل الأصول — نجاح كاذب — ويأخذ GitHub Token كوسيط سطر أوامر
# يظهر في سجل الأوامر وقائمة العمليات.
#
# الطريق المعتمد الوحيد: .\release.ps1 (مثبّت Inno Setup + بصمة
# SHA-256 + الريبوين)، أو .\upload-release-gh.ps1 لرفع مثبّت
# جاهز وبصمته إلى ريبو واحد عبر gh CLI المسجل دخوله.
# أُبقي الملف حارسًا يفشل بصوت عالٍ بدل حذفه صامتًا، حتى لا
# يعيد أحد إحياءه من نسخة قديمة دون أن يقرأ هذا التحذير.
param(
    [string]$Version = "",
    [string]$RepoOwner = "",
    [string]$RepoName = "",
    [string]$ReleaseDir = ""
)

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Write-Host "✗ upload-release.ps1 معطَّل: سكربت Velopack قديم بنجاح كاذب." -ForegroundColor Red
Write-Host "استخدم .\release.ps1 للإصدار الكامل، أو .\upload-release-gh.ps1 لرفع مثبّت جاهز وبصمته." -ForegroundColor Yellow
exit 1
