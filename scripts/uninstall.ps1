<#  Desinstala Selva Térmica. El servicio devuelve los ventiladores a la BIOS al detenerse.
    Ejecutar como administrador. -KeepConfig conserva C:\ProgramData\SelvaTermica. #>
param([switch]$KeepConfig)
$ErrorActionPreference = 'Stop'
$svcName = 'SelvaTermica'
if (Get-Service -Name $svcName -ErrorAction SilentlyContinue) {
    Stop-Service $svcName -Force -ErrorAction SilentlyContinue
    sc.exe delete $svcName | Out-Null
}
Get-Process -Name 'SelvaTermica' -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'SelvaTermica' -ErrorAction SilentlyContinue
Remove-Item (Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'Selva Térmica.lnk') -ErrorAction SilentlyContinue
$dest = Join-Path $env:ProgramFiles 'SelvaTermica'
if ($PSScriptRoot -like "$dest*") { Set-Location $env:TEMP }
Remove-Item $dest -Recurse -Force -ErrorAction SilentlyContinue
if (-not $KeepConfig) { Remove-Item (Join-Path $env:ProgramData 'SelvaTermica') -Recurse -Force -ErrorAction SilentlyContinue }
Write-Host 'Selva Térmica desinstalado.'
