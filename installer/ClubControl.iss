; CTime setup: one installer, the admin picks "Server" (admin PC) or "Client" (gaming PC).
; Build it with installer\build-installer.ps1 (publishes both apps first), or by hand with
;   ISCC.exe /DAppVersion=1.0.0 installer\ClubControl.iss
; Both apps are published self-contained, so nothing else (.NET) has to be installed on the PC.

; The name people see. The program was called ClubControl before: its folders, .exe files, startup task and firewall rules still are, because
; PCs that already have it look for them under that name.
#define AppName "CTime"
#define FolderName "ClubControl"
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef ServerDir
  #define ServerDir "..\publish\server"
#endif
#ifndef ClientDir
  #define ClientDir "..\publish\client"
#endif

[Setup]
AppId={{7D0C6A52-3B1E-4F8A-9C4D-5E2B8A1F6C93}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
VersionInfoVersion={#AppVersion}
VersionInfoDescription={#AppName} Setup
; The server's default is C:\ClubControl and the client's is Program Files; which one is not known
; until the type is chosen, so the folder is asked on our own page after it (see DirPage below).
DefaultDirName={code:DefaultAppDir}
DisableDirPage=yes
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Not the Start menu folder of an older setup, which has the old name.
UsePreviousGroup=no
OutputDir=..\dist
OutputBaseFilename=CTime-Setup
SetupIconFile=..\assets\ClubControl.ico
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\Server\ClubControl.Server.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; The server opens firewall ports and the client registers a high-privilege startup task: both need admin.
PrivilegesRequired=admin
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
MinVersion=10.0
CloseApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[CustomMessages]
english.TypeServer=Server - the admin PC (admin panel, billing, reports)
english.TypeClient=Client - a gaming PC (lock screen and timer)
english.CompServer=CTime Server
english.CompClient=CTime Client
english.Desktop=Create a &desktop shortcut
english.LaunchServer=Start CTime Server now
english.DirTitle=Install folder
english.DirDescription=Where should CTime be installed?
english.DirLabel=The server needs a folder your Windows user can change (C:\ClubControl), so that "Update server" in the admin panel can replace it. A gaming PC client belongs in Program Files, where only an administrator can change it.
english.DirEmpty=Please choose a folder.
english.KioskTitle=Windows account of this gaming PC
english.KioskDescription=The client starts automatically when this account logs on.
english.KioskLabel=Account that logs on automatically (see "Configure Windows auto-logon" in the README):
english.KioskEmpty=Please enter the Windows account name.
english.NameTitle=Name of this gaming PC
english.NameDescription=The admin panel shows this name until the PC is given a number.
english.NameLabel=Short name, for example no23 (leave empty to keep the current name, or the Windows computer name if there is none):
english.NameTooLong=The name is too long (at most %1 characters).
english.NameQuote=The name must not contain a double quote (").
english.GameScreenLeft=The normal Windows desktop could not be restored for every account on this PC. Before you restart, remove the value "Shell" under HKEY_CURRENT_USER\Software\Microsoft\Windows NT\CurrentVersion\Winlogon in the players' account.
english.TaskFailed=The client could not be set to start automatically (error %1). Create the task by hand with scripts\install-client.ps1.
russian.TypeServer=Сервер - компьютер администратора (панель, оплата, отчёты)
russian.TypeClient=Клиент - игровой компьютер (экран блокировки и таймер)
russian.CompServer=CTime Сервер
russian.CompClient=CTime Клиент
russian.Desktop=Создать ярлык на &рабочем столе
russian.LaunchServer=Запустить CTime Сервер
russian.DirTitle=Папка установки
russian.DirDescription=Куда установить CTime?
russian.DirLabel=Серверу нужна папка, которую может изменять ваш пользователь Windows (C:\ClubControl), чтобы «Обновить сервер» в панели администратора мог заменить его. Клиент игрового ПК лучше держать в Program Files, где его может менять только администратор.
russian.DirEmpty=Выберите папку.
russian.KioskTitle=Учётная запись Windows этого игрового компьютера
russian.KioskDescription=Клиент запускается автоматически, когда эта учётная запись входит в систему.
russian.KioskLabel=Учётная запись с автоматическим входом (см. «Настройка автовхода Windows» в README):
russian.KioskEmpty=Введите имя учётной записи Windows.
russian.NameTitle=Имя этого игрового компьютера
russian.NameDescription=Панель администратора показывает это имя, пока компьютеру не присвоен номер.
russian.NameLabel=Короткое имя, например no23 (оставьте пустым, чтобы сохранить текущее имя или, если его нет, имя компьютера в Windows):
russian.NameTooLong=Имя слишком длинное (не более %1 символов).
russian.NameQuote=Имя не должно содержать двойную кавычку (").
russian.GameScreenLeft=Не удалось вернуть обычный рабочий стол Windows для всех учётных записей этого ПК. До перезагрузки удалите параметр «Shell» в HKEY_CURRENT_USER\Software\Microsoft\Windows NT\CurrentVersion\Winlogon в учётной записи игроков.
russian.TaskFailed=Не удалось настроить автозапуск клиента (ошибка %1). Создайте задачу вручную: scripts\install-client.ps1.

[Types]
Name: "server"; Description: "{cm:TypeServer}"
Name: "client"; Description: "{cm:TypeClient}"

[Components]
Name: "server"; Description: "{cm:CompServer}"; Types: server; Flags: fixed
Name: "client"; Description: "{cm:CompClient}"; Types: client; Flags: fixed

[Tasks]
Name: "desktopicon"; Description: "{cm:Desktop}"; Components: server

[Dirs]
; The server replaces its own files ("Update server") running as the normal Windows user, so its folder must
; allow that. The client is deliberately NOT given this: it starts at logon with administrator rights, and a
; folder that any user can write to would let anyone swap its exe for their own program.
Name: "{app}\Server"; Permissions: users-modify; Components: server

[Files]
Source: "{#ServerDir}\*"; DestDir: "{app}\Server"; Components: server; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#ClientDir}\*"; DestDir: "{app}\Client"; Components: client; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; Shortcuts from before the new name; [Icons] below makes them again.
Type: files; Name: "{autoprograms}\ClubControl\ClubControl Server.lnk"
Type: files; Name: "{autoprograms}\ClubControl\Uninstall ClubControl.lnk"
Type: dirifempty; Name: "{autoprograms}\ClubControl"
Type: files; Name: "{autodesktop}\ClubControl Server.lnk"; Tasks: desktopicon

[Icons]
Name: "{group}\CTime Server"; Filename: "{app}\Server\ClubControl.Server.exe"; Components: server
Name: "{group}\Uninstall CTime"; Filename: "{uninstallexe}"
Name: "{autodesktop}\CTime Server"; Filename: "{app}\Server\ClubControl.Server.exe"; Tasks: desktopicon; Components: server

[Run]
; Started as the user who ran setup (not the elevated process), so the server's own "start at logon" entry lands in the right profile.
Filename: "{app}\Server\ClubControl.Server.exe"; Description: "{cm:LaunchServer}"; Flags: nowait postinstall skipifsilent runasoriginaluser; Components: server

[UninstallDelete]
; Only there when the PC lost power while Visual C++ or DirectX was being installed
Type: filesandordirs; Name: "{app}\Client\HelperSetup"

[Code]
const
  ClientTaskName = 'ClubControl Client';
  TcpRuleName = 'ClubControl Server (TCP 5050)';
  UdpRuleName = 'ClubControl Discovery (UDP 5051)';
  // Not made by setup: the client adds it itself before it sends games to another PC (NetworkConstants.GamesFirewallRule).
  GamesRuleName = 'CTime games (TCP 5052)';
  MaxClientNameLength = 32; // same as ClientName.MaxLength in ClubControl.Shared

var
  KioskPage: TInputQueryWizardPage;
  NamePage: TInputQueryWizardPage;
  DirPage: TInputDirWizardPage;
  ProposedDir: String; // what the folder box was last filled with, to tell if the admin typed their own
  AppsWereStopped: Boolean;

// Where an earlier setup of this program put it ('' if it was never installed).
function PreviousInstallDir: String;
begin
  if not RegQueryStringValue(HKLM, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{7D0C6A52-3B1E-4F8A-9C4D-5E2B8A1F6C93}_is1',
    'Inno Setup: App Path', Result) then
    Result := '';
end;

// Server: C:\ClubControl, a folder the normal Windows user can write to (needed by "Update server").
// Client: Program Files, where only an administrator can change it. An existing install stays where it is.
function FolderForType(IsServer: Boolean): String;
begin
  if PreviousInstallDir <> '' then
    Result := PreviousInstallDir
  else if IsServer then
    Result := ExpandConstant('{sd}\{#FolderName}')
  else
    Result := ExpandConstant('{autopf}\{#FolderName}');
end;

// DefaultDirName: used as it is when setup runs silently (/TYPE=server picks the server's folder), and as
// the starting value of the folder page.
function DefaultAppDir(Param: String): String;
begin
  Result := FolderForType(CompareText(ExpandConstant('{param:TYPE|}'), 'server') = 0);
end;

function RunHidden(const FileName, Params: String): Integer;
var
  ResultCode: Integer;
begin
  if Exec(FileName, Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Result := ResultCode
  else
    Result := -1;
end;

procedure InitializeWizard;
begin
  KioskPage := CreateInputQueryPage(wpSelectComponents, CustomMessage('KioskTitle'),
    CustomMessage('KioskDescription'), CustomMessage('KioskLabel'));
  KioskPage.Add('', False);
  // /KioskUser=name pre-fills (and with /VERYSILENT supplies) the account, for unattended installs.
  KioskPage.Values[0] := ExpandConstant('{param:KioskUser|}');
  if KioskPage.Values[0] = '' then
    KioskPage.Values[0] := GetUserNameString;

  // The name the admin panel shows for this PC before it has a number. Asked right after the account.
  // /PcName=no23 supplies it for unattended installs. Left empty, an existing name file is kept.
  NamePage := CreateInputQueryPage(KioskPage.ID, CustomMessage('NameTitle'),
    CustomMessage('NameDescription'), CustomMessage('NameLabel'));
  NamePage.Add('', False);
  NamePage.Values[0] := ExpandConstant('{param:PcName|}');

  // Created after the kiosk page so that it comes right after the type page and before it.
  DirPage := CreateInputDirPage(wpSelectComponents, CustomMessage('DirTitle'), CustomMessage('DirDescription'),
    CustomMessage('DirLabel'), False, '');
  DirPage.Add('');
end;

procedure CurPageChanged(CurPageID: Integer);
var
  Proposal: String;
begin
  if CurPageID = DirPage.ID then
  begin
    // Fill in the folder that fits the chosen type, unless the admin already typed a different one.
    Proposal := FolderForType(WizardIsComponentSelected('server'));
    if (DirPage.Values[0] = '') or (DirPage.Values[0] = ProposedDir) then
      DirPage.Values[0] := Proposal;
    ProposedDir := Proposal;
  end;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := ((PageID = KioskPage.ID) or (PageID = NamePage.ID)) and not WizardIsComponentSelected('client');
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = DirPage.ID) then
  begin
    if Trim(DirPage.Values[0]) = '' then
    begin
      MsgBox(CustomMessage('DirEmpty'), mbError, MB_OK);
      Result := False;
    end
    else
      // {app} is read from the (hidden) standard folder box.
      WizardForm.DirEdit.Text := Trim(DirPage.Values[0]);
  end;
  if (CurPageID = KioskPage.ID) and (Trim(KioskPage.Values[0]) = '') then
  begin
    MsgBox(CustomMessage('KioskEmpty'), mbError, MB_OK);
    Result := False;
  end;
  if CurPageID = NamePage.ID then
  begin
    if Length(Trim(NamePage.Values[0])) > MaxClientNameLength then
    begin
      MsgBox(FmtMessage(CustomMessage('NameTooLong'), [IntToStr(MaxClientNameLength)]), mbError, MB_OK);
      Result := False;
    end
    else if Pos('"', NamePage.Values[0]) > 0 then
    begin
      MsgBox(CustomMessage('NameQuote'), mbError, MB_OK);
      Result := False;
    end;
  end;
end;

procedure StopRunningApps;
var
  Dir: String;
begin
  // Switched off, not only ended: it starts the client every minute, and in the middle of the installation that would be the old one
  // again - with its files in use and its lock screen over this setup. DeinitializeSetup switches it on again.
  RunHidden(ExpandConstant('{sys}\schtasks.exe'), '/Change /TN "' + ClientTaskName + '" /DISABLE');
  RunHidden(ExpandConstant('{sys}\schtasks.exe'), '/End /TN "' + ClientTaskName + '"');

  // Only processes running from the install folder - never a copy started from somewhere else.
  Dir := ExpandConstant('{app}');
  StringChangeEx(Dir, '''', '''''', True);
  RunHidden(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -Command "Get-Process -Name ''ClubControl.Client'',''ClubControl.Shell'',''ClubControl.Server'' -ErrorAction SilentlyContinue | ' +
    'Where-Object { $_.Path -like ''' + Dir + '\*'' } | Stop-Process -Force"');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  // An update must be able to overwrite the running programs.
  AppsWereStopped := True;
  StopRunningApps;
  Result := '';
end;

// Always called at the end, also when the setup was cancelled or failed.
procedure DeinitializeSetup;
begin
  if AppsWereStopped then
    RunHidden(ExpandConstant('{sys}\schtasks.exe'), '/Change /TN "' + ClientTaskName + '" /ENABLE');
end;

procedure AddFirewallRules;
var
  Netsh: String;
begin
  // Inbound allow on the Private profile only - never touches the firewall switch or any other rule.
  Netsh := ExpandConstant('{sys}\netsh.exe');
  RunHidden(Netsh, 'advfirewall firewall delete rule name="' + TcpRuleName + '"');
  RunHidden(Netsh, 'advfirewall firewall delete rule name="' + UdpRuleName + '"');
  RunHidden(Netsh, 'advfirewall firewall add rule name="' + TcpRuleName + '" dir=in action=allow protocol=TCP localport=5050 profile=private');
  RunHidden(Netsh, 'advfirewall firewall add rule name="' + UdpRuleName + '" dir=in action=allow protocol=UDP localport=5051 profile=private');
end;

procedure CreateClientTask;
var
  User, Exe, Script: String;
  Code: Integer;
begin
  // Same task as scripts\install-client.ps1: starts at logon for the kiosk account with the highest
  // privileges, restarts itself if it ever exits, has no 72-hour limit, and also re-checks every
  // 1 minute regardless of why the client isn't running - Task Scheduler's own restart-on-failure
  // does NOT fire if someone manually ends the process (Task Manager "End Task" counts as a
  // deliberate stop, not a failure). The client's single-instance mutex makes the 1-minute recheck
  // a harmless no-op if it's already running.
  User := Trim(KioskPage.Values[0]);
  StringChangeEx(User, '''', '''''', True);
  Exe := ExpandConstant('{app}\Client\ClubControl.Client.exe');
  StringChangeEx(Exe, '''', '''''', True);

  Script := '$a = New-ScheduledTaskAction -Execute ''' + Exe + '''; ' +
    '$t = New-ScheduledTaskTrigger -AtLogOn -User ''' + User + '''; ' +
    '$r = New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 1) ' +
    '-RepetitionDuration (New-TimeSpan -Days 3650); $t.Repetition = $r.Repetition; ' +
    '$p = New-ScheduledTaskPrincipal -UserId ''' + User + ''' -RunLevel Highest -LogonType Interactive; ' +
    '$s = New-ScheduledTaskSettingsSet -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) ' +
    '-ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable; ' +
    'Register-ScheduledTask -TaskName ''' + ClientTaskName + ''' -Action $a -Trigger $t -Principal $p -Settings $s -Force | Out-Null';

  Code := RunHidden(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -Command "' + Script + '"');
  if Code <> 0 then
    MsgBox(FmtMessage(CustomMessage('TaskFailed'), [IntToStr(Code)]), mbError, MB_OK)
  else if ExpandConstant('{param:NoStart|0}') <> '1' then
    // Starts it right away if that account is logged on; otherwise it starts at its next logon.
    RunHidden(ExpandConstant('{sys}\schtasks.exe'), '/Run /TN "' + ClientTaskName + '"');
end;

// Saves the name the admin typed where the client reads it (%ProgramData%\ClubControl\client-name.txt, UTF-8, so
// Cyrillic / Uzbek names survive). Done with PowerShell because Inno's own SaveStringToFile writes ANSI. An empty name
// changes nothing: a fresh PC reports its Windows computer name, an updated PC keeps the name it already has.
procedure SaveClientName;
var
  Name, Script: String;
begin
  Name := Trim(NamePage.Values[0]);
  StringChangeEx(Name, '"', '', True); // it sits inside a double-quoted command line
  if Name = '' then
    Exit;
  StringChangeEx(Name, '''', '''''', True);

  Script := '$d = Join-Path $env:ProgramData ''ClubControl''; ' +
    'New-Item -ItemType Directory -Force -Path $d | Out-Null; ' +
    '[IO.File]::WriteAllText((Join-Path $d ''client-name.txt''), ''' + Name + ''', (New-Object Text.UTF8Encoding $false))';

  RunHidden(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -Command "' + Script + '"');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    if WizardIsComponentSelected('server') then
      AddFirewallRules;
    if WizardIsComponentSelected('client') then
    begin
      SaveClientName; // before the task starts the client, so its very first heartbeat already carries the name
      CreateClientTask;
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    // Stops the programs and removes what setup added. %ProgramData%\ClubControl (the database,
    // backups, logs) is deliberately left alone.
    StopRunningApps;
    if FileExists(ExpandConstant('{app}\Client\ClubControl.Client.exe')) then
    begin
      RunHidden(ExpandConstant('{sys}\schtasks.exe'), '/Delete /TN "' + ClientTaskName + '" /F');
      // Before any file is deleted: an account that still starts ClubControl.Shell.exe instead of explorer.exe would get a black
      // screen at its next logon.
      if FileExists(ExpandConstant('{app}\Client\remove-game-screen.ps1')) then
        if RunHidden(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
          '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\Client\remove-game-screen.ps1') + '"') <> 0 then
          if not UninstallSilent then
            MsgBox(CustomMessage('GameScreenLeft'), mbError, MB_OK);
      RunHidden(ExpandConstant('{sys}\netsh.exe'), 'advfirewall firewall delete rule name="' + GamesRuleName + '"');
    end;
    // The other two firewall rules belong to the server install only.
    if FileExists(ExpandConstant('{app}\Server\ClubControl.Server.exe')) then
    begin
      RunHidden(ExpandConstant('{sys}\netsh.exe'), 'advfirewall firewall delete rule name="' + TcpRuleName + '"');
      RunHidden(ExpandConstant('{sys}\netsh.exe'), 'advfirewall firewall delete rule name="' + UdpRuleName + '"');
    end;
  end;
end;
