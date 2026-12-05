# Builds a single-file, self-contained Japr.exe (no .NET install needed on the target PC).
# Usage:  .\publish.ps1            -> dist\Japr.exe
#         .\publish.ps1 -Test      -> run unit tests first
param([switch]$Test, [string]$Runtime = "win-x64")
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

if ($Test) {
    dotnet test tests\Japr.Core.Tests --nologo -v q
    if ($LASTEXITCODE) { throw "tests failed" }
}

$dist = Join-Path $PSScriptRoot "dist"
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
dotnet publish src\Japr -c Release -r $Runtime --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -o $dist --nologo -v q
if ($LASTEXITCODE) { throw "publish failed" }

$exe = Join-Path $dist "Japr.exe"
"{0}  ({1:N1} MB)" -f $exe, ((Get-Item $exe).Length / 1MB)
