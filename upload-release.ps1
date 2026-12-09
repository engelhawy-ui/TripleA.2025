param(
    [Parameter(Mandatory=$true)]
    [string]$Version,
    
    [Parameter(Mandatory=$true)]
    [string]$Token,
    
    [string]$RepoOwner = "ahmedalhawy3",
    [string]$RepoName = "TripleA-Releases",
    [string]$ReleaseDir = "E:\014\edit\SimpleAccountingAppNew\Releases"
)

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = "Stop"

# GitHub API headers
$headers = @{
    Authorization = "token $Token"
    Accept = "application/vnd.github.v3+json"
}

# Release notes
$releaseNotes = @"
# TRIPLE.A v$Version - Integrated Engineering Accounting System

## Changes:
- Enlarged About and Update button icons
- Improved button padding for better visual
- Updated version to v$Version

## Includes:
- TripleAApp-win-Setup.exe - Installation program
- TripleAApp-$Version-full.nupkg - Full release package
- TripleAApp-$Version-delta.nupkg - Update package
- RELEASES - Release metadata file
- releases.win.json - Windows metadata
- assets.win.json - Windows assets

## Installation:
1. Download TripleAApp-win-Setup.exe
2. Run it and follow the installer
3. The program will start automatically
"@

Write-Host "=== Uploading Release v$Version to GitHub ===" -ForegroundColor Cyan

# Step 1: Create Release
Write-Host "1. Creating Release..." -ForegroundColor Yellow
$releaseBody = @{
    tag_name = "v$Version"
    name = "TRIPLE.A v$Version"
    body = $releaseNotes
    draft = $false
    prerelease = $false
} | ConvertTo-Json

$releaseUrl = "https://api.github.com/repos/$RepoOwner/$RepoName/releases"
$releaseResponse = Invoke-RestMethod -Uri $releaseUrl -Method Post -Headers $headers -Body $releaseBody -ContentType "application/json"

Write-Host "OK Release created: $($releaseResponse.html_url)" -ForegroundColor Green

# Step 2: Upload assets
Write-Host "2. Uploading files..." -ForegroundColor Yellow

$assetsToUpload = @(
    "TripleAApp-win-Setup.exe",
    "TripleAApp-$Version-full.nupkg",
    "TripleAApp-$Version-delta.nupkg",
    "RELEASES",
    "releases.win.json",
    "assets.win.json"
)

foreach ($asset in $assetsToUpload) {
    $assetPath = Join-Path $ReleaseDir $asset
    if (Test-Path $assetPath) {
        Write-Host "   Uploading: $asset" -ForegroundColor Cyan
        
        $uploadUrl = $releaseResponse.upload_url -replace "{?name}", $asset
        $uploadResponse = Invoke-RestMethod -Uri $uploadUrl -Method Post -Headers $headers -InFile $assetPath -ContentType "application/octet-stream"
        
        Write-Host "   OK Uploaded: $asset" -ForegroundColor Green
    } else {
        Write-Host "   WARNING File not found: $asset" -ForegroundColor Yellow
    }
}

Write-Host ""
Write-Host "=== Upload completed successfully! ===" -ForegroundColor Green
Write-Host "Release URL: $($releaseResponse.html_url)" -ForegroundColor Cyan
