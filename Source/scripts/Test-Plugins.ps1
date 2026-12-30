param(
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$sourceRoot = Split-Path -Parent $PSScriptRoot
$hostProject = Join-Path $sourceRoot 'HydrogenPlayer_NET10\HydrogenPlayer.csproj'
$hostOutput = Join-Path $sourceRoot "HydrogenPlayer_NET10\bin\$Configuration\net10.0-windows10.0.19041.0\win-x64"
$extensions = Join-Path $hostOutput 'Extensions'

& dotnet build $hostProject -c $Configuration -p:RestoreIgnoreFailedSources=true -p:NuGetAudit=false -m:1
if ($LASTEXITCODE) { throw 'Host build failed.' }

# Exercise the actual bundles copied by the host, including the sample plugin.
Add-Type -AssemblyName System.IO.Compression.FileSystem
foreach ($name in 'Wallpaper', 'PlaybackInsights', 'NowPlayingFilePlugin') {
    $zip = [System.IO.Compression.ZipFile]::OpenRead((Join-Path $extensions "$name.hpplugin"))
    try {
        $manifest = Get-Content -LiteralPath (Join-Path $sourceRoot "plugins\$name\plugin.json") -Raw -Encoding UTF8 | ConvertFrom-Json
        if (!$zip.GetEntry('plugin.json') -or !$zip.GetEntry($manifest.assembly)) {
            throw "Missing manifest or plugin assembly in $name.hpplugin."
        }
    } finally {
        $zip.Dispose()
    }
}

$smokeRoot = Join-Path $env:TEMP "HydrogenPlayer.PluginSmoke.$([guid]::NewGuid().ToString('N'))"
$pluginDirectory = Join-Path $smokeRoot 'Plugins\sample.now-playing-file'

$process = $null
try
{
    [System.IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $extensions 'NowPlayingFilePlugin.hpplugin'), $pluginDirectory)
    Set-Content -LiteralPath (Join-Path $smokeRoot 'Plugins\plugins.json') -Value '{"Enabled":{"sample.now-playing-file":true}}' -Encoding utf8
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
