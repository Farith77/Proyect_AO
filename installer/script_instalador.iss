#define MyAppName "Proyecto AO"
#define MyAppVersion "1.0.0"
#define MyServiceName "AOWatchdog"
#define AgentExe "AO.Agent.exe"
#define WatcherExe "WatcherAO.exe"
#define AgentPublishDir "..\publish\AO.Agent"
#define WatcherPublishDir "..\publish\AO.Watcher"

[Setup]
; Mantén este AppId fijo en futuras versiones (o genera uno en Inno Setup: Tools -> Generate GUID)
AppId={{8F3B4D2E-9A1C-4E7B-B5D0-3C6A1F8E2401}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
DefaultDirName={autopf}\ProyectoAO
DefaultGroupName={#MyAppName}
OutputDir=output
OutputBaseFilename=ProyectoAO-Setup-{#MyAppVersion}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
Compression=lzma2/max
SolidCompression=yes
UninstallDisplayIcon={app}\{#AgentExe}

[Files]
; AO.Agent + appsettings.json (sin símbolos de depuración, config local ni BD de pruebas)
Source: "{#AgentPublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,*.db,*.db-wal,*.db-shm,appsettings.Development.json"; Flags: ignoreversion recursesubdirs createallsubdirs

; WatcherAO en la misma carpeta (excluye appsettings*.json para no pisar el de AO.Agent)
Source: "{#WatcherPublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,*.db,*.db-wal,*.db-shm,appsettings*.json"; Flags: ignoreversion recursesubdirs createallsubdirs

[Run]
Filename: "{sys}\sc.exe"; Parameters: "delete ""{#MyServiceName}"""; Flags: runhidden
Filename: "{sys}\sc.exe"; Parameters: "create ""{#MyServiceName}"" binpath= ""\""{app}\{#WatcherExe}\"""" start= delayed-auto DisplayName= ""AO Watchdog"""; Flags: runhidden
Filename: "{sys}\sc.exe"; Parameters: "description ""{#MyServiceName}"" ""Servicio watchdog para mantener activo AO.Agent"""; Flags: runhidden
Filename: "{sys}\sc.exe"; Parameters: "failure ""{#MyServiceName}"" reset= 86400 actions= restart/60000"; Flags: runhidden
Filename: "{sys}\sc.exe"; Parameters: "start ""{#MyServiceName}"""; Flags: runhidden

[UninstallRun]
Filename: "{sys}\sc.exe"; Parameters: "stop ""{#MyServiceName}"""; Flags: runhidden; RunOnceId: "StopAOWatchdog"
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#WatcherExe}"; Flags: runhidden; RunOnceId: "KillAOWatcher"
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AgentExe}"; Flags: runhidden; RunOnceId: "KillAOAgent"
Filename: "{sys}\sc.exe"; Parameters: "delete ""{#MyServiceName}"""; Flags: runhidden; RunOnceId: "DeleteAOWatchdog"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\sc.exe'), 'stop "{#MyServiceName}"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(1500);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#WatcherExe}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AgentExe}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(500);
  Result := '';
end;