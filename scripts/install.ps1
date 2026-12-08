<#
  Instala Selva Térmica: copia los archivos a Program Files, registra el servicio
  (LocalSystem, inicio automático, reinicio si falla) y crea el acceso directo de la app.
  Ejecutar en PowerShell como administrador, desde la carpeta descomprimida:
      powershell -ExecutionPolicy Bypass -File .\install.ps1
  Opciones: -StartWithWindows  abre la app (minimizable) al iniciar sesión.
#>
param([switch]$StartWithWindows)
$ErrorActionPreference = 'Stop'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Error 'Ejecuta este script como administrador.'
}

$src = $PSScriptRoot
$dest = Join-Path $env:ProgramFiles 'SelvaTermica'
$svcName = 'SelvaTermica'

# PawnIO: driver firmado que LibreHardwareMonitor usa para leer la CPU y los cabezales de la placa.
$pawn = Get-Service -Name 'PawnIO' -ErrorAction SilentlyContinue
if (-not $pawn) {
    Write-Warning 'PawnIO no está instalado. Sin él no hay temperatura de CPU ni control de los ventiladores de la placa.'
    Write-Warning 'Descárgalo desde https://pawnio.eu , instálalo y vuelve a ejecutar este script (o reinicia el servicio).'
}

$existing = Get-Service -Name $svcName -ErrorAction SilentlyContinue
if ($existing) {
    Write-Host 'Deteniendo el servicio existente…'
    Stop-Service $svcName -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
}
Get-Process -Name 'SelvaTermica' -ErrorAction SilentlyContinue | Stop-Process -Force

New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item (Join-Path $src 'service') $dest -Recurse -Force
Copy-Item (Join-Path $src 'app') $dest -Recurse -Force
Copy-Item (Join-Path $src 'uninstall.ps1') $dest -Force

$exe = Join-Path $dest 'service\SelvaTermica.Service.exe'
if (-not $existing) {
    New-Service -Name $svcName -BinaryPathName "`"$exe`"" -DisplayName 'Selva Térmica' `
        -Description 'Lee sensores y controla los ventiladores. Devuelve los ventiladores a la BIOS al detenerse.' `
        -StartupType Automatic | Out-Null
}
# Reinicio automático: 5 s, 5 s, 30 s.
sc.exe failure $svcName reset= 86400 actions= restart/5000/restart/5000/restart/30000 | Out-Null
Start-Service $svcName

$appExe = Join-Path $dest 'app\SelvaTermica.exe'
$shell = New-Object -ComObject WScript.Shell
$lnk = $shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'Selva Térmica.lnk'))
$lnk.TargetPath = $appExe; $lnk.WorkingDirectory = Split-Path $appExe; $lnk.Save()

if ($StartWithWindows) {
    Set-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'SelvaTermica' -Value "`"$appExe`""
}

Write-Host ''
Write-Host "Instalado en $dest. El servicio está en marcha; abre 'Selva Térmica' desde el menú Inicio."
Write-Host 'Configuración del servicio: C:\ProgramData\SelvaTermica\config.json'
