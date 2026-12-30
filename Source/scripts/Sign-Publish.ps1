[CmdletBinding()]
param(
    [string]$PublishDirectory = '',
    [string]$CertificateThumbprint = $env:HYDROGEN_SIGN_CERT_THUMBPRINT,
    [string]$TimestampUrl = 'http://timestamp.digicert.com',
    [switch]$SkipTimestamp
)

$ErrorActionPreference = 'Stop'

# Shared by portable publishing and signing. Dot-sourcing this file only loads
# the function; the signing entry point below runs only when invoked directly.
function Set-PublishIntegrityLevel {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$PublishDirectory)

    $appExecutable = Join-Path $PublishDirectory 'HydrogenPlayer.exe'
    if (-not (Test-Path -LiteralPath $appExecutable -PathType Leaf)) {
        Write-Warning "Cannot set Medium integrity because the executable is missing: $appExecutable"
        return $false
    }

    try {
        $root = [System.IO.Path]::GetPathRoot((Resolve-Path -LiteralPath $appExecutable).Path).TrimEnd('\')
        $volume = Get-Volume -DriveLetter $root -ErrorAction Stop
        if ($volume.FileSystem -ne 'NTFS') {
            Write-Warning "Medium integrity was not set on ${appExecutable}: volume $root uses $($volume.FileSystem), but icacls integrity labels require NTFS."
            return $false
        }
    }
    catch {
        Write-Warning "Could not confirm NTFS for ${appExecutable}: $($_.Exception.Message)"
    }

    try {
        # A Low-integrity executable cannot call Shell_NotifyIcon against the normal
        # desktop taskbar. Medium is the normal desktop level, not elevation.
        $output = & icacls.exe $appExecutable /setintegritylevel Medium 2>&1
        if ($LASTEXITCODE -ne 0) {
            Write-Warning "icacls could not set Medium integrity on $appExecutable (exit code $LASTEXITCODE): $($output -join ' ')"
            return $false
        }
    }
    catch {
        Write-Warning "icacls could not set Medium integrity on ${appExecutable}: $($_.Exception.Message)"
        return $false
    }

    Write-Host "Set Medium integrity label: $appExecutable"
    return $true
}

# Do not sign or require a certificate when another publish script dot-sources
# this file to reuse Set-PublishIntegrityLevel.
if ($MyInvocation.InvocationName -ne '.') {
    if ([string]::IsNullOrWhiteSpace($PublishDirectory)) {
        $repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
        $PublishDirectory = Join-Path $repoRoot 'Dist\HydrogenPlayer-Portable\Portable'
    }

    $PublishDirectory = (Resolve-Path -LiteralPath $PublishDirectory).Path
    $targets = @('HydrogenPlayer.exe', 'HydrogenPlayer.dll') | ForEach-Object {
        Join-Path $PublishDirectory $_
    }
    foreach ($target in $targets) {
        if (-not (Test-Path -LiteralPath $target -PathType Leaf)) {
            throw "Publish output is missing: $target"
        }
    }

    if ([string]::IsNullOrWhiteSpace($CertificateThumbprint)) {
        $certificate = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
            Where-Object {
                $_.Subject -eq 'CN=LocalDeveloper' -and
                $_.HasPrivateKey -and
                $_.NotAfter -gt (Get-Date)
            } |
            Sort-Object NotAfter -Descending |
            Select-Object -First 1
    }
    else {
        $normalizedThumbprint = ($CertificateThumbprint -replace '\s', '').ToUpperInvariant()
        $certificate = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
            Where-Object { $_.Thumbprint -eq $normalizedThumbprint } |
            Select-Object -First 1
    }

    if ($null -eq $certificate) {
        throw 'No valid code-signing certificate with a private key was found in Cert:\CurrentUser\My.'
    }
    if (-not $certificate.HasPrivateKey) {
        throw "The certificate $($certificate.Thumbprint) has no private key."
    }

    $signtoolCandidates = foreach ($kitsRoot in @(
            "${env:ProgramFiles(x86)}\Windows Kits\10\bin",
            "$env:ProgramFiles\Windows Kits\10\bin"
        )) {
        if (Test-Path -LiteralPath $kitsRoot) {
            Get-ChildItem -LiteralPath $kitsRoot -Directory |
                Sort-Object Name -Descending |
                ForEach-Object { Join-Path $_.FullName 'x64\signtool.exe' }
        }
    }
    $signtool = $signtoolCandidates |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
        Select-Object -First 1
    if (-not $signtool) {
        throw 'signtool.exe was not found in the Windows 10/11 SDK.'
    }

    Write-Host "Signing certificate: $($certificate.Subject)"
    Write-Host "Thumbprint: $($certificate.Thumbprint)"
    Write-Host "Valid until: $($certificate.NotAfter.ToString('yyyy-MM-dd HH:mm:ss'))"
    Write-Host "signtool: $signtool"

    foreach ($target in $targets) {
        Write-Host "Signing $target"
        $parameters = @('sign', '/sha1', $certificate.Thumbprint, '/fd', 'SHA256', '/d', 'Hydrogen Player')
        if (-not $SkipTimestamp) {
            $parameters += @('/tr', $TimestampUrl, '/td', 'SHA256')
        }
        $parameters += $target

        & $signtool @parameters
        if ($LASTEXITCODE -ne 0) {
            throw "signtool failed for $target (exit code $LASTEXITCODE)."
        }
    }

    foreach ($target in $targets) {
        $signature = Get-AuthenticodeSignature -LiteralPath $target
        if ($signature.Status -ne 'Valid') {
            throw "Signature verification failed for ${target}: $($signature.Status) - $($signature.StatusMessage)"
        }

        Write-Host "Verified $target | $($signature.Status) | $($signature.SignerCertificate.Subject)"
    }

    if (-not (Set-PublishIntegrityLevel -PublishDirectory $PublishDirectory)) {
        Write-Warning 'Publish completed, but the executable is not confirmed as Medium integrity.'
    }
}
