@echo off
setlocal
pushd "%~dp0" || exit /b 1
if exist "kittensurf.exe" (
  start "" "%CD%\kittensurf.exe" --compat-web %*
) else (
  if not exist "out\kittensurf.exe" call compile.cmd
  if not exist "out\kittensurf.exe" exit /b 1
  start "" "%CD%\out\kittensurf.exe" --compat-web %*
)
popd
