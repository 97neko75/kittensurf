@echo off
setlocal
pushd "%~dp0" || exit /b 1
if exist "kittensurf.exe" (
  start "" "kittensurf.exe" "%CD%\Examples\orbit.html"
) else (
  if not exist "out\kittensurf.exe" call compile.cmd
  if not exist "out\kittensurf.exe" exit /b 1
  start "" "out\kittensurf.exe" "%CD%\Examples\orbit.html"
)
popd
