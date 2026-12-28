# Run with PowerShell 7 from a trusted checkout on Windows.
$ErrorActionPreference = 'Stop'
$native = Join-Path $PSScriptRoot 'build/native'
cmake -S (Join-Path $PSScriptRoot 'native') -B $native -G 'Visual Studio 17 2022' -A x64 -DBUILD_TESTING=ON
if ($LASTEXITCODE) {throw 'CMake configure failed'}
cmake --build $native --config Release --parallel
if ($LASTEXITCODE) {throw 'GEMCore build failed'}
ctest --test-dir $native -C Release --output-on-failure --no-tests=error
if ($LASTEXITCODE) {throw 'GEMCore tests failed'}
& (Join-Path $PSScriptRoot 'desktop/build.ps1') -OutDir (Join-Path $PSScriptRoot 'dist')
Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'dist/GEMManager.exe') -Algorithm SHA256
