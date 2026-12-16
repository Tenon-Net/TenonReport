@echo off
setlocal
where pwsh >nul 2>nul
if %errorlevel%==0 (
  pwsh -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\demo.ps1" stop %*
) else (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\demo.ps1" stop %*
)
if errorlevel 1 (
  echo.
  pause
)
