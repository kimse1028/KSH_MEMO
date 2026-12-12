; Hinamizawa Note 설치 프로그램 (Inno Setup 6). 예전 이름: StickyTodo (v2.8까지), Mion's Note (v2.8.1~2.10.0)
; 빌드: iscc /DMyAppVersion=1.0.0 /DPublishDir=..\publish installer\StickyTodo.iss
; 관리자 권한 없이 사용자 폴더(%LocalAppData%\Programs)에 설치함

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\publish"
#endif

; v2.8.1: 앱 이름 Mion's Note (v2.8까지 "StickyTodo"). 실행 파일 이름은 그대로 (작업표시줄 고정/자동 실행 유지)
; v2.10.1: 앱 이름 Hinamizawa Note (캐릭터 테마 5명이 돼서). 실행 파일, 데이터 폴더는 그대로
#define MyAppName "Hinamizawa Note"
#define MyAppExeName "StickyTodo.exe"
#define OldAppName "StickyTodo"
#define OldAppName2 "Mion's Note"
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
; 처음 설치는 Programs\HinamizawaNote. 예전 버전 위에 덮어 설치하면 원래 폴더(Programs\StickyTodo, Programs\MionsNote) 그대로 씀
; v2.8.1~2.10.0: {autopf}\MionsNote
DefaultDirName={autopf}\HinamizawaNote
DefaultGroupName={#MyAppName}
; 시작 메뉴 폴더는 새 이름으로 (예전 StickyTodo, Mion's Note 폴더는 아래 [InstallDelete] 에서 지움)
UsePreviousGroup=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\installer-out
OutputBaseFilename=HinamizawaNote-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; v2.5: 아이콘을 exe 대신 따로 둔 .ico 에서 (Windows 아이콘 캐시에 남은 옛 아이콘을 안 쓰게)
; v2.8: haru.ico -> mion.ico (파일 이름이 바뀌어서 바로가기 아이콘도 새로 읽음)
; v2.10: 미온 얼굴을 새 그림으로 바꾸면서 파일 이름도 mions-note.ico (같은 이름이면 Windows 가 캐시해 둔 옛 미온을 계속 보여줌)
;        바로가기 아이콘은 테마와 상관없이 미온 (바로가기 그림은 앱이 실행 중에 바꿀 수 없음)
; v2.10.1: 앱 이름에 맞춰 hinamizawa-note.ico (그림은 같은 미온)
UninstallDisplayIcon={app}\hinamizawa-note.ico
; 설치 끝나면 탐색기에 "아이콘 바뀜" 알림 -> 바로가기/작업표시줄 아이콘 새로고침
ChangesAssociations=yes
; 설치 프로그램 자체 아이콘
SetupIconFile=..\StickyTodo\Assets\Themes\mion\icon.ico
; 설치/삭제할 때 실행 중인 앱을 닫아줌 (알림 영역에 숨어 있어도)
CloseApplications=yes

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"

[Tasks]
Name: "desktopicon"; Description: "바탕화면에 바로가기 만들기"; GroupDescription: "추가 작업:"
Name: "startup"; Description: "Windows 시작할 때 자동 실행"; GroupDescription: "추가 작업:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\StickyTodo\Assets\Themes\mion\icon.ico"; DestDir: "{app}"; DestName: "hinamizawa-note.ico"; Flags: ignoreversion

[InstallDelete]
; v2.8: 예전 버전이 깔아둔 하루 아이콘 지움
Type: files; Name: "{app}\haru.ico"
; v2.10: v2.8~2.9 미온 아이콘 (새 이름 mions-note.ico 로 바뀜)
Type: files; Name: "{app}\mion.ico"
; v2.10.1: v2.10.0 아이콘 파일 (hinamizawa-note.ico 로 바뀜)
Type: files; Name: "{app}\mions-note.ico"
; v2.8.1: 예전 이름(StickyTodo)으로 만든 바로가기 지움 -> 새 이름 바로가기와 겹치거나 자동 실행이 두 번 되지 않게
Type: files; Name: "{autodesktop}\{#OldAppName}.lnk"
Type: files; Name: "{userstartup}\{#OldAppName}.lnk"
Type: filesandordirs; Name: "{autoprograms}\{#OldAppName}"
; v2.10.1: Mion's Note 이름으로 만든 바로가기/시작 메뉴 폴더/자동 실행도 지움 (새 이름 바로가기와 겹치거나 자동 실행이 두 번 되지 않게)
Type: files; Name: "{autodesktop}\{#OldAppName2}.lnk"
Type: files; Name: "{userstartup}\{#OldAppName2}.lnk"
Type: filesandordirs; Name: "{autoprograms}\{#OldAppName2}"

[Icons]
; v2.5: IconFilename 추가 (v2.4까지: exe 아이콘 -> 예전에 캐시된 체크 아이콘이 계속 보였음)
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\hinamizawa-note.ico"
Name: "{group}\{#MyAppName} 제거"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\hinamizawa-note.ico"; Tasks: desktopicon
Name: "{userstartup}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\hinamizawa-note.ico"; Tasks: startup

[Run]
; Windows 아이콘 캐시 새로고침 (Win10/11). 작업표시줄에 고정한 옛 아이콘도 이걸로 바뀜
Filename: "{sys}\ie4uinit.exe"; Parameters: "-show"; Flags: runhidden waituntilterminated skipifdoesntexist
Filename: "{app}\{#MyAppExeName}"; Description: "{#MyAppName} 실행"; Flags: nowait postinstall skipifsilent

; 할 일 데이터(%LocalAppData%\StickyTodo\data.json)는 삭제해도 남겨둠
