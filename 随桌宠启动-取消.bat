@echo off
rem Remove the "start with the pet" scheduled task.
schtasks /Delete /TN "DshPetHud-Watchdog" /F
if errorlevel 1 (
  echo.
  echo [i] Task was not installed.
) else (
  echo.
  echo [OK] Removed task "DshPetHud-Watchdog".
)
ping -n 3 127.0.0.1 >nul 2>&1
