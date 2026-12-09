# Gera o Elo para Linux em dist\: Elo-Linux-<arch>.AppImage, .deb e .tar.gz, e o
# Importador em Elo-Importador-Linux-<arch>.AppImage (x64 e ARM64).
# Compila no Windows e empacota no WSL (precisa de uma distro com dpkg-deb e curl).
# Uso:  powershell -ExecutionPolicy Bypass -File build-linux.ps1 [-Version 1.4.0] [-Arch x64,arm64]
param(
    [string]$Version = "1.5.0",
    [string[]]$Arch = @("x64", "arm64")
)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

foreach ($a in $Arch) {
    Write-Host "`n=== Compilando Linux $a ===" -ForegroundColor Cyan
    dotnet publish "$root\src\Elo.Linux\Elo.Linux.csproj" -c Release -r "linux-$a" --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:Version=$Version -o "$root\dist\linux-$a"
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}

Write-Host "`n=== Empacotando no WSL ===" -ForegroundColor Cyan
$wslRoot = (wsl -e wslpath -a ($root -replace '\\', '/')).Trim()
wsl -e sh "$wslRoot/packaging/linux/package.sh" $Version @Arch
if ($LASTEXITCODE) { exit $LASTEXITCODE }
