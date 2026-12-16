; KSH Source 설치 프로그램 (Inno Setup 6). 예전 이름: Hinamizawa Git (v0.1~0.7.1)
; 빌드: iscc /DMyAppVersion=3.0.0 /DPublishDir=..\..\publish-git HinamizawaGit\installer\HinamizawaGit.iss
; 관리자 권한 없이 사용자 폴더(%LocalAppData%\Programs)에 설치함. KSH Note 와는 따로 설치됨
; 보통은 KSH Client 가 이 파일을 받아 창 없이(/VERYSILENT) 돌림. 옵션 이름(desktopicon, explorer)은 Client 가 그대로 씀 -> 바꾸지 말 것

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\..\publish-git"
#endif

; v3.0: 앱 이름 KSH Source. 실행 파일(HinamizawaGit.exe), 설정 폴더, 자격 증명 이름은 그대로
; 원래 값: #define MyAppName "Hinamizawa Git"
#define MyAppName "KSH Source"
#define OldAppName "Hinamizawa Git"
#define MyAppExeName "HinamizawaGit.exe"
#define MyAppPublisher "kimse1028"
#define MyAppURL "https://github.com/kimse1028/KSH_MEMO"

[Setup]
; AppId는 업데이트 설치 때 같은 앱으로 인식하는 기준. 바꾸지 말 것 (노트 앱과 다른 값)
AppId={{2D9AAE10-9769-4C99-9F74-72457647571A}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
UninstallDisplayName={#MyAppName}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
; v3.0: 처음 설치는 Programs\KSH\Source. 예전 버전(Programs\HinamizawaGit) 위에 덮어 설치하면 그 폴더 그대로
; 원래 값: {autopf}\HinamizawaGit
DefaultDirName={autopf}\KSH\Source
DefaultGroupName={#MyAppName}
UsePreviousGroup=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\..\installer-out
; 원래 값: HinamizawaGit-Setup-{#MyAppVersion}
OutputBaseFilename=KSHSource-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; 바로가기 아이콘은 하뉴 (기본 캐릭터, v0.3. v0.1~0.2 는 리카). 앱 안 창/작업표시줄 아이콘은 고른 테마를 따라감
; 아이콘 파일 이름을 바꿈 (hinamizawa-git.ico -> hinamizawa-git-hanyu.ico): 같은 이름이면 Windows 아이콘 캐시가 옛 리카를 계속 보여줌
; v3.0: ksh-source.ico (그림은 같은 하뉴), 테마 그림은 세 앱 공용 Shared\Themes
; 원래 값: {app}\hinamizawa-git-hanyu.ico, ..\..\StickyTodo\Assets\Themes\hanyu\icon.ico
UninstallDisplayIcon={app}\ksh-source.ico
SetupIconFile=..\..\Shared\Themes\hanyu\icon.ico
ChangesAssociations=yes
CloseApplications=yes

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"

[Tasks]
Name: "desktopicon"; Description: "바탕화면에 바로가기 만들기"; GroupDescription: "추가 작업:"
Name: "explorer"; Description: "탐색기 폴더 우클릭에 'KSH Source 로 열기' 넣기"; GroupDescription: "추가 작업:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\Shared\Themes\hanyu\icon.ico"; DestDir: "{app}"; DestName: "ksh-source.ico"; Flags: ignoreversion

[InstallDelete]
; v0.3: v0.1~0.2 가 깔아 둔 리카 아이콘
Type: files; Name: "{app}\hinamizawa-git.ico"
; v3.0: Hinamizawa Git 이름으로 만든 바로가기/시작 메뉴 폴더, 하뉴 아이콘 파일 (ksh-source.ico 로 바뀜)
Type: files; Name: "{app}\hinamizawa-git-hanyu.ico"
Type: files; Name: "{autodesktop}\{#OldAppName}.lnk"
Type: filesandordirs; Name: "{autoprograms}\{#OldAppName}"

[Icons]
; v3.0: 시작 메뉴 폴더 없이 바로가기 하나. 제거는 Windows 설정 또는 KSH Client 에서
; 원래: Name: "{group}\{#MyAppName}" ... / Name: "{group}\{#MyAppName} 제거"; Filename: "{uninstallexe}"
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\ksh-source.ico"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\ksh-source.ico"; Tasks: desktopicon

[Registry]
; v3.0: 예전 이름 키(HinamizawaGit)는 지움 -> 메뉴에 "Hinamizawa Git 으로 열기"와 새 항목이 겹치지 않게 (옵션과 상관없이)
Root: HKCU; Subkey: "Software\Classes\Directory\shell\HinamizawaGit"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shell\HinamizawaGit"; Flags: deletekey
; 폴더 우클릭 / 폴더 안 빈 곳 우클릭 -> KSH Source 로 열기 (제거하면 같이 지워짐)
; 원래 키 이름: HinamizawaGit, 글자: "Hinamizawa Git 으로 열기", 아이콘: hinamizawa-git-hanyu.ico
Root: HKCU; Subkey: "Software\Classes\Directory\shell\KSHSource"; ValueType: string; ValueName: ""; ValueData: "KSH Source 로 열기"; Flags: uninsdeletekey; Tasks: explorer
Root: HKCU; Subkey: "Software\Classes\Directory\shell\KSHSource"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\ksh-source.ico"; Tasks: explorer
Root: HKCU; Subkey: "Software\Classes\Directory\shell\KSHSource\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: explorer
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shell\KSHSource"; ValueType: string; ValueName: ""; ValueData: "KSH Source 로 열기"; Flags: uninsdeletekey; Tasks: explorer
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shell\KSHSource"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\ksh-source.ico"; Tasks: explorer
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shell\KSHSource\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%V"""; Tasks: explorer

[Run]
Filename: "{sys}\ie4uinit.exe"; Parameters: "-show"; Flags: runhidden waituntilterminated skipifdoesntexist
Filename: "{app}\{#MyAppExeName}"; Description: "{#MyAppName} 실행"; Flags: nowait postinstall skipifsilent

; 설정(%LocalAppData%\HinamizawaGit\settings.json)은 삭제해도 남겨둠. 저장소 폴더는 건드리지 않음
