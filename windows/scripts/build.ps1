param(
    [string]$Configuration = 'Release',
    [string]$Version = '1.0.0'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$windowsRoot = Split-Path -Parent $PSScriptRoot
$repoRoot = Split-Path -Parent $windowsRoot
$testProject = Join-Path $windowsRoot 'tests\NuXe.Core.Tests\NuXe.Core.Tests.csproj'
$appProject = Join-Path $windowsRoot 'src\NuXe\NuXe.csproj'
$publishDir = Join-Path $windowsRoot 'artifacts\publish'
$artifactsDir = Join-Path $windowsRoot 'artifacts'
$installerScript = Join-Path $windowsRoot 'installer\nuXe.iss'
$iscc = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'

if (!$env:DOTNET_ROOT -and !(Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'The .NET 8 SDK is required. Install it from https://dotnet.microsoft.com/download/dotnet/8.0.'
}

if (!(Test-Path -LiteralPath $iscc)) {
    throw 'Inno Setup 6 is required to build the installer. Install it with: choco install innosetup -y'
}

Write-Host 'Running Core unit tests...'
& dotnet test $testProject -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) { throw 'Core tests failed.' }

Write-Host 'Publishing nuXe (self-contained win-x64)...'
if (Test-Path -LiteralPath $publishDir) {
    Remove-Item -LiteralPath $publishDir -Recurse -Force
}
New-Item -ItemType Directory -Path $publishDir -Force | Out-Null
& dotnet publish $appProject -c $Configuration -r win-x64 --self-contained true `
    -p:WindowsAppSDKSelfContained=true -p:DebugType=None -p:DebugSymbols=false `
    -o $publishDir --nologo
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

$exe = Join-Path $publishDir 'nuXe.exe'
if (!(Test-Path -LiteralPath $exe)) {
    throw "Published output is missing $exe"
}

Write-Host 'Building Inno Setup installer...'
& $iscc "/DAppVersion=$Version" $installerScript
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compilation failed.' }

$setup = Join-Path $artifactsDir "nuXe-Setup-$Version.exe"
if (!(Test-Path -LiteralPath $setup)) {
    throw "Installer was not produced: $setup"
}

$portableZip = Join-Path $artifactsDir "nuXe-Portable-$Version.zip"
if (Test-Path -LiteralPath $portableZip) {
    Remove-Item -LiteralPath $portableZip -Force
}
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $portableZip

Write-Host "Built: $setup"
Write-Host "Built: $portableZip"
