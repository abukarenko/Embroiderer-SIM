param([string]$Source = (Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'Вышиватель/firmware'), [switch]$Rebuild)
$ErrorActionPreference = 'Stop'
$simRoot = Split-Path $PSScriptRoot -Parent
$Source = [IO.Path]::GetFullPath($Source).TrimEnd([char[]]'\/')
if ($Rebuild) {
    & (Join-Path $Source 'build.ps1')
    & (Join-Path $Source 'build.ps1') -AutoSpeed
}
$manifest = @{ firmware = 'Embroiderer 0.4.0'; source = 'https://github.com/abukarenko/Embroiderer_GRBL'; sourceCommit = (git -C $Source rev-parse HEAD); engine = 'Unicorn ARM Thumb Cortex-M3'; artifacts = @{} }
foreach ($variant in @('manual','auto')) {
    $elf = Join-Path $Source "build/$variant/Vyshivatel.elf"
    if (!(Test-Path -LiteralPath $elf)) { throw "Build firmware first: $elf" }
    $target = Join-Path $simRoot "firmware/$variant/Embroiderer.elf"
    Copy-Item -LiteralPath $elf -Destination $target -Force
    $manifest.artifacts[$variant] = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant()
}
$sourceDir = Join-Path $simRoot 'firmware/source'
foreach ($file in Get-ChildItem -LiteralPath $Source -File -Recurse | Where-Object {
    $_.FullName.Substring($Source.Length) -notmatch '[\\/](\.git|build)[\\/]' -and
    ($_.Extension -in '.c','.h','.s','.ld','.ioc','.ps1','.py','.md','.png','.jpg','.jpeg','.hex','.sha256' -or $_.Name -like 'LICENSE*' -or $_.Name -in '.project','.cproject','.mxproject')
}) {
    $relative = $file.FullName.Substring($Source.Length).TrimStart([char[]]'\/')
    $target = Join-Path $sourceDir $relative
    New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
    Copy-Item -LiteralPath $file.FullName -Destination $target -Force
}
if (!(Test-Path -LiteralPath (Join-Path $sourceDir 'Core/Grbl/gcode.c'))) { throw 'Firmware source snapshot is empty.' }
Copy-Item -LiteralPath (Join-Path $simRoot 'LICENSE') -Destination (Join-Path $sourceDir 'LICENSE') -Force
$manifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $simRoot 'firmware/manifest.json') -Encoding UTF8
Write-Output 'ELF snapshots, source and checksums synchronized. Rebuild the desktop package next.'
