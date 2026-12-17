; KSH Client 설치 프로그램 (Inno Setup 6). v3.0 부터
; 빌드: iscc /DMyAppVersion=3.0.0 /DPublishDir=..\..\publish-client KSHClient\installer\KSHClient.iss
; 관리자 권한 없이 사용자 폴더(%LocalAppData%\Programs\KSH\Client)에 설치. 묻는 화면 없이 바로 설치하고 끝나면 Client 를 켬
; Note / Source 는 Client 안에서 골라 설치함 (각자 설치 파일을 릴리스에서 받아 창 없이 돌림)
; Client 를 지워도 Note / Source 는 남음 (각자 Windows 설정이나 다시 깐 Client 에서 지움)

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\..\publish-client"
#endif

#define MyAppName "KSH Client"
#define MyAppExeName "KSHClient.exe"
#define MyAppPublisher "kimse1028"
#define MyAppURL "https://github.com/kimse1028/KSH_MEMO"

[Setup]
; AppId는 업데이트 설치 때 같은 앱으로 인식하는 기준. 바꾸지 말 것 (Client 코드 Products.ClientAppId 와 같은 값)
AppId={{23ADAF13-4FF8-4AB9-927B-30025B5E44CC}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
UninstallDisplayName={#MyAppName}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
DefaultDirName={autopf}\KSH\Client
DefaultGroupName={#MyAppName}
PrivilegesRequired=lowest
OutputDir=..\..\installer-out
OutputBaseFilename=KSHClient-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; 묻는 화면 없음: 폴더·시작 메뉴·준비·마침 화면을 다 건너뜀 -> 진행 막대만 잠깐 보이고 Client 가 뜸
DisableWelcomePage=yes
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableFinishedPage=yes
; 바로가기 아이콘은 니나 (Client 기본 캐릭터). 앱 안 창/작업표시줄 아이콘은 고른 테마를 따라감
UninstallDisplayIcon={app}\ksh-client.ico
SetupIconFile=..\..\Shared\Themes\nina\icon.ico
ChangesAssociations=yes
; Client 가 자기 업데이트를 받으면 이 설치 파일을 켜고 스스로 꺼짐. 혹시 남아 있으면 닫고 바꿈
CloseApplications=yes

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\Shared\Themes\nina\icon.ico"; DestDir: "{app}"; DestName: "ksh-client.ico"; Flags: ignoreversion

[Icons]
; 시작 메뉴에 바로가기 하나 (폴더 없이). 바탕화면은 Note / Source 바로가기만 (Client 는 가끔 여는 관리 앱)
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\ksh-client.ico"

[Run]
Filename: "{sys}\ie4uinit.exe"; Parameters: "-show"; Flags: runhidden waituntilterminated skipifdoesntexist
; 설치가 끝나면 바로 켬 (조용한 설치 = Client 자기 업데이트일 때도). /NOLAUNCH 를 주면 안 켬 (CI 점검)
Filename: "{app}\{#MyAppExeName}"; Flags: nowait; Check: ShouldLaunch

; 지워도 Client 설정(%LocalAppData%\KSH\client.json)은 남겨둠. 받다 만 설치 파일(%TEMP%\KSH)은 Windows 가 정리

[Code]
function ShouldLaunch: Boolean;
begin
  Result := Pos('/NOLAUNCH', Uppercase(GetCmdTail)) = 0;
end;
