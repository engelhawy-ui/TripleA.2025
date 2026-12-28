; ============================================================
; مهجور/مؤرشف (2026-12-26) — لا تستخدم هذا الملف ولا تبنِ به.
; Inno Setup لم يعد آلية التثبيت: كان يثبّت بصلاحية مدير في
; Program Files، وMyAppVersion أدناه متجمدة عند 02.17.00.
; الآلية المعتمدة الوحيدة: release.ps1 يبني المثبّت المخصص
; WPF في Installer/ (ملف واحد، لكل مستخدم في
; %LocalAppData%\Programs\TRIPLE.A بلا مدير) + حزمة جزئية
; وبصمات SHA-256 على TripleA-Releases. أُبقي الملف للرجوع
; التاريخي فقط؛ حذفه قرار لاحق منفصل.
; DEPRECATED/ARCHIVED: do not build with Inno Setup.
; ============================================================
; TRIPLE.A - نظام المحاسبة الهندسية المتكامل
; معالج تثبيت احترافي باستخدام Inno Setup
; كل المسارات نسبية لمجلد هذا الملف (لا مسار جهاز ثابت):
; publish_v{MyAppVersion} حيث MyAppVersion مبطّنة 02.17.00،
; وrelease.ps1 يطابق هذه الصيغة حرفيًا في النشر واسم المثبّت.

#define MyAppName "TRIPLE.A"
#define MyAppPublisher "HCO Engineering Consultancy"
#define MyAppURL "https://github.com/ahmedalhawy3/TripleA.2025"
#define MyAppExeName "TRIPLE.A.exe"
#define MyAppVersion "02.17.00"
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
OutputDir=Releases
OutputBaseFilename=triplea.v{#MyAppVersion}
Compression=lzma
SolidCompression=yes
WizardStyle=modern
DisableDirPage=no
DisableProgramGroupPage=no
UninstallDisplayIcon={app}\{#MyAppExeName}
CreateAppDir=yes
LicenseFile=LICENSE.txt
SetupIconFile=RIPLE A.ico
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
Source: "publish_v{#MyAppVersion}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

; Icon file
Source: "RIPLE A.ico"; DestDir: "{app}"; Flags: ignoreversion

; Version file for About window and UpdateService
Source: "version.json"; DestDir: "{app}"; Flags: ignoreversion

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

[InstallDelete]
; تثبيت واحد واختصار واحد: حذف اختصارات النسخ السابقة (مستخدم/عام)
; قبل إنشاء الجديدة، دون لمس قاعدة البيانات والإعدادات خارج مجلد التثبيت
Type: files; Name: "{autodesktop}\TRIPLE.A.lnk"
Type: files; Name: "{userdesktop}\TRIPLE.A.lnk"
Type: files; Name: "{commondesktop}\TRIPLE.A.lnk"
Type: files; Name: "{group}\TRIPLE.A.lnk"
Type: files; Name: "{userprograms}\TRIPLE.A.lnk"
Type: files; Name: "{commonprograms}\TRIPLE.A.lnk"
Type: files; Name: "{userprograms}\TRIPLE.A\TRIPLE.A.lnk"
Type: files; Name: "{commonprograms}\TRIPLE.A\TRIPLE.A.lnk"

[Code]
function InitializeSetup(): Boolean;
var
  ResultCode: Integer;
begin
  // لا قتل قسري: CloseApplications=yes يغلق البرنامج رشيقًا عبر
  // Restart Manager فيحفظ نسخة الخروج ومزامنة الإغلاق (v02.15.03)
  Result := True;
end;
