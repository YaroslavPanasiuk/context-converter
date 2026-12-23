; Built by build.ps1, which passes AppVersion and SourceDir.
#ifndef AppVersion
  #error Run build.ps1 instead of compiling this file directly.
#endif

[Setup]
AppId={{6E0B7C0C-6C0E-4B0B-9C39-0C6E4B5D7A21}
AppName=Context Converter
AppVersion={#AppVersion}
AppPublisher=Context Converter contributors
AppPublisherURL=https://github.com/YaroslavPanasiuk/context-converter
VersionInfoProductName=Context Converter
VersionInfoVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\Context Converter
DisableProgramGroupPage=yes
DisableDirPage=yes
DisableWelcomePage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19045
LicenseFile=..\LICENSE
SetupIconFile=..\src\ContextConverter.App\app.ico
UninstallDisplayIcon={app}\ContextConverter.exe
OutputDir=..\artifacts
OutputBaseFilename=ContextConverter-{#AppVersion}-setup
Compression=lzma2/max
SolidCompression=yes
; Several cores at once: slightly larger, much faster to build. Needs the 64-bit helper process for memory.
LZMADictionarySize=32768
LZMABlockSize=65536
LZMANumBlockThreads=4
LZMAUseSeparateProcess=yes
WizardStyle=modern
CloseApplications=yes

[Messages]
WelcomeLabel2=This will install [name/ver] for your Windows account.%n%nIt adds a "Convert" entry to the right-click menu of image, video and presentation files in File Explorer. On Windows 11, the entry is under "Show more options".%n%nUninstalling removes the entries again.

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"

[InstallDelete]
; Files from an older version that the new one no longer has.
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\ffmpeg\*.dll"

[Run]
Filename: "{app}\ContextConverter.exe"; Parameters: "--register"; StatusMsg: "Adding right-click entries..."; Flags: runhidden

[UninstallRun]
Filename: "{app}\ContextConverter.exe"; Parameters: "--unregister"; Flags: runhidden; RunOnceId: "RemoveMenu"

[UninstallDelete]
Type: files; Name: "{localappdata}\ContextConverter\log.txt"
Type: files; Name: "{localappdata}\ContextConverter\settings.json"
Type: filesandordirs; Name: "{localappdata}\ContextConverter\LibreOffice"
Type: dirifempty; Name: "{localappdata}\ContextConverter"
