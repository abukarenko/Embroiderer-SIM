param([string]$Python = '', [string]$Zig = '')
$ErrorActionPreference = 'Stop'
$simRoot = Split-Path $PSScriptRoot -Parent
if (!$Python) { $Python = Join-Path $simRoot '.venv/Scripts/python.exe' }
$source = Join-Path $simRoot 'engine/native/scheduler.c'
$binary = Join-Path $simRoot 'engine/native/scheduler.dll'
$stamp = Join-Path $simRoot 'engine/native/build.json'
# Canonical line endings keep the prebuilt DLL valid after a Windows Git checkout.
$sourceText = (Get-Content -LiteralPath $source -Raw -Encoding UTF8).Replace("`r`n", "`n")
$hasher = [Security.Cryptography.SHA256]::Create()
try { $sourceHash = [BitConverter]::ToString($hasher.ComputeHash([Text.Encoding]::UTF8.GetBytes($sourceText))).Replace('-', '').ToLowerInvariant() }
finally { $hasher.Dispose() }
if ((Test-Path -LiteralPath $binary) -and (Test-Path -LiteralPath $stamp)) {
    $previous = Get-Content -LiteralPath $stamp -Raw | ConvertFrom-Json
    if ($previous.source -eq $sourceHash -and $previous.binary -eq (Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash.ToLowerInvariant()) { return }
}
if (!$Zig) { $Zig = Join-Path $simRoot '.cache/zig/ziglang/zig.exe' }
if (!(Test-Path -LiteralPath $Zig)) {
    & $Python -m pip install --disable-pip-version-check --target (Join-Path $simRoot '.cache/zig') ziglang==0.13.0
    if ($LASTEXITCODE) { throw 'Zig installation failed' }
}
$unicornRoot = & $Python -c 'import unicorn; from pathlib import Path; print(Path(unicorn.__file__).parent)'
if ($LASTEXITCODE) { throw 'Unicorn 2.1.4 is required' }
$importLibrary = Join-Path $simRoot '.cache/unicorn-import.lib'
& $Zig dlltool -m i386:x86-64 -d (Join-Path $simRoot 'engine/native/unicorn.def') -l $importLibrary
if ($LASTEXITCODE) { throw 'Import library failed' }
& $Zig cc -target x86_64-windows-gnu -shared -O3 -s -I (Join-Path $unicornRoot 'include') $source $importLibrary -o $binary
if ($LASTEXITCODE) { throw 'Native scheduler build failed' }
@{ source=$sourceHash; binary=(Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash.ToLowerInvariant(); compiler='Zig 0.13.0'; unicorn='2.1.4' } | ConvertTo-Json | Set-Content -LiteralPath $stamp -Encoding UTF8
$mingwLicense = Join-Path (Split-Path $Zig -Parent) 'lib/libc/mingw/COPYING'
if (Test-Path -LiteralPath $mingwLicense) { Copy-Item -LiteralPath $mingwLicense -Destination (Join-Path $simRoot 'engine/native/LICENSE-mingw.txt') -Force }
