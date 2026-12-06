param(
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$msbuild = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
if (-not (Test-Path $msbuild)) {
    throw "MSBuild.exe not found at $msbuild"
}

$proj = Join-Path $PSScriptRoot "Pebble.csproj"
Write-Host "Building Pebble ($Configuration)..." -ForegroundColor Cyan
& $msbuild $proj /p:Configuration=$Configuration /p:Platform=AnyCPU /nologo /v:minimal
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}

$exe = Join-Path $PSScriptRoot "bin\$Configuration\Pebble.exe"
Write-Host "Build succeeded: $exe" -ForegroundColor Green
