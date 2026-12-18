@echo off
setlocal
cd /d "%~dp0"
echo Loading Bing, Bilibili and Baidu. No forms will be sent.
start "" /wait "%~dp0kittensurf.exe" --check-sites
set result=%errorlevel%
echo Exit code %result%. Review screenshots and results.txt in site-check-*.
pause
exit /b %result%
