@echo off
setlocal
cd /d "%~dp0"
if exist "dist\EmbroidererSim.exe" (
  start "" "dist\EmbroidererSim.exe"
) else (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Build.ps1"
  if errorlevel 1 (pause & exit /b 1)
  start "" "dist\EmbroidererSim.exe"
)
