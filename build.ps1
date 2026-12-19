param([switch]$RecompileShader)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
if ($RecompileShader) {
    & "$env:VULKAN_SDK\Bin\glslangValidator.exe" -V Browser/Shaders/page.comp -o Browser/Shaders/page.spv
    if ($LASTEXITCODE) {exit $LASTEXITCODE}
    & "$env:VULKAN_SDK\Bin\spirv-val.exe" --target-env vulkan1.0 Browser/Shaders/page.spv
    if ($LASTEXITCODE) {exit $LASTEXITCODE}
}
dotnet build kittensurf.sln -c Release -m:1
if ($LASTEXITCODE) {exit $LASTEXITCODE}
dotnet run --project Tests -c Release --no-build
if ($LASTEXITCODE) {exit $LASTEXITCODE}
dotnet publish Browser -c Release -r win-x64 --self-contained false --no-restore -o out
if ($LASTEXITCODE) {exit $LASTEXITCODE}
Copy-Item README.md,check.cmd,demo.cmd,compat.cmd -Destination out -Force
Copy-Item check-sites.cmd out/ -Force
New-Item -ItemType Directory -Force out/Examples | Out-Null
Copy-Item Examples/* -Destination out/Examples -Recurse -Force
foreach ($test in '--check','--check-quickjs','--check-worker','--check-gpu') {
    $p=Start-Process -FilePath "$PSScriptRoot\out\kittensurf.exe" -ArgumentList $test -Wait -PassThru
    if ($p.ExitCode -ne 0) {
        if ($test -eq '--check-gpu') { Write-Warning 'Vulkan unavailable or pixel test failed. Software rendering is still available.' }
        else { throw "Smoke test $test failed ($($p.ExitCode))" }
    } else { Write-Host "PASS $test" }
}
