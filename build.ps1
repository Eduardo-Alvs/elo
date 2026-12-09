# Gera, para cada arquitetura do Windows, em dist\:
#   Elo-Setup-x64.exe    Elo-Portable-x64.exe    Elo-Importador-x64.exe
#   Elo-Setup-x86.exe    Elo-Portable-x86.exe    Elo-Importador-x86.exe
#   Elo-Setup-arm64.exe  Elo-Portable-arm64.exe  Elo-Importador-arm64.exe
# Os três são o mesmo Elo.exe: o nome do arquivo decide o que abre
# ("Elo-Setup-*" abre o instalador; "Elo-Importador-*" abre o Importador).
# Uso:  powershell -ExecutionPolicy Bypass -File build.ps1 [-Version 1.5.0] [-Arch x64,x86,arm64]
param(
    [string]$Version = "1.6.0",
    [string[]]$Arch = @("x64", "x86", "arm64")
)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$dist = Join-Path $root "dist"
New-Item -ItemType Directory -Force $dist | Out-Null

foreach ($a in $Arch) {
    Write-Host "`n=== Windows $a ===" -ForegroundColor Cyan
    $out = Join-Path $dist $a

    dotnet publish "$root\src\AcessoRemoto\AcessoRemoto.csproj" -c Release -r "win-$a" --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:Version=$Version -o $out
    if ($LASTEXITCODE) { exit $LASTEXITCODE }

    Copy-Item "$out\Elo.exe" "$dist\Elo-Setup-$a.exe" -Force
    Copy-Item "$out\Elo.exe" "$dist\Elo-Portable-$a.exe" -Force
    Copy-Item "$out\Elo.exe" "$dist\Elo-Importador-$a.exe" -Force
}

Write-Host "`nPronto:" -ForegroundColor Green
Get-ChildItem $dist -File | ForEach-Object { "  {0,-34} {1,6:N1} MB" -f $_.Name, ($_.Length / 1MB) }
