# Builds the Windows x64 package: dist\SelvaTermica-win-x64.zip
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$out = 'dist\SelvaTermica'
if (Test-Path dist) { Remove-Item dist -Recurse -Force }
New-Item -ItemType Directory $out | Out-Null
$common = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-p:DebugType=none')
dotnet publish src\Selva.Service @common -o "$out\service"
dotnet publish src\Selva.App @common -o "$out\app"
Copy-Item scripts\install.ps1, scripts\uninstall.ps1 $out
Copy-Item README.md "$out\LEEME.md"
Compress-Archive -Path $out -DestinationPath dist\SelvaTermica-win-x64.zip
Write-Host 'dist\SelvaTermica-win-x64.zip'

# Instalador .exe (Inno Setup 6). En GitHub Actions se instala con choco si falta.
$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$iscc = @(
    (Get-Command iscc -ErrorAction SilentlyContinue).Source,
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if ($iscc) {
    & $iscc "/DAppVersion=$version" installer\SelvaTermica.iss
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup falló ($LASTEXITCODE)" }
    Write-Host "dist\SelvaTermica-Setup-$version.exe"
} else {
    Write-Warning 'Inno Setup 6 no está instalado: se omitió el instalador .exe (https://jrsoftware.org/isdl.php).'
}
