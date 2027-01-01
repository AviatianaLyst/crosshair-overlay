param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$project = Join-Path (Split-Path -Parent $PSScriptRoot) "CrosshairOverlay.csproj"
Write-Host "Building $project ($Configuration)..." -ForegroundColor Cyan
dotnet build $project -c $Configuration
exit $LASTEXITCODE
