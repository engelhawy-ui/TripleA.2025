; TRIPLE.A - نظام المحاسبة الهندسية المتكامل
; معالج تثبيت احترافي باستخدام Inno Setup

#define MyAppName "TRIPLE.A"
#define MyAppPublisher "HCO Engineering Consultancy"
#define MyAppURL "https://github.com/ahmedalhawy3/TripleA.2025"
#define MyAppExeName "TRIPLE.A.exe"
#define MyAppVersion "02.14.00"
#define MyAppAssocName "TRIPLE.A Accounting System"
#define MyAppAssocExt ".triplea"

[Setup]
AppId={{8F3E9A2D-5C7B-4E8F-9A1B-2C3D4E5F6A7B}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={autopf}\TRIPLE.A
DefaultGroupName=TRIPLE.A
AllowNoIcons=yes
OutputDir=E:\014\edit\SimpleAccountingAppNew\Releases
OutputBaseFilename=triplea.v{#MyAppVersion}
Compression=lzma
SolidCompression=yes
WizardStyle=modern
DisableDirPage=no
DisableProgramGroupPage=no
UninstallDisplayIcon={app}\{#MyAppExeName}
CreateAppDir=yes
LicenseFile=E:\014\edit\SimpleAccountingAppNew\LICENSE.txt
SetupIconFile=E:\014\edit\SimpleAccountingAppNew\RIPLE A.ico
CloseApplications=yes
RestartApplications=no
PrivilegesRequired=admin

[Languages]
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "إنشاء أيقونة على سطح المكتب"; GroupDescription: "أيقونات إضافية:"
Name: "quicklaunchicon"; Description: "إنشاء أيقونة في شريط التشغيل السريع"; GroupDescription: "أيقونات إضافية:"

[Files]
; Main application files
Source: "E:\014\edit\SimpleAccountingAppNew\publish_v{#MyAppVersion}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

; Icon file
Source: "E:\014\edit\SimpleAccountingAppNew\RIPLE A.ico"; DestDir: "{app}"; Flags: ignoreversion

; Version file for About window and UpdateService
Source: "E:\014\edit\SimpleAccountingAppNew\version.json"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\RIPLE A.ico"
Name: "{group}\إلغاء التثبيت"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\RIPLE A.ico"; Tasks: desktopicon
Name: "{userappdata}\Microsoft\Internet Explorer\Quick Launch\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\RIPLE A.ico"; Tasks: quicklaunchicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "تشغيل {#MyAppName}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#MyAppExeName}"; Flags: nowait runasoriginaluser skipifnotsilent

[Registry]
Root: HKLM; Subkey: "Software\{#MyAppName}"; ValueType: string; ValueName: "Version"; ValueData: "{#MyAppVersion}"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\{#MyAppName}"; ValueType: string; ValueName: "InstallPath"; ValueData: "{app}"

[UninstallDelete]
; Don't delete user data
Type: files; Name: "{app}\*.log"

[Code]
function InitializeSetup(): Boolean;
var
  ResultCode: Integer;
begin
  // إغلاق TRIPLE.A.exe قبل التثبيت لتجنب مشكلة الملفات المغلولة
  Exec('taskkill', '/F /IM TRIPLE.A.exe', '', SW_HIDE, ewNoWait, ResultCode);
  // انتظار 3 ثوانٍ للتأكد من إغلاق الملفات
  Sleep(3000);
  Result := True;
end;
