# KSH Mahjong

작혼(Mahjong Soul)에서 필요한 순간판단을 혼자 훈련하는 앱. 제한 시간 안에 버릴 패를 고르면 정답과 이유를 바로 보여 줌.
기본 캐릭터는 사토코. Windows 와 Mac 이 같은 코드(Avalonia) 한 벌임 (다른 KSH 앱은 Windows = WPF, Mac = Avalonia 두 벌).

작혼에 접속하지 않고, 사람과 두는 대국 화면을 읽거나 대국 중에 훈수하지 않음. 실력은 대국 밖에서 올리는 앱임.

## 훈련 세 가지
| 종류 | 묻는 것 | 정답 기준 |
| --- | --- | --- |
| 패 효율 | 무엇을 버릴까 | 남은 순 안의 기대 점수 (화료 확률 x 났을 때 점수) |
| 수비 | 리치 앞에서 무엇을 버릴까 | 론 당할 확률이 제일 낮은 패 |
| 밀기·접기 | 밀까, 접을까 (버릴 패로 대답) | 이 판의 평균 점수 이동 |

- [10문제 시작]: 패 효율 4 + 수비 3 + 밀기·접기 3. 카드를 누르면 한 종류만 10문제
- 패를 누르거나 `←` `→` 로 고르고 `Enter`. 다음 문제는 `Space`, 뒤로는 `Esc`, 설정은 `Ctrl + ,` (Mac `⌘ ,`)
- 제한 시간 5초 / 10초 / 20초 / 없음 (기본 10초)
- 답 화면: 정답과 고른 패를 숫자로 나란히 비교, 이유 두세 개, 기억할 것 한 줄. 손패 밑에는 패마다 값
- 종류마다 1~4단계. 최근 8문제 중 7개를 맞히면 올라가고 3개 아래면 내려감
- 틀린 문제는 10분 -> 1일 -> 3일 -> 7일 뒤에 다시 나오고, 네 번 맞히면 졸업
- 제일 약한 것(스지 보기, 외톨이 정리 ...)을 첫 화면 아래에 알려 줌
- 테마 10명, 다크 모드, 캐릭터 말투는 다른 KSH 앱과 같음

## 어떻게 계산하나
정답과 이유의 숫자는 전부 계산에서 나옴. 인터넷이나 AI 서비스는 안 씀.

- **샹텐·받는 패** (`Shanten.cs`): 표로 구한 정확한 값. 치또이쯔·국사무쌍 포함
- **기대 점수** (`HandSolver.cs`): 혼자 뽑는다고 보고 남은 순을 끝까지 계산 (1인 마작 계산). 도라·적도라·뒷도라, 론 60% / 쯔모 40%
- **방총 확률** (`Danger.cs`): 상대가 가질 수 있는 대기 모양(양면, 간짱, 변짱, 샤보, 단기)을 전부 세고, 실제 리치에서 그 모양이 나오는 정도로 무게를 둠. 현물·스지·벽은 저절로 들어감. 무게는 공개된 상위권 통계와 연습 판 2만 판에 맞춤
- **밀기·접기** (`PushFold.cs`): 버릴 패마다 같은 산, 같은 상대 손으로 2,400번 끝까지 돌려서 밀 때와 접을 때의 평균 점수를 비교
- **문제** (`ProblemMaker.cs`): 네 명이 두는 연습 판을 돌리다가 답이 분명하고 너무 뻔하지 않은 순간을 골라냄. 기대 점수 3%, 방총 확률 0.4%p, 평균 150점 안쪽 차이면 둘 다 정답

### 아직 안 보는 것
- 울기(치·퐁·깡). 문제는 전부 멘젠 손
- 점수 상황과 순위 (남4국 역전, 4위 피하기). 밀기·접기는 그 판의 점수만 봄
- 스지가 많이 지나간 늦은 순에는 무스지 방총 확률이 실제 통계보다 조금 낮게 나옴

## 저장 위치
`%LocalAppData%\KSHMahjong` (Mac `~/Library/Application Support/KSHMahjong`): `settings.json` (테마, 말투, 제한 시간), `progress.json` (단계, 약점, 오답, 날마다 푼 수). 이 PC 에만 있고, 앱을 지워도 남음

## 폴더
- `KSHMahjong.Core/` : 계산과 문제 만들기 (화면 없음)
- `KSHMahjong.Tests/` : 정석 문제, 점수표, 공개 통계로 점검. `dotnet test KSHMahjong/KSHMahjong.Tests`
- `KSHMahjong/` : 화면. `Views/PlayView.cs` 문제, `AnswerPanel.cs` 답과 이유, `HomeView.cs` 첫 화면, `ResultView.cs` 결과
- `KSHMahjong/Snapshot.cs` : 점검 모드 (`KSHMahjong --snapshot <폴더>`). 10문제를 마우스·키보드로 풀어 보고 화면 캡처
- `installer/KSHMahjong.iss` : Windows 설치 파일. `KSHMahjong/macos/` : Mac Info.plist 와 아이콘
- 패 그림: [riichi-mahjong-tiles](https://github.com/FluffyStuff/riichi-mahjong-tiles) (CC0), `tools/make_tiles.py` 로 만듦. 고지는 `THIRD-PARTY-NOTICES.md`
