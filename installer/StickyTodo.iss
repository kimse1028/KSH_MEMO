; StickyTodo 설치 프로그램 (Inno Setup 6)
; 빌드: iscc /DMyAppVersion=1.0.0 /DPublishDir=..\publish installer\StickyTodo.iss
; 관리자 권한 없이 사용자 폴더(%LocalAppData%\Programs)에 설치함

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\publish"
#endif

#define MyAppName "StickyTodo"
#define MyAppExeName "StickyTodo.exe"
#define MyAppPublisher "kimse1028"
#define MyAppURL "https://github.com/kimse1028/KSH_MEMO"

[Setup]
; AppId는 업데이트 설치 때 같은 앱으로 인식하는 기준. 바꾸지 말 것
AppId={{6B1C2E7A-4D3F-4F7E-9A51-3C8E2B7D9F14}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\installer-out
OutputBaseFilename=StickyTodo-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; v2.5: 아이콘을 exe 대신 따로 둔 .ico 에서 (Windows 아이콘 캐시에 남은 옛 아이콘을 안 쓰게)
; v2.8: haru.ico -> mion.ico (파일 이름이 바뀌어서 바로가기 아이콘도 새로 읽음)
UninstallDisplayIcon={app}\mion.ico
; 설치 끝나면 탐색기에 "아이콘 바뀜" 알림 -> 바로가기/작업표시줄 아이콘 새로고침
ChangesAssociations=yes
; 설치 프로그램 자체 아이콘
SetupIconFile=..\StickyTodo\Assets\mion.ico
; 설치/삭제할 때 실행 중인 StickyTodo를 닫아줌
CloseApplications=yes

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"

[Tasks]
Name: "desktopicon"; Description: "바탕화면에 바로가기 만들기"; GroupDescription: "추가 작업:"
Name: "startup"; Description: "Windows 시작할 때 자동 실행"; GroupDescription: "추가 작업:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\StickyTodo\Assets\mion.ico"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
; v2.8: 예전 버전이 깔아둔 하루 아이콘 지움
Type: files; Name: "{app}\haru.ico"

[Icons]
; v2.5: IconFilename 추가 (v2.4까지: exe 아이콘 -> 예전에 캐시된 체크 아이콘이 계속 보였음)
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\mion.ico"
Name: "{group}\{#MyAppName} 제거"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\mion.ico"; Tasks: desktopicon
Name: "{userstartup}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\mion.ico"; Tasks: startup

[Run]
; Windows 아이콘 캐시 새로고침 (Win10/11). 작업표시줄에 고정한 옛 아이콘도 이걸로 바뀜
Filename: "{sys}\ie4uinit.exe"; Parameters: "-show"; Flags: runhidden waituntilterminated skipifdoesntexist
Filename: "{app}\{#MyAppExeName}"; Description: "StickyTodo 실행"; Flags: nowait postinstall skipifsilent

; 할 일 데이터(%LocalAppData%\StickyTodo\data.json)는 삭제해도 남겨둠
