@echo off
setlocal
cd /d "%~dp0"
set "result=0"
start "" /wait "%~dp0kittensurf.exe" --check
if errorlevel 1 (echo FAIL - WinForms, Canvas and layout & set "result=1") else (echo PASS - WinForms, Canvas and layout)
start "" /wait "%~dp0kittensurf.exe" --check-quickjs
if errorlevel 1 (echo FAIL - QuickJS click and pixels & set "result=1") else (echo PASS - QuickJS click and pixels)
start "" /wait "%~dp0kittensurf.exe" --check-worker
if errorlevel 1 (echo FAIL - HTML and image workers & set "result=1") else (echo PASS - HTML and image workers)
start "" /wait "%~dp0kittensurf.exe" --check-gpu
if errorlevel 1 (echo Vulkan unavailable or pixel check failed - use software mode) else (echo PASS - Vulkan compute pixels)
pause
exit /b %result%
