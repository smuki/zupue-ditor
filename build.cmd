@echo off
rem One-click build: managed win-x86 zip; optional Native AOT standalone exe.
rem Usage: build.cmd [ -NativeAot ] [ -Architecture x64 ] [ -Configuration Debug ]
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" %*
exit /b %ERRORLEVEL%
