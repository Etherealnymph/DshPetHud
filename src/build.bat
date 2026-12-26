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
  exit /b 1
)

set "SRC=%~dp0"
if not exist "%SRC%..\obj" mkdir "%SRC%..\obj"
call "%SRC%UpdateClient\build-client.cmd" "%SRC%..\obj\UpdateAgent.exe"
if errorlevel 1 exit /b 1
"%CSC%" /nologo /codepage:65001 /target:winexe /out:"%SRC%..\PetHud.exe" /win32icon:"%SRC%..\icon.ico" /optimize+ /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll "/resource:%SRC%..\obj\UpdateAgent.exe,Suite.Updates" "%SRC%UpdateClient\UpdateLauncher.cs" "%SRC%Json.cs" "%SRC%Native.cs" "%SRC%Core.cs" "%SRC%BubbleForm.cs" "%SRC%SettingsForm.cs" "%SRC%PetButtonForm.cs" "%SRC%Program.cs"
if errorlevel 1 (
  echo.
  echo [X] Build failed.
  exit /b 1
)

echo.
echo [OK] Built %SRC%..\PetHud.exe
endlocal
