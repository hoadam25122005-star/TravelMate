@echo off
cd /d "%~dp0"
if exist "bin\TravelMate-Windows\TravelMate.exe" cd bin\TravelMate-Windows
echo TravelMate - http://localhost:5080
echo Ctrl+C to stop
if exist TravelMate.exe (
 TravelMate.exe --urls http://localhost:5080
) else (
 dotnet run --urls http://localhost:5080
)
pause
