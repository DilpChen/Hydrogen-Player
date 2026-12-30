param(
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$sourceRoot = Split-Path -Parent $PSScriptRoot
$pluginProject = Join-Path $sourceRoot 'plugins\PlaybackInsights\PlaybackInsights.csproj'
$testProject = Join-Path $sourceRoot 'tests\PlaybackInsights.Smoke\PlaybackInsights.Smoke.csproj'
$testOutput = Join-Path $sourceRoot "tests\PlaybackInsights.Smoke\bin\$Configuration\net10.0-windows10.0.19041.0"

& dotnet build $pluginProject -c $Configuration -p:RestoreIgnoreFailedSources=true -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1
if ($LASTEXITCODE) { throw 'Playback Insights build failed.' }
& dotnet build $testProject -c $Configuration -p:RestoreIgnoreFailedSources=true -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1
if ($LASTEXITCODE) { throw 'Playback Insights smoke test build failed.' }

& (Join-Path $testOutput 'PlaybackInsights.Smoke.exe')
if ($LASTEXITCODE) { throw 'Playback Insights smoke test failed.' }
