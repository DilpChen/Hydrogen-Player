param(
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$sourceRoot = Split-Path -Parent $PSScriptRoot
$hostProject = Join-Path $sourceRoot 'HydrogenPlayer_NET10\HydrogenPlayer.csproj'
$sampleProject = Join-Path $sourceRoot 'samples\NowPlayingFilePlugin\NowPlayingFilePlugin.csproj'
$sampleOutput = Join-Path $sourceRoot "samples\NowPlayingFilePlugin\bin\$Configuration\net10.0-windows10.0.19041.0"
$hostOutput = Join-Path $sourceRoot "HydrogenPlayer_NET10\bin\$Configuration\net10.0-windows10.0.19041.0\win-x64"

& dotnet build $hostProject -c $Configuration -p:RestoreIgnoreFailedSources=true -p:NuGetAudit=false
if ($LASTEXITCODE) { throw 'Host build failed.' }
& dotnet build $sampleProject -c $Configuration -p:RestoreIgnoreFailedSources=true -p:NuGetAudit=false
if ($LASTEXITCODE) { throw 'Sample plugin build failed.' }

$smokeRoot = Join-Path $env:TEMP "HydrogenPlayer.PluginSmoke.$([guid]::NewGuid().ToString('N'))"
$pluginDirectory = Join-Path $smokeRoot 'Plugins\sample.now-playing-file'
New-Item -ItemType Directory -Path $pluginDirectory -Force | Out-Null
Get-ChildItem -LiteralPath $sampleOutput -File | Copy-Item -Destination $pluginDirectory -Force
Set-Content -LiteralPath (Join-Path $smokeRoot 'Plugins\plugins.json') -Value '{"Enabled":{"sample.now-playing-file":true}}' -Encoding utf8

$process = $null
try
{
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = Join-Path $hostOutput 'HydrogenPlayer.exe'
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.Environment['HYDROGEN_PLAYER_DATA_DIR'] = $smokeRoot
    $process = [System.Diagnostics.Process]::Start($startInfo)
    if ($null -eq $process) { throw 'Could not start Hydrogen Player.' }

    $statePath = Join-Path $pluginDirectory 'now-playing.txt'
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    while (-not (Test-Path -LiteralPath $statePath) -and [DateTime]::UtcNow -lt $deadline)
    {
        if ($process.HasExited) { throw "Hydrogen Player exited with code $($process.ExitCode)." }
        Start-Sleep -Milliseconds 250
    }
    if (-not (Test-Path -LiteralPath $statePath)) { throw 'Plugin did not create now-playing.txt.' }

    $logPath = Join-Path $pluginDirectory 'plugin.log'
    if (-not (Test-Path -LiteralPath $logPath)) { throw 'Plugin log was not created.' }
    $log = Get-Content -LiteralPath $logPath -Raw
    if ($log -notmatch 'Now Playing File plugin initialized') { throw 'Plugin initialization log entry is missing.' }

    'Plugin smoke test passed.'
}
finally
{
    if ($null -ne $process -and -not $process.HasExited)
    {
        $null = $process.CloseMainWindow()
        if (-not $process.WaitForExit(10000))
        {
            Stop-Process -Id $process.Id -Force
            $process.WaitForExit()
        }
    }
    if (Test-Path -LiteralPath $smokeRoot)
    {
        Remove-Item -LiteralPath $smokeRoot -Recurse -Force
    }
}
