param(
    [ValidateSet('x64','arm64')][string]$Architecture = 'x64',
    [ValidateSet('Debug','Release')][string]$Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$web = Join-Path $root 'src/Web'
$nativeBuild = Join-Path $root "build/native-$Architecture"

$cmake = (Get-Command cmake.exe -ErrorAction SilentlyContinue).Source
if (!$cmake) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
    if (Test-Path $vswhere) {
        $cmake = & $vswhere -latest -products '*' -find 'Common7/IDE/CommonExtensions/Microsoft/CMake/CMake/bin/cmake.exe' | Select-Object -First 1
    }
}
if (!$cmake) { throw 'Install CMake and Visual Studio 2022 Desktop development with C++.' }
& $cmake -S (Join-Path $root 'src/Native') -B $nativeBuild -G 'Visual Studio 17 2022' -A $Architecture
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& $cmake --build $nativeBuild --config $Configuration --parallel
if ($LASTEXITCODE) { exit $LASTEXITCODE }

Push-Location $web
try {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { $lockfile = [BitConverter]::ToString($sha.ComputeHash([IO.File]::ReadAllBytes((Join-Path $web 'package-lock.json')))) }
    finally { $sha.Dispose() }
    $stamp = 'node_modules/.snowmira-install'
    if (!(Test-Path $stamp) -or (Get-Content -Raw $stamp).Trim() -ne $lockfile) {
        & npm.cmd ci --prefer-offline --no-audit --no-fund
        if ($LASTEXITCODE) { exit $LASTEXITCODE }
        Set-Content -LiteralPath $stamp -Value $lockfile
    }
    & npm.cmd run build
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
finally { Pop-Location }
