[CmdletBinding()]
param(
    [string]$ProjectRoot = ''
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($ProjectRoot)) {
    $scriptDirectory = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
    $ProjectRoot = Split-Path -Parent $scriptDirectory
}
$projectDirectory = Join-Path $ProjectRoot 'HydrogenPlayer_NET10'
$stringsDirectory = Join-Path $projectDirectory 'Strings'

function Read-Resources([string]$path) {
    [xml](Get-Content -LiteralPath $path -Raw -Encoding UTF8)
}

$zh = Read-Resources (Join-Path $stringsDirectory 'zh-CN\Resources.resw')
$en = Read-Resources (Join-Path $stringsDirectory 'en-US\Resources.resw')
$zhKeys = @($zh.root.data | ForEach-Object { $_.name })
$enKeys = @($en.root.data | ForEach-Object { $_.name })
$zhLookup = @{}; foreach ($item in $zh.root.data) { $zhLookup[$item.name] = $item.value }
$enLookup = @{}; foreach ($item in $en.root.data) { $enLookup[$item.name] = $item.value }

$duplicateZhKeys = @($zhKeys | Group-Object | Where-Object Count -gt 1)
$duplicateEnKeys = @($enKeys | Group-Object | Where-Object Count -gt 1)
if ($duplicateZhKeys.Count -gt 0 -or $duplicateEnKeys.Count -gt 0) {
    throw "Duplicate resource keys detected: zh=$($duplicateZhKeys.Name -join ','); en=$($duplicateEnKeys.Name -join ',')"
}

$keyDifferences = @(Compare-Object $zhKeys $enKeys)
if ($keyDifferences.Count -gt 0) {
    $details = ($keyDifferences | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }) -join '; '
    throw "Resource key mismatch: $details"
}

$untranslated = @($en.root.data | Where-Object { $_.value -match '[\u4E00-\u9FFF]' })
if ($untranslated.Count -gt 0) {
    $details = ($untranslated | Select-Object -First 20 | ForEach-Object { $_.name }) -join ', '
    throw "en-US still contains Chinese in $($untranslated.Count) resources: $details"
}

$referencedKeys = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
$sourceFiles = Get-ChildItem -LiteralPath $projectDirectory -Recurse -File |
    Where-Object { $_.Extension -in '.cs', '.xaml' -and $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }

foreach ($file in $sourceFiles) {
    $content = Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8
    foreach ($match in [regex]::Matches($content, 'Loc\.(?:Get|Format)\("([^"]+)"')) {
        [void]$referencedKeys.Add($match.Groups[1].Value)
    }
    foreach ($match in [regex]::Matches($content, "Loc\.Get\('([^']+)'\)")) {
        [void]$referencedKeys.Add($match.Groups[1].Value)
    }
}

$missing = @($referencedKeys | Where-Object { -not $enLookup.ContainsKey($_) -or -not $zhLookup.ContainsKey($_) })
if ($missing.Count -gt 0) {
    throw "Missing localized resources: $($missing -join ', ')"
}

Write-Host "Localization OK: $($zhKeys.Count) keys, $($referencedKeys.Count) code/XAML references checked."
