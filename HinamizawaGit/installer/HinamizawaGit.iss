; Hinamizawa Git 설치 프로그램 (Inno Setup 6)
; 빌드: iscc /DMyAppVersion=0.1.0 /DPublishDir=..\publish-git HinamizawaGit\installer\HinamizawaGit.iss
; 관리자 권한 없이 사용자 폴더(%LocalAppData%\Programs)에 설치함. 노트 앱(Hinamizawa Note)과는 따로 설치됨

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\..\publish-git"
#endif

#define MyAppName "Hinamizawa Git"
#define MyAppExeName "HinamizawaGit.exe"
#define MyAppPublisher "kimse1028"
#define MyAppURL "https://github.com/kimse1028/KSH_MEMO"

[Setup]
; AppId는 업데이트 설치 때 같은 앱으로 인식하는 기준. 바꾸지 말 것 (노트 앱과 다른 값)
AppId={{2D9AAE10-9769-4C99-9F74-72457647571A}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
DefaultDirName={autopf}\HinamizawaGit
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\..\installer-out
OutputBaseFilename=HinamizawaGit-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; 바로가기 아이콘은 하뉴 (기본 캐릭터, v0.3. v0.1~0.2 는 리카). 앱 안 창/작업표시줄 아이콘은 고른 테마를 따라감
; 아이콘 파일 이름을 바꿈 (hinamizawa-git.ico -> hinamizawa-git-hanyu.ico): 같은 이름이면 Windows 아이콘 캐시가 옛 리카를 계속 보여줌
UninstallDisplayIcon={app}\hinamizawa-git-hanyu.ico
SetupIconFile=..\..\StickyTodo\Assets\Themes\hanyu\icon.ico
ChangesAssociations=yes
CloseApplications=yes

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"

[Tasks]
Name: "desktopicon"; Description: "바탕화면에 바로가기 만들기"; GroupDescription: "추가 작업:"
Name: "explorer"; Description: "탐색기 폴더 우클릭에 'Hinamizawa Git 으로 열기' 넣기"; GroupDescription: "추가 작업:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\StickyTodo\Assets\Themes\hanyu\icon.ico"; DestDir: "{app}"; DestName: "hinamizawa-git-hanyu.ico"; Flags: ignoreversion

[InstallDelete]
; v0.3: v0.1~0.2 가 깔아 둔 리카 아이콘
Type: files; Name: "{app}\hinamizawa-git.ico"

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\hinamizawa-git-hanyu.ico"
Name: "{group}\{#MyAppName} 제거"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\hinamizawa-git-hanyu.ico"; Tasks: desktopicon

[Registry]
; 폴더 우클릭 / 폴더 안 빈 곳 우클릭 -> Hinamizawa Git 으로 열기 (제거하면 같이 지워짐)
Root: HKCU; Subkey: "Software\Classes\Directory\shell\HinamizawaGit"; ValueType: string; ValueName: ""; ValueData: "Hinamizawa Git 으로 열기"; Flags: uninsdeletekey; Tasks: explorer
Root: HKCU; Subkey: "Software\Classes\Directory\shell\HinamizawaGit"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\hinamizawa-git-hanyu.ico"; Tasks: explorer
Root: HKCU; Subkey: "Software\Classes\Directory\shell\HinamizawaGit\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: explorer
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shell\HinamizawaGit"; ValueType: string; ValueName: ""; ValueData: "Hinamizawa Git 으로 열기"; Flags: uninsdeletekey; Tasks: explorer
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shell\HinamizawaGit"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\hinamizawa-git-hanyu.ico"; Tasks: explorer
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shell\HinamizawaGit\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%V"""; Tasks: explorer

[Run]
Filename: "{sys}\ie4uinit.exe"; Parameters: "-show"; Flags: runhidden waituntilterminated skipifdoesntexist
Filename: "{app}\{#MyAppExeName}"; Description: "{#MyAppName} 실행"; Flags: nowait postinstall skipifsilent

; 설정(%LocalAppData%\HinamizawaGit\settings.json)은 삭제해도 남겨둠. 저장소 폴더는 건드리지 않음
