; Установщик Discord Unblock (Inno Setup 6)
#define AppName "Discord + YouTube Unblock"
#define AppVer "1.0.2"
#define AppExe "DiscordUnblock.exe"

[Setup]
AppId={{8F3C2A51-6D2E-4B7A-9C11-3E5D7A2B9F40}
AppName={#AppName}
AppVersion={#AppVer}
AppPublisher=DiscordUnblock
DefaultDirName={autopf}\DiscordUnblock
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\out
OutputBaseFilename=DiscordUnblock-Setup-{#AppVer}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExe}
CloseApplications=no

[Languages]
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "Ярлык на рабочем столе"; GroupDescription: "Дополнительно:"
#ifexist "..\third_party\amneziawg.msi"
Name: "installawg"; Description: "Установить AmneziaWG (нужен только для режима VPN)"; GroupDescription: "Дополнительно:"; Flags: unchecked
#endif

[Files]
Source: "..\publish\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\profile.default.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\engine\*"; DestDir: "{app}\engine"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\README-friend.txt"; DestDir: "{app}"; DestName: "Инструкция.txt"; Flags: ignoreversion isreadme
#ifexist "..\third_party\amneziawg.msi"
Source: "..\third_party\amneziawg.msi"; DestDir: "{tmp}"; Flags: deleteafterinstall; Tasks: installawg
#endif

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
#ifexist "..\third_party\amneziawg.msi"
Filename: "msiexec.exe"; Parameters: "/i ""{tmp}\amneziawg.msi"" /qn /norestart"; StatusMsg: "Установка AmneziaWG…"; Tasks: installawg; Flags: waituntilterminated
#endif
; вернуть прежний режим после обновления
Filename: "{app}\{#AppExe}"; Parameters: "--restore"; StatusMsg: "Восстановление настроек…"; Flags: runhidden waituntilterminated
Filename: "{app}\{#AppExe}"; Description: "Запустить {#AppName}"; Flags: postinstall nowait skipifsilent shellexec

[UninstallRun]
Filename: "{app}\{#AppExe}"; Parameters: "--uninstall"; Flags: runhidden waituntilterminated; RunOnceId: "DUStop"

[UninstallDelete]
Type: filesandordirs; Name: "{commonappdata}\DiscordUnblock"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Exe: String;
  Code: Integer;
begin
  Result := '';
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/f /im {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Exe := AddBackslash(WizardDirValue) + '{#AppExe}';
  if FileExists(Exe) then
    { остановить службу winws, чтобы файлы можно было перезаписать; state.json сохраняется }
    Exec(Exe, '--stop-for-update', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

