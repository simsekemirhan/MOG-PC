; MOG — Inno Setup betiği. Derleme: ISCC /DMyVersion=1.0.0 installer\MOG.iss  (önce build.ps1 ile "publish" klasörü üretilmiş olmalı)
#ifndef MyVersion
  #define MyVersion "1.0.0"
#endif

[Setup]
AppId={{6E0B8A52-3D6C-4B0B-9C57-4D0C1F7D9A31}
AppName=MOG
AppVersion={#MyVersion}
AppPublisher=MOG
DefaultDirName={autopf}\MOG
DefaultGroupName=MOG
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=MOG-Setup-{#MyVersion}
SetupIconFile=..\assets\mog.ico
UninstallDisplayIcon={app}\MOG.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
; Yönetici yetkisi gerekmez: kullanıcı başına kurulum, Windows güvenlik mekanizmalarına dokunulmaz.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
CloseApplications=force
RestartApplications=yes
UsedUserAreasWarning=no

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "Windows ile birlikte başlat"; GroupDescription: "Ek seçenekler:"
Name: "desktopicon"; Description: "Masaüstü kısayolu oluştur"; GroupDescription: "Ek seçenekler:"; Flags: unchecked

[Files]
Source: "..\publish\MOG.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\MOG.Watchdog.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\mog.config.json"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\MOG"; Filename: "{app}\MOG.exe"
Name: "{autodesktop}\MOG"; Filename: "{app}\MOG.exe"; Tasks: desktopicon
Name: "{autoprograms}\MOG — Klasik masaüstünü geri yükle"; Filename: "{app}\MOG.exe"; Parameters: "--restore"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "MOG"; ValueData: """{app}\MOG.exe"" --autostart"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\MOG.exe"; Description: "MOG'u başlat"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Kaldırırken: çalışan MOG/Watchdog kapatılır, ardından orijinal masaüstü simgeleri ve görev çubuğu geri yüklenir.
Filename: "{sys}\taskkill.exe"; Parameters: "/IM MOG.Watchdog.exe /F"; Flags: runhidden; RunOnceId: "KillWatchdog"
Filename: "{sys}\taskkill.exe"; Parameters: "/IM MOG.exe /F"; Flags: runhidden; RunOnceId: "KillMog"
Filename: "{app}\MOG.exe"; Parameters: "--restore"; Flags: runhidden waituntilterminated; RunOnceId: "RestoreShell"
