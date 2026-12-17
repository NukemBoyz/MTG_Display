#ifndef AppVersion
  #define AppVersion "2.3.0"
#endif

[Setup]
AppId={{57C76465-C7F6-438B-9F54-1DFB30B77F2D}
AppName=TCG GameNight
AppVersion={#AppVersion}
AppPublisher=NukemBoyz
AppPublisherURL=https://github.com/NukemBoyz/MTG_Display
; An upgrade from MTG Display stays in its folder (Inno reuses the previous folder); new installs go here.
DefaultDirName={autopf}\TCG GameNight
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\dist\installer
OutputBaseFilename=TCG_GameNight_Setup_{#AppVersion}
SetupIconFile=..\Icons\App.ico
UninstallDisplayIcon={app}\MTG_Display.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
LicenseFile=..\LICENSE

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
; Ticked unless the user unticked it last time. Never "checkedonce": that unticks it on every upgrade, and Setup then
; removes the firewall rule, so phones stop connecting (seen in the Clean PC test upgrading 2.2.2).
Name: "lan"; Description: "Allow phones on this local network to connect (Windows Firewall)"

[Files]
Source: "..\dist\app\MTG_Display.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
; The shortcuts from when the app was called MTG Display.
Type: files; Name: "{commonprograms}\MTG Display.lnk"
Type: files; Name: "{commondesktop}\MTG Display.lnk"

[Icons]
Name: "{commonprograms}\TCG GameNight"; Filename: "{app}\MTG_Display.exe"
Name: "{commondesktop}\TCG GameNight"; Filename: "{app}\MTG_Display.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\MTG_Display.exe"; Description: "Launch TCG GameNight"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""TCG GameNight - Local Network"""; Flags: runhidden; RunOnceId: "RemoveFirewall"
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""MTG Display - Local Network"""; Flags: runhidden; RunOnceId: "RemoveMTGFirewall"

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
  Params: String;
begin
  if CurStep = ssPostInstall then
  begin
    { A stable rule name makes upgrades and rerunning setup idempotent. The rule was called
      "MTG Display - Local Network" before the rename: remove that one too. }
    Exec(ExpandConstant('{sys}\netsh.exe'),
      'advfirewall firewall delete rule name="TCG GameNight - Local Network"',
      '', SW_HIDE, ewWaitUntilTerminated, Code);
    Exec(ExpandConstant('{sys}\netsh.exe'),
      'advfirewall firewall delete rule name="MTG Display - Local Network"',
      '', SW_HIDE, ewWaitUntilTerminated, Code);
    if WizardIsTaskSelected('lan') then
    begin
      Params := 'advfirewall firewall add rule name="TCG GameNight - Local Network" ' +
        'dir=in action=allow program="' + ExpandConstant('{app}\MTG_Display.exe') +
        '" protocol=TCP profile=any remoteip=localsubnet enable=yes';
      if not Exec(ExpandConstant('{sys}\netsh.exe'), Params, '', SW_HIDE,
          ewWaitUntilTerminated, Code) or (Code <> 0) then
        MsgBox('TCG GameNight was installed, but Windows Firewall could not be configured. ' +
          'Phones may not connect. Rerun Setup with the local network option enabled, ' +
          'or contact your network administrator.', mbError, MB_OK);
    end;
  end;
end;
