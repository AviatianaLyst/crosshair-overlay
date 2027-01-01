# SPDX-License-Identifier: LicenseRef-MITNC-1.1
# Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$project = Join-Path (Split-Path -Parent $PSScriptRoot) "CrosshairOverlay.csproj"
Write-Host "Building $project ($Configuration)..." -ForegroundColor Cyan
dotnet build $project -c $Configuration
exit $LASTEXITCODE
