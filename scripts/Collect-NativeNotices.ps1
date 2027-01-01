param([Parameter(Mandatory=$true)][string]$Destination)
$ErrorActionPreference = 'Stop'
$project = Join-Path (Split-Path $PSScriptRoot -Parent) 'native-compositor/Cargo.toml'
$raw = & cargo metadata --manifest-path $project --locked --format-version 1
if ($LASTEXITCODE -ne 0) { throw 'cargo metadata failed' }
$metadata = $raw | ConvertFrom-Json
$destinationPath = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $destinationPath) { throw 'Notice directory must be fresh' }
New-Item -ItemType Directory -Path $destinationPath | Out-Null
$inventory = foreach ($pkg in $metadata.packages) {
    if ($pkg.name -eq 'glassnest-compositor') { continue }
    $dir = Split-Path $pkg.manifest_path
    $files = @(Get-ChildItem -LiteralPath $dir -File | Where-Object {
        $_.Name -match '^(LICENSE|LICENCE|COPYING|NOTICE|COPYRIGHT|UNLICENSE)'
    })
    if (!$files.Count -or !$pkg.license) { throw "Missing license metadata for $($pkg.name)" }
    $sub = Join-Path $destinationPath ("$($pkg.name)-$($pkg.version)")
    New-Item -ItemType Directory -Path $sub | Out-Null
    foreach ($file in $files) {
        Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $sub $file.Name)
    }
    [pscustomobject]@{Package=$pkg.name;Version=$pkg.version;License=$pkg.license;Files=($files.Name -join '; ')}
}
$inventory | Sort-Object Package,Version | Export-Csv -LiteralPath (Join-Path $destinationPath 'inventory.csv') -NoTypeInformation
