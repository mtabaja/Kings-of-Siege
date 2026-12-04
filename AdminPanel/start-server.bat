@echo off
cd /d "%~dp0"
if "%PORT%"=="" set PORT=9000
echo Starting Kings of Siege admin panel on http://localhost:%PORT% ...
node server.js
pause
