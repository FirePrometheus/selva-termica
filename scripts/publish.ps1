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
