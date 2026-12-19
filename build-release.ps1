<#
.SYNOPSIS
  Builds a shareable zip of the Terraria Items website.

.DESCRIPTION
  1. Publishes the sync tool as a single self-contained exe (publish\TerrariaItems.Sync.exe).
  2. Runs it: syncs from the wiki (unless -SkipSync) and exports the site to .\dist.
  3. Zips .\dist to TerrariaItems-<date>.zip. The recipient unzips and opens index.html; nothing to install.

.EXAMPLE
  .\build-release.ps1
  .\build-release.ps1 -SkipSync     # re-export from the existing data\terraria-items.json
#>
param(
    [switch]$SkipSync,
    [string]$Runtime = 'win-x64'
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

Write-Host "Publishing sync tool ($Runtime)..." -ForegroundColor Cyan
dotnet publish src/TerrariaItems.Sync -c Release -r $Runtime -o publish --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

$exe = Join-Path $PSScriptRoot 'publish\TerrariaItems.Sync.exe'
$command = if ($SkipSync) { 'export' } else { 'all' }
& $exe $command --data data --out dist
if ($LASTEXITCODE -ne 0) { throw "TerrariaItems.Sync $command failed" }

$zip = Join-Path $PSScriptRoot ("TerrariaItems-{0:yyyy-MM-dd}.zip" -f (Get-Date))
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path (Join-Path $PSScriptRoot 'dist\*') -DestinationPath $zip -CompressionLevel Optimal
$size = '{0:N1} MB' -f ((Get-Item $zip).Length / 1MB)
Write-Host "Created $zip ($size)" -ForegroundColor Green
Write-Host "Share it: unzip anywhere and open index.html."
