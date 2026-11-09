@echo off
taskkill /IM PetHud.exe /F >nul 2>&1
if errorlevel 1 (
  echo DshPetHud was not running.
) else (
  echo DshPetHud stopped.
)
timeout /t 2 >nul
