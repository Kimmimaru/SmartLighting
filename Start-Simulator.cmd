@echo off
setlocal
cd /d "%~dp0"
dotnet run --project SmartLighting.Simulator
if errorlevel 1 pause
endlocal
