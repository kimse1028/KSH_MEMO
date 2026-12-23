; KSH Mahjong 설치 프로그램 (Inno Setup 6). v3.6 부터
; 빌드: iscc /DMyAppVersion=3.6.0 /DPublishDir=..\..\publish-mahjong KSHMahjong\installer\KSHMahjong.iss
; 보통은 KSH Client 가 이 파일을 받아 창 없이(/VERYSILENT) 돌림. 옵션 이름(desktopicon)은 Client 가 그대로 씀 -> 바꾸지 말 것
; 관리자 권한 없이 사용자 폴더(%LocalAppData%\Programs\KSH\Mahjong)에 설치함

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\..\publish-mahjong"
#endif

#define MyAppName "KSH Mahjong"
#define MyAppExeName "KSHMahjong.exe"
#define MyAppPublisher "kimse1028"
#define MyAppURL "https://github.com/kimse1028/KSH_MEMO"

[Setup]
; AppId는 업데이트 설치 때 같은 앱으로 인식하는 기준. 바꾸지 말 것 (KSHClient/Services/Products.cs 의 Mahjong AppId 와 같은 값)
AppId={{7E0B7C52-93A4-4C0D-8F2B-5D61C9E4A38F}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
UninstallDisplayName={#MyAppName}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
DefaultDirName={autopf}\KSH\Mahjong
DefaultGroupName={#MyAppName}
; 시작 메뉴는 폴더 없이 바로가기 하나 (다른 KSH 앱과 같음)
UsePreviousGroup=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\..\installer-out
OutputBaseFilename=KSHMahjong-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; 바로가기 아이콘은 사토코 (Mahjong 기본 캐릭터). 앱 안 창 아이콘은 고른 테마를 따라감
UninstallDisplayIcon={app}\ksh-mahjong.ico
SetupIconFile=..\..\Shared\Themes\satoko\icon.ico
ChangesAssociations=yes
; 설치/삭제할 때 실행 중인 앱을 닫아줌
CloseApplications=yes

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"

[Tasks]
Name: "desktopicon"; Description: "바탕화면에 바로가기 만들기"; GroupDescription: "추가 작업:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\Shared\Themes\satoko\icon.ico"; DestDir: "{app}"; DestName: "ksh-mahjong.ico"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\ksh-mahjong.ico"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\ksh-mahjong.ico"; Tasks: desktopicon

[Run]
Filename: "{sys}\ie4uinit.exe"; Parameters: "-show"; Flags: runhidden waituntilterminated skipifdoesntexist
Filename: "{app}\{#MyAppExeName}"; Description: "{#MyAppName} 실행"; Flags: nowait postinstall skipifsilent

; 설정·훈련 기록(%LocalAppData%\KSHMahjong)은 삭제해도 남겨둠 (다시 깔면 단계와 기록 그대로)
