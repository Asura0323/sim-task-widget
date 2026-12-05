@echo off
rem Build SimTaskWidget with the in-box .NET Framework compiler (offline).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
if errorlevel 1 (
  echo.
  echo Build failed.
  exit /b 1
)
echo.
echo Build finished: dist\SimTaskWidget
