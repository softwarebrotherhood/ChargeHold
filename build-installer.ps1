<#
.SYNOPSIS
    Builds the standalone self-contained release and packages a Windows Setup installer (.exe).
.DESCRIPTION
    1. Publishes ChargeHold in Release mode (win-x64 self-contained).
    2. Compiles a Windows Setup Installer (.exe) using Inno Setup.
    3. Outputs both the Setup Installer and Portable single-file binary into /dist.
#>

[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $scriptDir

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host "  ChargeHold - Windows Installer Builder  " -ForegroundColor Cyan
Write-Host "==========================================" -ForegroundColor Cyan

$distDir = Join-Path $scriptDir "dist"
$publishDir = Join-Path $distDir "publish"
$installerDir = Join-Path $distDir "installer"
$portableDir = Join-Path $distDir "portable"

# Clean previous output
if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }
New-Item -ItemType Directory -Force -Path $installerDir | Out-Null
New-Item -ItemType Directory -Force -Path $portableDir | Out-Null
Get-ChildItem -Path $installerDir -Filter "ChargeHold-Setup-*.exe" -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
Get-ChildItem -Path $portableDir -Filter "ChargeHold*.exe" -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue

# Resolve app version from ChargeHold.UI.csproj
$projectPath = Join-Path $scriptDir "src\ChargeHold.UI\ChargeHold.UI.csproj"
$csprojText = Get-Content $projectPath -Raw
$appVersion = if ($csprojText -match '<InformationalVersion>([^<]+)</InformationalVersion>') { $Matches[1].Trim() } else { "1.6.0" }

# 1. Publish Self-Contained .NET 9 Single-File Application
Write-Host "`n[1/3] Publishing Release v$appVersion (win-x64, self-contained)..." -ForegroundColor Yellow

dotnet publish $projectPath `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $publishDir

if ($LASTEXITCODE -ne 0) {
    Write-Error "dotnet publish failed!"
    exit 1
}

# Copy portable binary with clear Portable naming
$portableExe = Join-Path $portableDir "ChargeHold-Portable-v$appVersion.exe"
try {
    Copy-Item (Join-Path $publishDir "ChargeHold.UI.exe") -Destination $portableExe -Force
    Write-Host "  -> Portable executable created: $portableExe" -ForegroundColor Green
} catch {
    Write-Warning "Could not copy portable exe (file in use by running process): $($_.Exception.Message)"
}

# 2. Locate Inno Setup Compiler
Write-Host "`n[2/3] Locating Inno Setup Compiler (ISCC.exe)..." -ForegroundColor Yellow
$isccCandidates = @(
    (Get-Command iscc.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe"),
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) }

$isccPath = $isccCandidates | Select-Object -First 1

if (-not $isccPath) {
    Write-Warning "Inno Setup (ISCC.exe) was not found in standard paths."
    Write-Warning "You can install it with: winget install JRSoftware.InnoSetup"
    Write-Host "`nPortable executable is ready at: $portableExe" -ForegroundColor Cyan
    exit 0
}

Write-Host "  -> Found ISCC at: $isccPath" -ForegroundColor Green

# 3. Compile Setup Installer
Write-Host "`n[3/3] Compiling Setup Installer (.exe)..." -ForegroundColor Yellow
$issScript = Join-Path $scriptDir "installer\ChargeHold.iss"

& $isccPath $issScript

if ($LASTEXITCODE -ne 0) {
    Write-Error "Inno Setup compilation failed!"
    exit 1
}

$setupFiles = Get-ChildItem -Path $installerDir -Filter "ChargeHold-Setup-*.exe"
if ($setupFiles) {
    Write-Host "`n==========================================" -ForegroundColor Green
    Write-Host "  SUCCESS: Installer Generated!" -ForegroundColor Green
    Write-Host "==========================================" -ForegroundColor Green
    foreach ($f in $setupFiles) {
        $sizeMb = [math]::Round($f.Length / 1MB, 2)
        Write-Host "  Installer EXE : $($f.FullName) ($sizeMb MB)" -ForegroundColor White
    }
    Write-Host "  Portable EXE  : $portableExe" -ForegroundColor White
}
