# TRIPLE.A PR size gate (Claude fix 12) - local, read-only.
#
# Counts files changed between a base ref and HEAD and fails when
# the batch exceeds the agreed limits: <=200 files overall, and
# <=50 files when the batch touches money/permissions surfaces.
# No network, no build, no CI/Actions consumption. Run manually
# before pushing, or wire as an optional local pre-push hook.
#
# Usage (from the repo root):
#   .\tools\check-pr-size.ps1 -BaseRef origin/main
#   .\tools\check-pr-size.ps1 -BaseRef main -MaxFiles 200 -MaxMoneyFiles 50
#
# Exit codes: 0 = within limits, 2 = limit exceeded, 1 = error.

param(
    [string]$BaseRef = 'origin/main',
    [int]$MaxFiles = 200,
    [int]$MaxMoneyFiles = 50
)

$ErrorActionPreference = 'Stop'

# Money/permissions surface path patterns (see
# docs/CLAUDE-FIX-12-MONEY-PERMISSIONS-SURFACE.md). Review these
# whenever a new money surface appears; the doc is the reference.
$moneyPatterns = @(
    'AccountsContent\.',
    'SupplierPaymentsContent\.',
    'OfficeAccountsContent\.',
    'Direct(Withdrawal|Transfer|Deposit)Window',
    'Treasury',
    'PermissionService',
    'AppDbContext\.',
    'Services/Plan4/(Gl|Eta|Postgres)/',
    'Services/AccountingBridge/',
    'Services/Update(Signature|Service)',
    'Services/(ThreeWayMerge|GoogleDriveSync|Backup)',
    'Services/ShellPrintService',
    'Services/DataAuditService',
    'Models/Plan4/GlEntities',
    'transaction\.cs$',
    'OwnersUnion'
)

$repoRoot = git rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($repoRoot)) {
    Write-Host 'ERROR: not inside a git work tree.' -ForegroundColor Red
    exit 1
}

$null = git rev-parse --verify --quiet "$BaseRef^{commit}"
if ($LASTEXITCODE -ne 0) {
    Write-Host "ERROR: base ref '$BaseRef' not found locally. Fetch it first (no fetch is done here)." -ForegroundColor Red
    exit 1
}

$files = @(git -C $repoRoot diff --name-only "$BaseRef...HEAD")
if ($LASTEXITCODE -ne 0) {
    Write-Host 'ERROR: git diff failed.' -ForegroundColor Red
    exit 1
}
$files = @($files | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })

$moneyFiles = @($files | Where-Object {
    $path = $_ -replace '\\', '/'
    $hit = $false
    foreach ($pattern in $moneyPatterns) {
        if ($path -match $pattern) { $hit = $true; break }
    }
    $hit
})

Write-Host "Base: $BaseRef...HEAD"
Write-Host "Changed files: $($files.Count) (limit $MaxFiles)"
Write-Host "Money/permissions files: $($moneyFiles.Count) (limit $MaxMoneyFiles when present)"

$failed = $false
if ($files.Count -gt $MaxFiles) {
    Write-Host "FAIL: batch exceeds $MaxFiles files. Split it before review; do not merge as one batch." -ForegroundColor Red
    $failed = $true
}
if ($moneyFiles.Count -gt $MaxMoneyFiles) {
    Write-Host "FAIL: money/permissions batch exceeds $MaxMoneyFiles files. Split by single concern." -ForegroundColor Red
    $moneyFiles | ForEach-Object { Write-Host "  money: $_" }
    $failed = $true
} elseif ($moneyFiles.Count -gt 0) {
    Write-Host 'Money/permissions files in this batch (review against the surface list):'
    $moneyFiles | ForEach-Object { Write-Host "  money: $_" }
}

if ($failed) { exit 2 }
Write-Host 'PR SIZE OK' -ForegroundColor Green
exit 0
