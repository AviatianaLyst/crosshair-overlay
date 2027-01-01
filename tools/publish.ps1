# SPDX-License-Identifier: LicenseRef-MITNC-1.1
# Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

param(
    [ValidateSet("self-contained", "framework-dependent")]
    [string]$Mode = "self-contained",

    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64",

    [string]$Output = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "CrosshairOverlay.csproj"
if ([string]::IsNullOrWhiteSpace($Output)) {
    $Output = Join-Path $root ("dist\" + $(if ($Mode -eq "self-contained") { "CrosshairOverlay-$Runtime" } else { "CrosshairOverlay-framework-dependent-$Runtime" }))
}

$arguments = @(
    "publish", $project,
    "-c", "Release",
    "-r", $Runtime,
    "-p:PublishSingleFile=true",
    "-p:DebugType=None",
    "-p:DebugSymbols=false",
    "-o", $Output
)

if ($Mode -eq "self-contained") {
    # One executable with the .NET 8 runtime and WPF inside. Native libraries are extracted
    # on first launch to %TEMP%\.net (standard .NET single-file behaviour).
    $arguments += @(
        "--self-contained", "true",
        "-p:IncludeNativeLibrariesForSelfExtract=true",
        "-p:EnableCompressionInSingleFile=true"
    )
} else {
    # Tiny single executable; requires the .NET 8 Desktop Runtime (x64) on the target PC.
    $arguments += @("--self-contained", "false")
}

Write-Host "Publishing $Mode ($Runtime) -> $Output" -ForegroundColor Cyan
dotnet @arguments
exit $LASTEXITCODE
