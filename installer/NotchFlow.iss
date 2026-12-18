; NotchFlow installer (Inno Setup 6.3+).
; Per-user install, no administrator rights, no bundled software.
;
; Build (CI does this; see .github/workflows/release.yml):
;   iscc /DAppVersion=1.2.3 /DArch=x64 /DSourceDir=..\artifacts\publish\win-x64 installer\NotchFlow.iss
;
; The app is an unpackaged, self-contained Windows App SDK app, so the publish folder is copied as-is:
; no runtime installers are needed. See docs/adr/0003-deployment.md.

#ifndef AppVersion
  #define AppVersion "0.0.0-dev"
#endif
; Windows PE VersionInfoVersion only accepts numeric components (a.b.c.d), not SemVer suffixes.
; Strip any prerelease (-...) or build (+...) metadata while keeping AppVersion for display and filename.
#define DashPos Pos("-", AppVersion)
#if DashPos > 0
  #define NumericVersion Copy(AppVersion, 1, DashPos - 1)
#else
  #define NumericVersion AppVersion
#endif
#define PlusPos Pos("+", NumericVersion)
#if PlusPos > 0
  #define NumericVersion Copy(NumericVersion, 1, PlusPos - 1)
#endif
#ifndef Arch
  #define Arch "x64"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish\win-" + Arch
#endif

#define AppName "NotchFlow"
#define AppExe "NotchFlow.exe"
#define AppPublisher "NotchFlow contributors"
#define AppUrl "https://github.com/LoganthP/NotchFlow"

[Setup]
; Never change AppId: it links upgrades and uninstalls to earlier versions.
AppId={{6F3C4E8A-9B1D-4C7E-A2F5-4E6B1D9C3A70}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
SetupIconFile=..\assets\NotchFlow.ico
LicenseFile=..\LICENSE
OutputDir=..\artifacts\installer
OutputBaseFilename={#AppName}-{#AppVersion}-setup-{#Arch}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
MinVersion=10.0.19041
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#NumericVersion}
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "startup"; Description: "Launch NotchFlow when I sign in to Windows"; GroupDescription: "Startup:"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
; The Start menu entry always reaches settings, even with the tray icon off.
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"; Parameters: "--settings"; Comment: "Open NotchFlow settings"
Name: "{group}\Quit {#AppName}"; Filename: "{app}\{#AppExe}"; Parameters: "--exit"; Comment: "Close NotchFlow"

[Registry]
; Same value the app writes itself (NotchFlow.Windows.Shell.StartupRegistration). Removed on uninstall.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; \
  ValueData: """{app}\{#AppExe}"" --background"; Tasks: startup; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "{#AppName}"; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Ask a running instance to shut down cleanly before files are removed.
Filename: "{app}\{#AppExe}"; Parameters: "--exit"; Flags: runhidden waituntilterminated skipifdoesntexist; RunOnceId: "QuitNotchFlow"

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{localappdata}\NotchFlow');
    // Settings live outside the install folder so upgrades keep them. A silent uninstall keeps them;
    // an interactive one asks, defaulting to "No".
    if DirExists(DataDir) and not UninstallSilent then
    begin
      if MsgBox('Also delete your NotchFlow settings, themes and logs?' + #13#10 + DataDir,
          mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
    end;
  end;
end;
