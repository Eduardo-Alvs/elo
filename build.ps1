# Gera dist\AcessoRemoto.exe e dist\AcessoRemoto-Setup.msi
# Uso:  powershell -ExecutionPolicy Bypass -File build.ps1 [-Version 1.0.1]
param([string]$Version = "1.1.0")
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

dotnet publish "$root\src\AcessoRemoto\AcessoRemoto.csproj" -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:Version=$Version -o "$root\dist"
if ($LASTEXITCODE) { exit $LASTEXITCODE }

dotnet build "$root\installer\AcessoRemoto.Installer.wixproj" -c Release -p:ProductVersion=$Version
if ($LASTEXITCODE) { exit $LASTEXITCODE }

Copy-Item "$root\installer\bin\Release\AcessoRemoto-Setup.msi" "$root\dist\AcessoRemoto-Setup.msi" -Force
Write-Host "`nPronto: $root\dist\AcessoRemoto-Setup.msi" -ForegroundColor Green
