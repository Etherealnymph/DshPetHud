@echo off
rem Register a scheduled task (runs every minute, no window):
rem if the desktop pet is running and this tool is not, start the tool.
setlocal
set TOOL=%~dp0
set VBS=%TOOL%watchdog.vbs
if not exist "%VBS%" (
  echo [X] watchdog.vbs not found.
  pause
  exit /b 1
)
schtasks /Create /TN "DshPetHud-Watchdog" /TR "wscript.exe //B \"%VBS%\"" /SC MINUTE /MO 1 /F
if errorlevel 1 (
  echo.
  echo [X] Failed to create the scheduled task.
  pause
  exit /b 1
)
echo.
echo [OK] Installed: task "DshPetHud-Watchdog" runs every minute (silent).
ping -n 3 127.0.0.1 >nul 2>&1
