@echo off
setlocal
cd /d "%~dp0"
if exist "release\Embroiderer-SIM-0.4.16-win-x64\EmbroidererSim.exe" (
  start "" "release\Embroiderer-SIM-0.4.16-win-x64\EmbroidererSim.exe"
  exit /b 0
)
if exist "dist-0.4.16\EmbroidererSim.exe" (
  start "" "dist-0.4.16\EmbroidererSim.exe"
  exit /b 0
)
if exist "dist\EmbroidererSim.exe" (
  start "" "dist\EmbroidererSim.exe"
) else (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Build.ps1"
  if errorlevel 1 (pause & exit /b 1)
  start "" "dist\EmbroidererSim.exe"
)
