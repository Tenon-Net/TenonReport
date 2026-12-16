@echo off
setlocal
where pwsh >nul 2>nul
if %errorlevel%==0 (
  pwsh -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\demo.ps1" start -OpenBrowser %*
) else (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\demo.ps1" start -OpenBrowser %*
)
if errorlevel 1 (
  echo.
  pause
)
