@echo off
rem Build a standalone Native AOT ZupuEditor.exe (no .NET runtime needed).
rem Usage: build-native.cmd [ -Architecture x64 ] [ -KeepDebugSymbols ]
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build-native.ps1" %*
if errorlevel 1 (
  echo.
  echo Native build failed.
  pause
  exit /b 1
)
echo.
echo Done. See dist-native\win-x86\ZupuEditor.exe (or win-x64 when -Architecture x64).
