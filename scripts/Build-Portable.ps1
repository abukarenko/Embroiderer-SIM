param([string]$Python = '', [string]$Version = '0.4.16')
$ErrorActionPreference = 'Stop'
$simRoot = Split-Path $PSScriptRoot -Parent
if (!$Python) { $Python = Join-Path $simRoot '.venv/Scripts/python.exe' }
& (Join-Path $PSScriptRoot 'Build-Native.ps1') -Python $Python
$package = Join-Path $simRoot "release/Embroiderer-SIM-$Version-win-x64"
New-Item -ItemType Directory -Force -Path $package | Out-Null
# A self-contained app needs no separately installed .NET runtime.
dotnet publish (Join-Path $simRoot 'src/EmbroidererSim/EmbroidererSim.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $package --nologo
if ($LASTEXITCODE) { throw 'Desktop publish failed' }
foreach ($folder in @('engine','firmware','examples','docs')) {
    Copy-Item -LiteralPath (Join-Path $simRoot $folder) -Destination $package -Recurse -Force
}
foreach ($name in @('LICENSE','README.md','SOURCES.md','VALIDATION.md','LICENSE-NetTopologySuite.md')) { Copy-Item -LiteralPath (Join-Path $simRoot $name) -Destination $package -Force }
$cache = Join-Path $simRoot '.cache'
New-Item -ItemType Directory -Force -Path $cache | Out-Null
$archive = Join-Path $cache 'python-3.11.9-embed-amd64.zip'
if (!(Test-Path -LiteralPath $archive)) { Invoke-WebRequest 'https://www.python.org/ftp/python/3.11.9/python-3.11.9-embed-amd64.zip' -OutFile $archive }
$runtime = Join-Path $package 'runtime'
Expand-Archive -LiteralPath $archive -DestinationPath $runtime -Force
# Embedded Python stays isolated from the user's installed Python and packages.
@('python311.zip','.','Lib/site-packages','../engine') | Set-Content -LiteralPath (Join-Path $runtime 'python311._pth') -Encoding ASCII
& $Python -m pip install --disable-pip-version-check --only-binary=:all: --upgrade --target (Join-Path $runtime 'Lib/site-packages') -r (Join-Path $simRoot 'engine/requirements.txt')
if ($LASTEXITCODE) { throw 'Python dependency packaging failed' }
& (Join-Path $runtime 'python.exe') -c 'import unicorn, elftools, ezdxf'
if ($LASTEXITCODE) { throw 'Embedded Python validation failed' }
# Keep the release independent of machine-specific interpreter paths and test data.
Get-ChildItem -LiteralPath $package -Directory -Recurse -Filter '__pycache__' | ForEach-Object { if (!$_.FullName.StartsWith([IO.Path]::GetFullPath($package) + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Path outside package' }; Remove-Item -LiteralPath $_.FullName -Recurse -Force }
$zip = Join-Path $simRoot "release/Embroiderer-SIM-$Version-win-x64.zip"
& $Python (Join-Path $PSScriptRoot "Package-Portable.py") $package $zip
if ($LASTEXITCODE) { throw "Portable archive creation failed" }
Get-FileHash -LiteralPath $zip -Algorithm SHA256 | ForEach-Object { "$($_.Hash.ToLowerInvariant())  $([IO.Path]::GetFileName($zip))" } | Set-Content -LiteralPath "$zip.sha256" -Encoding ASCII
Write-Output "Portable package: $zip"
