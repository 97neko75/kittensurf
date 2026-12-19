@echo off
setlocal EnableExtensions
pushd "%~dp0" || exit /b 1
if not exist kittensurf.sln (
  echo Place build.cmd beside kittensurf.sln.
  goto fail
)
if /i "%~1"=="-RecompileShader" (
  "%VULKAN_SDK%\Bin\glslangValidator.exe" -V Browser/Shaders/page.comp -o Browser/Shaders/page.spv || goto fail
  "%VULKAN_SDK%\Bin\spirv-val.exe" --target-env vulkan1.0 Browser/Shaders/page.spv || goto fail
)
dotnet build kittensurf.sln -c Release -m:1 || goto fail
dotnet run --project Tests -c Release --no-build || goto fail
dotnet publish Browser -c Release -r win-x64 --self-contained false --no-restore -o out || goto fail
copy /y README.md out\ >nul || goto fail
copy /y demo.cmd out\ >nul || goto fail
copy /y compat.cmd out\ >nul || goto fail
copy /y check.cmd out\ >nul || goto fail
copy /y check-sites.cmd out\ >nul || goto fail
xcopy "Examples\*" "out\Examples" /E /I /Y >nul || goto fail
start "" /wait "out\kittensurf.exe" --check
if not "%errorlevel%"=="0" goto fail
start "" /wait "out\kittensurf.exe" --check-quickjs
if not "%errorlevel%"=="0" goto fail
start "" /wait "out\kittensurf.exe" --check-worker
if not "%errorlevel%"=="0" goto fail
start "" /wait "out\kittensurf.exe" --check-gpu
if not "%errorlevel%"=="0" echo WARNING: Vulkan check failed. Software mode remains available.
echo Build complete: out\kittensurf.exe
popd
exit /b 0
:fail
echo Build or required check failed. See the output above.
popd
exit /b 1
