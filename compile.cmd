@echo off
setlocal
pushd "%~dp0" || exit /b 1
dotnet build kittensurf.sln -c Release -m:1 || goto failed
dotnet publish Browser -c Release -r win-x64 --self-contained false --no-restore -o out || goto failed
xcopy "Examples\*" "out\Examples\" /E /I /Y >nul || goto failed
copy /y demo.cmd out\ >nul || goto failed
copy /y compat.cmd out\ >nul || goto failed
echo Built out\kittensurf.exe
popd
exit /b 0
:failed
popd
pause
exit /b 1
