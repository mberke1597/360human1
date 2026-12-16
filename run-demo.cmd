@echo off
rem Starts the 360human PoC and opens it in the browser.
cd /d "%~dp0"
start "" cmd /c "timeout /t 6 >nul && start http://localhost:5080"
dotnet run --project src\Human360.Api --launch-profile http
