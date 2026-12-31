@echo off
rem Run ZupuEditor with the 32-bit .NET 11 desktop runtime.
rem Usage: run.cmd [--db "path\to\zupu.json"]   (GUI)
rem        run.cmd --json "path\to\zupu.json" --out "out.pdf" [--style ...]   (CLI, see README)
setlocal
set "DLL=%~dp0bin\Release\net11.0-windows\ZupuEditor.dll"
if not exist "%DLL%" (
  echo ZupuEditor.dll not found. Build first: powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
  exit /b 1
)
"C:\Program Files (x86)\dotnet\dotnet.exe" "%DLL%" %*
