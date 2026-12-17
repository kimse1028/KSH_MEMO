; KSH Usage 설치 프로그램 (Inno Setup 6). v3.1 부터
; 빌드: iscc /DMyAppVersion=3.1.0 /DPublishDir=..\..\publish-usage KSHUsage\installer\KSHUsage.iss
; 보통은 KSH Client 가 이 파일을 받아 창 없이(/VERYSILENT) 돌림. 옵션 이름(desktopicon, startup)은 Client 가 그대로 씀 -> 바꾸지 말 것
; 관리자 권한 없이 사용자 폴더(%LocalAppData%\Programs\KSH\Usage)에 설치함
; claude.ai 로그인·사용량 읽기는 Windows 에 깔린 WebView2 런타임(Edge)을 씀 (Windows 11, 최근 Windows 10 에 기본으로 있음)

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\..\publish-usage"
#endif

#define MyAppName "KSH Usage"
#define MyAppExeName "KSHUsage.exe"
#define MyAppPublisher "kimse1028"
#define MyAppURL "https://github.com/kimse1028/KSH_MEMO"

[Setup]
; AppId는 업데이트 설치 때 같은 앱으로 인식하는 기준. 바꾸지 말 것 (KSHClient/Services/Products.cs 의 Usage AppId 와 같은 값)
AppId={{A681FCD2-A87A-4AE4-AF9F-71EF5D84D738}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
UninstallDisplayName={#MyAppName}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
DefaultDirName={autopf}\KSH\Usage
DefaultGroupName={#MyAppName}
; 시작 메뉴는 폴더 없이 바로가기 하나 (Note / Source / Client 와 같음)
UsePreviousGroup=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\..\installer-out
OutputBaseFilename=KSHUsage-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; 바로가기 아이콘은 레나 (Usage 기본 캐릭터). 앱 안 창/알림 영역 아이콘은 고른 테마를 따라감
UninstallDisplayIcon={app}\ksh-usage.ico
SetupIconFile=..\..\Shared\Themes\rena\icon.ico
ChangesAssociations=yes
; 설치/삭제할 때 실행 중인 위젯을 닫아줌 (알림 영역에 숨어 있어도)
CloseApplications=yes

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"

[Tasks]
Name: "desktopicon"; Description: "바탕화면에 바로가기 만들기"; GroupDescription: "추가 작업:"
Name: "startup"; Description: "Windows 시작할 때 자동 실행"; GroupDescription: "추가 작업:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\Shared\Themes\rena\icon.ico"; DestDir: "{app}"; DestName: "ksh-usage.ico"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\ksh-usage.ico"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\ksh-usage.ico"; Tasks: desktopicon
Name: "{userstartup}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\ksh-usage.ico"; Tasks: startup

[Run]
Filename: "{sys}\ie4uinit.exe"; Parameters: "-show"; Flags: runhidden waituntilterminated skipifdoesntexist
Filename: "{app}\{#MyAppExeName}"; Description: "{#MyAppName} 실행"; Flags: nowait postinstall skipifsilent

; 설정·로그인 정보(%LocalAppData%\KSHUsage)는 삭제해도 남겨둠 (다시 깔면 로그인 그대로). 로그인을 지우려면 위젯 설정의 로그아웃
