; Instalador de Selva Térmica (Inno Setup 6).
; Lo compila scripts/publish.ps1 después de publicar en dist\SelvaTermica:
;   ISCC.exe /DAppVersion=0.2.0 installer\SelvaTermica.iss
; Pide permisos de administrador con la ventana normal de Windows (UAC), copia los archivos,
; registra el servicio, crea los accesos directos y deja un desinstalador en "Aplicaciones".

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#define ServiceName "SelvaTermica"
#define ServiceExe "service\SelvaTermica.Service.exe"
#define AppExe "app\SelvaTermica.exe"

[Setup]
AppId={{8C0F7D0E-5B7A-4E0B-9F52-3A1C2D9E6B11}
AppName=Selva Térmica
AppVersion={#AppVersion}
AppVerName=Selva Térmica {#AppVersion}
AppPublisher=FirePrometheus
AppPublisherURL=https://github.com/FirePrometheus/selva-termica
DefaultDirName={autopf}\SelvaTermica
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\dist
OutputBaseFilename=SelvaTermica-Setup-{#AppVersion}
SetupIconFile=..\src\Selva.App\Assets\selva.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName=Selva Térmica
LicenseFile=..\LICENSE
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "startup"; Description: "Abrir Selva Térmica al iniciar sesión"; Flags: unchecked
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "..\dist\SelvaTermica\service\*"; DestDir: "{app}\service"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\dist\SelvaTermica\app\*"; DestDir: "{app}\app"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\README.md"; DestDir: "{app}"; DestName: "LEEME.md"; Flags: ignoreversion

[Dirs]
; Inventario del equipo que escribe el servicio en el primer arranque.
Name: "{app}\datos"

[Icons]
Name: "{autoprograms}\Selva Térmica"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\Selva Térmica"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon
Name: "{commonstartup}\Selva Térmica"; Filename: "{app}\{#AppExe}"; Tasks: startup

[Run]
Filename: "{app}\{#AppExe}"; Description: "Abrir Selva Térmica"; Flags: postinstall nowait skipifsilent runasoriginaluser

[UninstallDelete]
Type: filesandordirs; Name: "{app}\datos"
Type: files; Name: "{app}\install.ps1"
Type: files; Name: "{app}\uninstall.ps1"

[Code]
function Run(const Exe, Params: String): Integer;
var
  Code: Integer;
begin
  if not Exec(Exe, Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  Result := Code;
end;

function ServiceExists(): Boolean;
begin
  Result := RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\{#ServiceName}');
end;

{ net stop waits until the service has stopped; stopping it hands the fans back to the BIOS. }
procedure StopService();
begin
  if ServiceExists() then
    Run(ExpandConstant('{sys}\net.exe'), 'stop {#ServiceName}');
end;

function InitializeSetup(): Boolean;
var
  ErrorCode: Integer;
begin
  Result := True;
  if not RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\PawnIO') then
  begin
    if MsgBox('PawnIO no está instalado.' + #13#10#13#10 +
              'Es el driver firmado con el que se lee la temperatura de la CPU y se controlan los ventiladores de la placa. ' +
              'Sin él, Selva Térmica sólo ve la GPU y los discos.' + #13#10#13#10 +
              '¿Abrir pawnio.eu para descargarlo? La instalación de Selva Térmica continúa igual; ' +
              'cuando instales PawnIO, reinicia el PC o el servicio «Selva Térmica».',
              mbConfirmation, MB_YESNO) = IDYES then
      ShellExecAsOriginalUser('open', 'https://pawnio.eu', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopService();
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Exe, Bin: String;
begin
  if CurStep = ssPostInstall then
  begin
    Exe := ExpandConstant('{sys}\sc.exe');
    Bin := '"\"' + ExpandConstant('{app}\{#ServiceExe}') + '\""';
    if ServiceExists() then
      Run(Exe, 'config {#ServiceName} binPath= ' + Bin + ' start= auto')
    else
      Run(Exe, 'create {#ServiceName} binPath= ' + Bin + ' start= auto DisplayName= "Selva Térmica"');
    Run(Exe, 'description {#ServiceName} "Lee sensores y controla los ventiladores. Devuelve los ventiladores a la BIOS al detenerse."');
    { Reinicio automático si falla: 5 s, 5 s, 30 s. }
    Run(Exe, 'failure {#ServiceName} reset= 86400 actions= restart/5000/restart/5000/restart/30000');
    if Run(ExpandConstant('{sys}\net.exe'), 'start {#ServiceName}') <> 0 then
      MsgBox('El servicio «Selva Térmica» no arrancó. Revisa el Visor de eventos (Registros de Windows > Aplicación) ' +
             'o ejecuta "' + ExpandConstant('{app}\{#ServiceExe}') + '" desde una consola de administrador para ver el error.',
             mbError, MB_OK);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    StopService();
    Run(ExpandConstant('{sys}\sc.exe'), 'delete {#ServiceName}');
  end;
end;
