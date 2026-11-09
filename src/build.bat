@echo off
setlocal
rem ------------------------------------------------------------------
rem  Build PetHud.exe with the .NET Framework csc (no SDK needed).
rem  Usage: double-click this file.
rem ------------------------------------------------------------------
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo [X] csc.exe not found. Install .NET Framework 4.x first.
  pause
  exit /b 1
)

set SRC=%~dp0
set ICON=
if exist "%SRC%..\icon.ico" set ICON=/win32icon:"%SRC%..\icon.ico"
"%CSC%" /nologo /target:winexe /out:"%SRC%..\PetHud.exe" %ICON% /optimize+ /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll "%SRC%Json.cs" "%SRC%Native.cs" "%SRC%Core.cs" "%SRC%BubbleForm.cs" "%SRC%SettingsForm.cs" "%SRC%PetButtonForm.cs" "%SRC%Program.cs"
if errorlevel 1 (
  echo.
  echo [X] Build failed.
  pause
  exit /b 1
)

echo.
echo [OK] Built %SRC%..\PetHud.exe
ping -n 3 127.0.0.1 >nul 2>&1
endlocal
