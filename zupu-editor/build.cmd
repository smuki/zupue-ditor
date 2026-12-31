@echo off
rem Manual csc build (no MSBuild / no named pipes); see build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" -Configuration Release
if errorlevel 1 exit /b 1
echo.
echo Built:
echo   "%~dp0bin\Release\net11.0-windows\ZupuEditor.exe"  (or run.cmd)
echo Run DLL with the 32-bit .NET 11 runtime:
echo   "C:\Program Files (x86)\dotnet\dotnet.exe" "%~dp0bin\Release\net11.0-windows\ZupuEditor.dll"
