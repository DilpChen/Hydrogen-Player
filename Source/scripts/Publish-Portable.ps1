$ErrorActionPreference = "Stop"
Push-Location (Split-Path $PSScriptRoot -Parent)
$sourceDirectory = (Resolve-Path -LiteralPath $PWD).Path
$outputDirectory = Join-Path $sourceDirectory 'Portable'
$stagingRoot = Join-Path $sourceDirectory ('.publish-staging-' + [guid]::NewGuid().ToString('N'))
$stagingOutput = Join-Path $stagingRoot 'Portable'
try {
    New-Item -ItemType Directory -Path $stagingOutput | Out-Null
    dotnet publish HydrogenPlayer_NET10/HydrogenPlayer.csproj -c Release -r win-x64 --self-contained true -p:RestorePackagesPath="$PWD\.packages" -p:DebugType=None -p:DebugSymbols=false -o $stagingOutput
    if ($LASTEXITCODE) { throw "Publish failed." }
    Set-Content -LiteralPath (Join-Path $stagingOutput 'portable.flag') -Value "Hydrogen Player"

    # Reuse the same best-effort Medium integrity fix as the signing script.
    # Dot-sourcing deliberately skips the signing entry point.
    . (Join-Path $PSScriptRoot 'Sign-Publish.ps1')
    $null = Set-PublishIntegrityLevel -PublishDirectory $stagingOutput

    # Replace only the Source development output, and only after publish succeeds.
    # The sibling root Portable distributed to users is never touched. Refuse to
    # delete a development output that has been used as a real portable library.
    if (Test-Path -LiteralPath $outputDirectory) {
        $protectedPaths = @('Data', 'Music') | ForEach-Object { Join-Path $outputDirectory $_ } |
            Where-Object { Test-Path -LiteralPath $_ }
        if ($protectedPaths.Count -gt 0) {
            throw "Refusing to replace $outputDirectory because it contains user data: $($protectedPaths -join ', '). Back it up and move it aside first."
        }
        Remove-Item -LiteralPath $outputDirectory -Recurse -Force
    }
    Move-Item -LiteralPath $stagingOutput -Destination $outputDirectory
    Write-Host "Ready: $outputDirectory\HydrogenPlayer.exe"
} finally {
    if (Test-Path -LiteralPath $stagingRoot) {
        Remove-Item -LiteralPath $stagingRoot -Recurse -Force
    }
    Pop-Location
}
