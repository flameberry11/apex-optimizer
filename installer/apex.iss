; Built by build.ps1 after publishing to dist\portable.
#define Version "1.0.0"

[Setup]
AppId={{6E0B0B0E-6E0C-4D53-9C0B-0F6C1C6B2A71}
AppName=APEX Optimizer
AppVersion={#Version}
AppPublisher=APEX Optimizer
DefaultDirName={autopf}\APEX Optimizer
DefaultGroupName=APEX Optimizer
DisableProgramGroupPage=yes
; Program Files is not writable without elevation, so the elevated helper cannot be swapped by another program.
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
AppMutex=Local\APEX-Optimizer
OutputDir=..\dist
OutputBaseFilename=APEX-Optimizer-Setup-{#Version}
Compression=lzma2/normal
LZMANumBlockThreads=4
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\assets\apex.ico
WizardImageFile=..\assets\wizard-large.bmp
WizardSmallImageFile=..\assets\wizard-small.bmp
UninstallDisplayIcon={app}\Apex.exe
; The startup entry belongs to the person who turned it on in the app.
UsedUserAreasWarning=no

[Languages]
Name: en; MessagesFile: "compiler:Default.isl"
Name: ar; MessagesFile: "compiler:Languages\Arabic.isl"

[CustomMessages]
en.KeepSettings=Uninstalling does not undo settings you changed with APEX.%n%nTo restore them, choose No and run "APEX emergency reset" from the Start menu first.%n%nUninstall now?
ar.KeepSettings=إزالة البرنامج لا تتراجع عن الإعدادات التي غيّرتها باستخدام APEX.%n%nلاستعادتها، اختر لا ثم شغّل "APEX emergency reset" من قائمة ابدأ أولاً.%n%nهل تريد إزالة البرنامج الآن؟

[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "..\dist\portable\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{group}\APEX Optimizer"; Filename: "{app}\Apex.exe"
Name: "{group}\APEX Optimizer (safe mode)"; Filename: "{app}\Apex.exe"; Parameters: "--safe"
Name: "{group}\APEX emergency reset"; Filename: "{app}\Apex.exe"; Parameters: "--emergency-reset"
Name: "{autodesktop}\APEX Optimizer"; Filename: "{app}\Apex.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "APEX Optimizer"; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{app}\Apex.exe"; Description: "{cm:LaunchProgram,APEX Optimizer}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
function InitializeUninstall(): Boolean;
begin
  Result := UninstallSilent() or (MsgBox(CustomMessage('KeepSettings'), mbConfirmation, MB_YESNO) = IDYES);
end;
