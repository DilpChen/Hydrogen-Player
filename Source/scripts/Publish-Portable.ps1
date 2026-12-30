$ErrorActionPreference = 'Stop'
$sourceDirectory = Split-Path -Parent $PSScriptRoot
$repoRoot = Split-Path -Parent $sourceDirectory
$dist = Join-Path $repoRoot 'Dist'
$templates = Join-Path $repoRoot 'packaging\portable'
$package = Join-Path $dist 'HydrogenPlayer-Portable'
$stage = Join-Path $dist ('.publish-' + [guid]::NewGuid().ToString('N'))
$runtime = Join-Path $stage 'Portable'

# Never replace a previously run copy, a linked folder or an unrelated directory.
function Assert-ReplaceablePackage {
    if (!(Test-Path -LiteralPath $package)) { return }
    foreach ($path in $package, (Join-Path $package 'Portable')) {
        $item = Get-Item -LiteralPath $path -Force
        if (!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Refusing to replace $path."
        }
        foreach ($name in 'Data', 'Music') {
            if (Test-Path -LiteralPath (Join-Path $path $name)) {
                throw "Move your existing package out of Dist before publishing. Found $path\$name."
            }
        }
    }
    if (!(Test-Path -LiteralPath (Join-Path $package 'Portable\portable.flag') -PathType Leaf)) {
        throw "Unrecognized output folder: $package"
    }
}

Push-Location -LiteralPath $sourceDirectory
try {
    if ((Test-Path -LiteralPath $dist) -and ((Get-Item -LiteralPath $dist -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Refusing to publish through a linked Dist folder."
    }
    Assert-ReplaceablePackage
    New-Item -ItemType Directory -Path $runtime | Out-Null
    dotnet publish HydrogenPlayer_NET10/HydrogenPlayer.csproj -c Release -m:1 -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $runtime
    if ($LASTEXITCODE) { throw 'Publish failed.' }
    Set-Content -LiteralPath (Join-Path $runtime 'portable.flag') -Value 'Hydrogen Player' -Encoding ascii

    # Build a standalone distribution from the tracked templates, never from a used player.
    Copy-Item -LiteralPath (Join-Path $templates '启动播放器.cmd'), (Join-Path $templates '先读我.txt'),
        (Join-Path $repoRoot 'LICENSE'), (Join-Path $repoRoot 'Notices') -Destination $stage -Recurse
    foreach ($name in 'HydrogenPlayer.exe', 'Extensions\Wallpaper.hpplugin', 'Extensions\PlaybackInsights.hpplugin', 'Extensions\NowPlayingFilePlugin.hpplugin') {
        if (!(Test-Path -LiteralPath (Join-Path $runtime $name) -PathType Leaf)) {
            throw "Missing required file: $name"
        }
    }

    . (Join-Path $PSScriptRoot 'Sign-Publish.ps1')
    $null = Set-PublishIntegrityLevel -PublishDirectory $runtime

    Assert-ReplaceablePackage
    if (Test-Path -LiteralPath $package) {
        Remove-Item -LiteralPath $package -Recurse -Force
    }
    Move-Item -LiteralPath $stage -Destination $package
    Write-Host "Ready: $package\启动播放器.cmd"
} finally {
    if (Test-Path -LiteralPath $stage) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
    Pop-Location
}
