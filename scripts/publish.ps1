$ErrorActionPreference = "Stop"

$rootPath = Join-Path $PSScriptRoot ".."
$projectPath = Join-Path $rootPath "PrivacyShield.csproj"
$testProjectPath = Join-Path $rootPath "tests\PrivacyShield.Tests\PrivacyShield.Tests.csproj"
$outputPath = Join-Path $rootPath "publish\win-x64"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET 8 SDK is required to build from source. Download it from https://dotnet.microsoft.com/download/dotnet/8.0"
}

Write-Host "Running automated tests..."
dotnet test $testProjectPath --configuration Release
if ($LASTEXITCODE -ne 0) {
    throw "Automated tests failed with exit code $LASTEXITCODE."
}

Write-Host "Publishing PrivacyShield as a self-contained Windows x64 executable..."
dotnet publish $projectPath `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    --output $outputPath

if ($LASTEXITCODE -ne 0) {
    throw "Publishing failed with exit code $LASTEXITCODE."
}

$exePath = Join-Path $outputPath "PrivacyShield.exe"
if (-not (Test-Path $exePath)) {
    throw "Expected output executable was not created at $exePath"
}

Write-Host ""
Write-Host "Publish completed:"
Write-Host $exePath
