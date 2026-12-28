# معطَّل صراحةً (2026-12-26) — لا تستخدم هذا السكربت.
#
# كان يرفع مثبّتًا جاهزًا وبصمته فقط (أصلان) إلى ريبو افتراضي
# TripleA.2025، بينما العميل يقرأ TripleA-Releases ويتوقع
# أصول release.ps1 كاملة (مثبّت + manifest + delta وبصماتها،
# وبيان موقّع عند التفعيل). رفع جزئي = إصدار ناقص يكسر
# التحديث الجزئي أو يصل للريبو الخطأ، وملاحظاته كانت تصف
# المثبّت بأنه Inno Setup وهو المخصص WPF في Installer/.
# الطريق المعتمد الوحيد: .\release.ps1
# أُبقي الملف حارسًا يفشل بصوت عالٍ بدل حذفه صامتًا، حتى لا
# يعيد أحد إحياءه من نسخة قديمة دون أن يقرأ هذا التحذير.
param(
    [string]$Version = "",
    [string]$RepoOwner = "",
    [string]$RepoName = "",
    [string]$ProjectDir = "",
    [string]$ReleaseDir = "",
    [switch]$ForceReplace
)

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Write-Host "✗ upload-release-gh.ps1 معطَّل: رفع جزئي لأصلين إلى ريبو غير ريبو التحديث." -ForegroundColor Red
Write-Host "استخدم .\release.ps1 للإصدار الكامل بأصوله كلها على TripleA-Releases." -ForegroundColor Yellow
exit 1
