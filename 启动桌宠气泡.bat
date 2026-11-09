@echo off
cd /d "%~dp0"

if not exist "PetHud.exe" (
  echo [X] PetHud.exe not found - run src\build.bat first.
  pause
  exit /b 1
)
if not exist "bridge\bridge.js" (
  echo [X] bridge\bridge.js not found - the folder is incomplete.
  pause
  exit /b 1
)

start "" "PetHud.exe"
exit /b 0
