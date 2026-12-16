@echo off
setlocal
cd /d "%~dp0"
set "ASPNETCORE_ENVIRONMENT=Development"
set "ASPNETCORE_URLS=https://localhost:7163"
set "SMARTLIGHTING_BOOTSTRAP_PASSWORD="
set "ConnectionStrings__SmartLightingDb=Server=localhost;Database=SmartLightingDb_Test;Trusted_Connection=True;TrustServerCertificate=True"
echo SmartLightingDb_Test  https://localhost:7163
dotnet run --project SmartLighting.Web --no-launch-profile
if errorlevel 1 pause
endlocal
