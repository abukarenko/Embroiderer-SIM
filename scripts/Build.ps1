param([string]$Python = '', [string]$OutputDirectory = 'dist')
$ErrorActionPreference = 'Stop'
$simRoot = Split-Path $PSScriptRoot -Parent
if (!$Python) { $localPython = Join-Path $simRoot '.venv/Scripts/python.exe'; $Python = if (Test-Path -LiteralPath $localPython) { $localPython } else { 'python' } }
$pythonPath = (Get-Command $Python).Source
& $pythonPath -c 'import unicorn, elftools, ezdxf'
if ($LASTEXITCODE) { throw 'Install engine/requirements.txt using the chosen Python interpreter.' }
& (Join-Path $PSScriptRoot 'Build-Native.ps1') -Python $Python
$outDir = Join-Path $simRoot $OutputDirectory
dotnet publish (Join-Path $simRoot 'src/EmbroidererSim/EmbroidererSim.csproj') -c Release -o $outDir --nologo
if ($LASTEXITCODE) { throw 'Desktop build failed.' }
foreach ($folder in @('engine','firmware','examples','docs')) {
    Copy-Item -LiteralPath (Join-Path $simRoot $folder) -Destination $outDir -Recurse -Force
}
@{ python = $pythonPath } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $outDir 'runtime.json') -Encoding UTF8
@{ python = $pythonPath } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $simRoot 'runtime.json') -Encoding UTF8
foreach ($name in @('LICENSE','README.md','SOURCES.md','VALIDATION.md','LICENSE-NetTopologySuite.md')) { Copy-Item -LiteralPath (Join-Path $simRoot $name) -Destination $outDir -Force }
Write-Output "Ready: $outDir/EmbroidererSim.exe"
