; FRAMEX — установщик (Inno Setup 6)
; Собирается: ISCC.exe "FRAMEX Setup.iss"

#define MyAppName "FRAMEX"
#define MyAppVersion "1.2.2"
#define MyAppPublisher "SH9"
#define MyAppExeName "FRAMEX.exe"

[Setup]
AppId={{7C4A1E9B-3D52-4F86-A17E-9B2D5C8E4F01}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=D:\FRAMEX\Setup
OutputBaseFilename=FRAMEX-Setup-{#MyAppVersion}
SetupIconFile=D:\FRAMEX\logo\framex.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; приватность: обычный пользователь + запрос админа на запись в Program Files
PrivilegesRequired=admin
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
CloseApplications=yes

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; Flags: unchecked
Name: "startup"; Description: "Запускать вместе с Windows"; Flags: unchecked

[Files]
; сам exe
Source: "D:\FRAMEX\FRAMEX.exe"; DestDir: "{app}"; Flags: ignoreversion
; все DLL — в подпапку lib (exe подхватывает их оттуда сам)
Source: "D:\FRAMEX\lib\*"; DestDir: "{app}\lib"; Flags: ignoreversion recursesubdirs createallsubdirs
; PresentMon — основной источник FPS (оверлей запускает его сам)
Source: "D:\FRAMEX\presentmon\PresentMon.exe"; DestDir: "{app}\presentmon"; Flags: ignoreversion
; нативный хук Present/Present1 для эксклюзивного fullscreen (1.2, по умолчанию выключен)
Source: "D:\FRAMEX\framex_hook.dll"; DestDir: "{app}"; Flags: ignoreversion
; лого — для красоты в папке программы
Source: "D:\FRAMEX\logo\framex.ico"; DestDir: "{app}\logo"; Flags: ignoreversion
; логотип в шапке окна настроек (ищется рядом с exe: logo\new.png)
Source: "D:\FRAMEX\logo\new.png"; DestDir: "{app}\logo"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; \
  ValueType: string; ValueName: "FRAMEX"; ValueData: """{app}\{#MyAppExeName}"""; \
  Flags: uninsdeletevalue; Tasks: startup
; полное удаление: настройки программы стираются вместе с деинсталляцией
Root: HKCU; Subkey: "Software\FRAMEX"; Flags: uninsdeletekey
; старые ключи прошлых версий — тоже подчищаем
Root: HKCU; Subkey: "Software\FRAMEX BY SH9"; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\fpskaari"; Flags: uninsdeletekeyifempty

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Запустить {#MyAppName}"; \
  Flags: nowait postinstall skipifsilent

[UninstallDelete]
; настройки пользователя остаются в реестре намеренно (HKCU\Software\FRAMEX)
Type: filesandordirs; Name: "{app}\logo"
