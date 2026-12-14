#ifndef AppVersion
  #define AppVersion "2.0.0"
#endif

[Setup]
AppId={{57C76465-C7F6-438B-9F54-1DFB30B77F2D}
AppName=MTG Display
AppVersion={#AppVersion}
AppPublisher=NukemBoyz
AppPublisherURL=https://github.com/NukemBoyz/MTG_Display
DefaultDirName={autopf}\MTG Display
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\dist\installer
OutputBaseFilename=MTG_Display_Setup_{#AppVersion}
SetupIconFile=..\Icons\MTG_Cards.ico
UninstallDisplayIcon={app}\MTG_Display.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
LicenseFile=..\LICENSE

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
Name: "lan"; Description: "Allow phones on this local network to connect (Windows Firewall)"; Flags: checkedonce

[Files]
Source: "..\dist\app\MTG_Display.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{commonprograms}\MTG Display"; Filename: "{app}\MTG_Display.exe"
Name: "{commondesktop}\MTG Display"; Filename: "{app}\MTG_Display.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\MTG_Display.exe"; Description: "Launch MTG Display"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""MTG Display - Local Network"""; Flags: runhidden; RunOnceId: "RemoveMTGFirewall"

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
  Params: String;
begin
  if CurStep = ssPostInstall then
  begin
    { A stable rule name makes upgrades and rerunning setup idempotent. }
    Exec(ExpandConstant('{sys}\netsh.exe'),
      'advfirewall firewall delete rule name="MTG Display - Local Network"',
      '', SW_HIDE, ewWaitUntilTerminated, Code);
    if WizardIsTaskSelected('lan') then
    begin
      Params := 'advfirewall firewall add rule name="MTG Display - Local Network" ' +
        'dir=in action=allow program="' + ExpandConstant('{app}\MTG_Display.exe') +
        '" protocol=TCP profile=any remoteip=localsubnet enable=yes';
      if not Exec(ExpandConstant('{sys}\netsh.exe'), Params, '', SW_HIDE,
          ewWaitUntilTerminated, Code) or (Code <> 0) then
        MsgBox('MTG Display was installed, but Windows Firewall could not be configured. ' +
          'Phones may not connect. Rerun Setup with the local network option enabled, ' +
          'or contact your network administrator.', mbError, MB_OK);
    end;
  end;
end;
