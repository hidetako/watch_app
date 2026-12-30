; 時計ガジェット インストーラー (Inno Setup 6)
; ISCC installer\WatchApp.iss  (先に build.bat を実行)
#define AppVer GetVersionNumbersString("..\bin\WatchApp.exe")
#define AppVer Copy(AppVer, 1, RPos(".", AppVer) - 1)

[Setup]
AppId={{A4E0B7C2-93D5-4F1E-8B6A-2C7D51F0E9A3}
AppName=時計ガジェット
AppVersion={#AppVer}
AppPublisher=医療法人慈善会
AppCopyright=© 2026 医療法人慈善会
AppPublisherURL=https://github.com/hidetako/watch_app
VersionInfoVersion={#AppVer}
VersionInfoCompany=医療法人慈善会
VersionInfoDescription=時計ガジェット インストーラー
; 利用者ごとに入れるため、管理者権限はいらない(自動更新でも確認画面が出ない)
PrivilegesRequired=lowest
DefaultDirName={autopf}\WatchApp
DisableDirPage=yes
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
CloseApplications=force
RestartApplications=no
SetupIconFile=..\src\app.ico
UninstallDisplayIcon={app}\WatchApp.exe
OutputDir=..\dist
OutputBaseFilename=WatchApp-Setup-{#AppVer}
WizardStyle=modern
; 発行元の電子署名。GitHub Actions が署名の道具を渡したときだけ、インストーラーとアンインストーラーに付く
#ifdef SignToolName
SignTool={#SignToolName}
SignedUninstaller=yes
#endif

[Languages]
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"

[Tasks]
Name: "startup"; Description: "Windowsの起動時に自動で開く"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "..\bin\WatchApp.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\docs\WatchApp-manual.pdf"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\時計ガジェット\時計ガジェット"; Filename: "{app}\WatchApp.exe"
Name: "{autoprograms}\時計ガジェット\取扱説明書"; Filename: "{app}\WatchApp-manual.pdf"
Name: "{autodesktop}\時計ガジェット"; Filename: "{app}\WatchApp.exe"; Tasks: desktopicon

[Registry]
; 自動更新のときは、アプリの設定画面で選んだ状態を変えない
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "WatchApp"; ValueData: """{app}\WatchApp.exe"""; Tasks: startup; Check: not IsUpdate

[Run]
Filename: "{app}\WatchApp.exe"; Description: "{cm:LaunchProgram,時計ガジェット}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\WatchApp.exe"; Flags: nowait; Check: IsUpdate

[Code]
function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:relaunch|0}') = '1';
end;

function InitializeUninstall: Boolean;
begin
  Result := True;
  while Result and CheckForMutexes('WatchApp') do
    Result := SuppressibleMsgBox('時計ガジェットが起動しています。時計を右クリックして「終了」を選んでから、「再試行」を押してください。', mbError, MB_RETRYCANCEL, IDCANCEL) = IDRETRY;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data: String;
begin
  if CurUninstallStep <> usPostUninstall then Exit;
  RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'WatchApp');
  Data := ExpandConstant('{localappdata}\WatchApp');
  if FileExists(Data + '\config.xml') then
    if SuppressibleMsgBox('アラームやカレンダーの設定も削除しますか。', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
      DelTree(Data, True, True, True);
end;
