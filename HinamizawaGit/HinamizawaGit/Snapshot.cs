using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HinamizawaGit.Core;
using HinamizawaGit.Services;
using HinamizawaGit.Views;

namespace HinamizawaGit;

// 점검(스냅샷) 모드: 임시 저장소(브랜치·병합·태그·원격·스태시·변경)를 만들어 열고, 주요 화면을 PNG 로 저장하고,
// 줄 단위 올리기 / 커밋 / 검색 / 페치·풀·푸시 / 충돌 병합과 그만두기 / 시트 열기를 실제로 돌려봄.
// 실패하면 error.txt + 종료 코드 1, 성공하면 ok.txt + 종료 코드 0
public static class Snapshot
{
    private static readonly UTF8Encoding Utf8 = new(false);

    public static async Task RunAsync(MainWindow w, string dir)
    {
        try
        {
            if (App.Git == null) throw new InvalidOperationException("git 을 찾지 못함");
            RepoView.Offline = true;   // PR 목록/로그인 조회/자동 페치 같은 인터넷 접속은 안 함
            await Settle();
            if (ThemeManager.Current.Key != "hanyu" || ThemeManager.DefaultKey != "hanyu")
                throw new InvalidOperationException($"기본 캐릭터가 하뉴가 아님: {ThemeManager.Current.Key}");
            if (w.Title != $"{AppInfo.Name} {AppInfo.Version}") throw new InvalidOperationException($"창 제목이 다름: {w.Title}");
            var shownTitle = string.Concat(w.AppTitle.Inlines.OfType<Run>().Select(r => r.Text));
            if (shownTitle != $"{AppInfo.Name}  v{AppInfo.Version}") throw new InvalidOperationException($"왼쪽 위 이름/버전 표시가 다름: {shownTitle}");
            // ---------- 시작 화면 (v0.6.1): 큰 창 안에서 보였다가 본문으로 넘어감. 원래(v0.6.0): 따로 뜨는 창 ----------
            if (!w.IsStartupCoverVisible) throw new InvalidOperationException("켜자마자 시작 화면이 안 보임");
            Save(w, dir, "00-startup.png");
            ThemeManager.Apply("rika", dark: true);
            w.Cover.SetStatus("inspection-app 여는 중");   // 1.2초 넘게 걸리면 무엇을 하는지 흐리게 보임
            await Settle();
            Save(w, dir, "00b-startup-rika-dark.png");
            ThemeManager.Apply(ThemeManager.DefaultKey, dark: false);
            await w.FinishStartupAsync();
            if (w.IsStartupCoverVisible || w.TabHost.Opacity < 1 || w.TabArea.Opacity < 1 || w.TabHost.RenderTransform is ScaleTransform)
                throw new InvalidOperationException($"시작 화면에서 본문으로 덜 넘어감: 덮개 {w.IsStartupCoverVisible}, 본문 {w.TabHost.Opacity}, 탭 줄 {w.TabArea.Opacity}");

            w.ShowWelcome();
            await Settle();
            Save(w, dir, "01-welcome.png");
            // v3.2 캐릭터 말투: 첫 화면 한 줄이 하뉴 말투 (최근 저장소가 있고 없고에 따라 둘 중 하나)
            if (w.Welcome.SubtitleForTest != KshVoice.Line("hanyu", "source.welcome.first") && w.Welcome.SubtitleForTest != KshVoice.Line("hanyu", "source.welcome.recent"))
                throw new InvalidOperationException("첫 화면 한 줄이 하뉴 말투가 아님: " + w.Welcome.SubtitleForTest);

            // ---------- git 이 없을 때 / 오래됐을 때 (v0.7.1): 안내 카드, 동작 막힘, 다시 찾으면 바로 풀림 ----------
            await WaitUntil(() => App.GitState != GitHealth.Unknown, "git 버전 확인이 안 끝남");
            if (App.GitState != GitHealth.Ok) throw new InvalidOperationException($"러너 git 상태가 이상함: {App.GitState} {App.GitVersion}");
            if (w.Welcome.IsNoGitCardShownForTest) throw new InvalidOperationException("git 이 있는데 안내 카드가 보임");
            var runnerGit = App.Git;
            App.SetGitForTest(null);
            await Settle();
            if (!w.Welcome.IsNoGitCardShownForTest || w.Welcome.ActionsEnabledForTest)
                throw new InvalidOperationException("git 이 없는데 안내 카드가 없거나 동작이 안 막힘");
            Save(w, dir, "01b-welcome-no-git.png");
            App.SetGitForTest(runnerGit, GitHealth.Old, new Version(2, 20, 1));
            await Settle();
            if (!w.Welcome.IsNoGitCardShownForTest || w.Welcome.NoGitTitleForTest != KshVoice.Say("source.git.old", App.GitVersion) || !w.Welcome.ActionsEnabledForTest)
                throw new InvalidOperationException("오래된 git 안내가 이상함: " + w.Welcome.NoGitTitleForTest);
            Save(w, dir, "01c-welcome-old-git.png");
            App.SetGitForTest(null);
            if (!App.TryFindGit()) throw new InvalidOperationException("git 을 다시 못 찾음");
            await WaitUntil(() => App.GitState == GitHealth.Ok, "다시 찾은 git 확인이 안 끝남");
            await Settle();
            if (w.Welcome.IsNoGitCardShownForTest || !w.Welcome.ActionsEnabledForTest)
                throw new InvalidOperationException("git 을 다시 찾았는데 안내 카드가 남음");

            var root = Path.Combine(Path.GetTempPath(), "HinamizawaGitSnap_" + Guid.NewGuid().ToString("N")[..8]);
            var repoDir = Path.Combine(root, "inspection-app");
            await BuildRepoAsync(root, repoDir);

            // ---------- 열기 ----------
            var view = await w.OpenRepoAsync(repoDir) ?? throw new InvalidOperationException("저장소를 못 엶");
            await view.RefreshAsync(full: true);
            await view.FetchAsync(null);
            await Settle();
            var s = view.Status;
            if (s.Branch != "main") throw new InvalidOperationException($"지금 Branch가 main 이 아님: {s.Branch}");
            if (s.Ahead != 1 || s.Behind != 1) throw new InvalidOperationException($"앞/뒤 Commit 수가 다름: ↑{s.Ahead} ↓{s.Behind}");
            if (view.LocalBranchCountForTest != 3) throw new InvalidOperationException($"사이드바 Branch 수가 다름: {view.LocalBranchCountForTest}");
            if (view.StashCountForTest != 1) throw new InvalidOperationException($"Stash 수가 다름: {view.StashCountForTest}");
            if (!s.Unstaged.Any(f => f.Path == "src/Inspection/Calibration.cs" && f.Kind == ChangeKind.Untracked))
                throw new InvalidOperationException("새 파일이 변경 목록에 없음");
            if (!s.Staged.Any(f => f.Path == "docs/사용법.md")) throw new InvalidOperationException("한글 파일 이름이 Stage 목록에 없음");

            // ---------- 변경사항: 줄 하나만 올리기 ----------
            var changes = view.ChangesForTest;
            view.ShowChanges();
            changes.SelectForTest("src/Inspection/Recipe.cs", staged: false);
            await Settle();
            Save(w, dir, "02-changes.png");
            // 커밋 설명 칸 (v0.6): 처음 120 (창이 낮으면 파일 목록 자리를 남기고 줄어듦)
            Layout.AppendLine($"[02-changes] size description {changes.DescriptionHeightForTest:0}");
            if (changes.DescriptionHeightForTest < 64 || changes.DescriptionHeightForTest > 121)
                throw new InvalidOperationException($"Commit 설명 칸 높이가 이상함: {changes.DescriptionHeightForTest}");

            // 목록 이어쓰기 (커밋 설명·PR 글쓰기 칸 공통): \r\n 이 섞여 있어도 되고, Ctrl+Z 한 번에 되돌아감
            // 원래: 화면 밖에 만든 TextBox 로 확인 -> 그 상자는 되돌리기 기록이 안 남아서 실제 커밋 설명 칸으로 확인
            var probe = changes.DescriptionBoxForTest;
            probe.Text = "고친 것\r\n- 상수로 뺌";
            probe.Focus();
            probe.CaretIndex = probe.Text.Length;
            if (!MarkdownEditor.TryContinueList(probe) || probe.Text != "고친 것\n- 상수로 뺌\n- " || probe.CaretIndex != probe.Text.Length)
                throw new InvalidOperationException($"목록 이어쓰기가 다름: '{probe.Text.Replace("\n", "\\n").Replace("\r", "\\r")}' 커서 {probe.CaretIndex}");
            bool canUndo = probe.CanUndo;
            probe.Undo();
            if (probe.Text != "고친 것\r\n- 상수로 뺌")
                throw new InvalidOperationException($"목록 이어쓰기를 Ctrl+Z 한 번에 못 되돌림 (CanUndo {canUndo}): " + probe.Text.Replace("\n", "\\n").Replace("\r", "\\r"));
            probe.Text = "";
            var diff = changes.DiffViewForTest;
            if (diff.RowCount < 6) throw new InvalidOperationException($"diff 줄이 너무 적음: {diff.RowCount}");
            bool picked = false;
            diff.SelectRowsForTest(r =>
            {
                if (picked || r.Kind != DiffLineKind.Added) return false;
                picked = true;
                return true;
            });
            if (!diff.IsSelectionBarShown) throw new InvalidOperationException("줄을 골라도 선택 막대가 안 뜸");
            await diff.StageSelectedForTest();
            await view.RefreshAsync(full: false);
            await Settle();
            s = view.Status;
            if (!s.Staged.Any(f => f.Path == "src/Inspection/Recipe.cs") || !s.Unstaged.Any(f => f.Path == "src/Inspection/Recipe.cs"))
                throw new InvalidOperationException("줄 하나만 올렸는데 파일이 Stage/변경 양쪽에 없음");
            changes.SelectForTest("src/Inspection/Recipe.cs", staged: true);
            await Settle();
            Save(w, dir, "03-staged-line.png");
            var stagedText = (await view.Repo.Git.RunAsync(repoDir, "diff", "--cached", "--numstat", "--", "src/Inspection/Recipe.cs")).Output.Trim();
            if (!stagedText.StartsWith("1\t0")) throw new InvalidOperationException($"Stage된 줄 수가 다름: {stagedText}");

            // ---------- 커밋 ----------
            var before = view.Status.HeadSha;
            changes.SetMessageForTest("레시피 기본값 수정", "줄 단위로 고른 것만 Commit");
            if (!changes.CommitButtonTextForTest.StartsWith("Commit")) throw new InvalidOperationException($"Commit 버튼 글자: {changes.CommitButtonTextForTest}");
            if (!await changes.CommitAsync()) throw new InvalidOperationException("Commit 실패");
            await Settle();
            if (view.Status.HeadSha == before) throw new InvalidOperationException("Commit했는데 HEAD 가 그대로");
            var last = (await view.Repo.GetLogAsync(1, allBranches: false))[0];
            if (last.Subject != "레시피 기본값 수정") throw new InvalidOperationException($"마지막 Commit 제목이 다름: {last.Subject}");
            if (view.Status.Ahead != 2) throw new InvalidOperationException($"Commit 뒤 앞선 Commit 수가 다름: {view.Status.Ahead}");

            // ---------- 히스토리 ----------
            view.ShowHistory();
            await Settle();
            var history = view.HistoryForTest;
            if (history.RowCountForTest < 12) throw new InvalidOperationException($"History 줄 수가 적음: {history.RowCountForTest}");
            var mergeSha = (await view.Repo.Git.RunAsync(repoDir, "log", "--merges", "-1", "--format=%H", "main")).Output.Trim();
            if (!history.SelectCommit(mergeSha)) throw new InvalidOperationException("Merge Commit을 목록에서 못 찾음");
            await Settle();
            if (history.FileCountForTest == 0) throw new InvalidOperationException("Merge Commit의 파일 목록이 비어 있음");
            Save(w, dir, "04-history.png");

            history.SearchForTest("재시도");
            await Settle();
            if (history.ShownRowCountForTest is 0 || history.ShownRowCountForTest >= history.RowCountForTest)
                throw new InvalidOperationException($"검색 결과 수가 이상함: {history.ShownRowCountForTest}/{history.RowCountForTest}");
            Save(w, dir, "05-history-search.png");
            history.SearchForTest("");
            await Settle();
            if (history.ShownRowCountForTest != history.RowCountForTest) throw new InvalidOperationException("검색어를 지워도 전체 목록으로 안 돌아옴");

            // ---------- 테마 ----------
            ThemeManager.Apply("rika", dark: true);
            await Settle();
            Save(w, dir, "06-history-dark.png");
            ThemeManager.Apply("mion", dark: false);
            view.ShowChanges();
            changes.SelectForTest("src/Inspection/Recipe.cs", staged: false);
            await Settle();
            Save(w, dir, "07-changes-mion.png");
            ThemeManager.Apply("satoko", dark: true);
            await Settle();
            Save(w, dir, "08-changes-satoko-dark.png");
            ThemeManager.Apply(ThemeManager.DefaultKey, dark: false);
            await Settle();

            // ---------- Pull (v0.7 큰 창): 먼저 Fetch -> Commit 타임라인(누르면 펼침) + 파일 탭 + Merge/Rebase -> Pull / Push ----------
            // 원래(v0.6): 560 너비 시트에 받을 Commit 한 줄씩. 그 전엔 바로 git pull
            // 원격에 다른 사람 Commit 2개 더 (본문 있는 것, 파일 여러 개) -> 받을 Commit 3개
            var peer = Path.Combine(root, "other");
            await Git(peer, "config", "user.name", "Dev Park");
            await Git(peer, "config", "user.email", "park@example.com");
            Write(peer, "src/Inspection/Export.cs", "namespace Inspection;\n\npublic static class Export\n{\n    public static string ToJson(Result r) => System.Text.Json.JsonSerializer.Serialize(Format.Round(r));\n}\n");
            Write(peer, "src/Inspection/Format.cs", "namespace Inspection;\n\npublic static class Format\n{\n    public const int Digits = 3;\n\n    public static Result Round(Result r) => r with { Value = System.Math.Round(r.Value, Digits) };\n}\n");
            await CommitAt(peer, "검사 결과 소수 3자리로 통일\n\n- JSON 으로 쓸 때 반올림 (Format.Round)\n- 화면 값과 파일 값이 달랐던 문제 (CAS-14)", DateTime.Now.AddMinutes(-52));
            await Git(peer, "config", "user.name", "Dev Lee");
            await Git(peer, "config", "user.email", "lee@example.com");
            Write(peer, "src/Inspection/Ros.cs", "namespace Inspection;\n\npublic static class Ros\n{\n    public static bool WaitConfirmed(int timeoutMs = 3000) => true;\n}\n");
            Write(peer, "src/Inspection/Log.cs", "namespace Inspection;\n\npublic static class Log\n{\n    public static void Write(string text) => System.Console.WriteLine($\"{System.DateTime.Now:HH:mm:ss.fff} {text}\");\n}\n");
            Write(peer, "docs/설치.md", "# 설치\n\n설치 파일을 실행\nSPC+ 전송은 ROS 확정 뒤에 됨\n");
            await CommitAt(peer, "SPC+ 를 ROS 확정 뒤에 전송\n\nROS 확정 신호를 받은 다음에만 SPC+ 로 올림.\n확정 전에 올리면 재검사 결과가 덮어써지던 문제를 막음.\n\n- Ros.cs: 확정 신호 기다리기 (최대 3초)\n- Log.cs: 보낸 시각을 밀리초까지 남김", DateTime.Now.AddMinutes(-18));
            await Git(peer, "push", "-q", "origin", "main");

            int aheadBeforePull = view.Status.Ahead;
            var pullTask = view.PullAsync();
            await WaitUntil(() => w.IsSheetOpen, "Pull 창이 안 뜸");
            await Settle();
            if (w.CurrentSheetForTest is not { Large: true, Fill: CommitTimeline incomingView })
                throw new InvalidOperationException("Pull 창이 큰 창(Commit 타임라인)이 아님: " + w.SheetTextForTest);
            if (incomingView.ItemCountForTest != 3) throw new InvalidOperationException($"받을 Commit 수가 다름: {incomingView.ItemCountForTest}");
            if (incomingView.OpenIndexForTest != -1) throw new InvalidOperationException("Commit 이 여러 개인데 처음부터 펼쳐져 있음");
            if (aheadBeforePull > 0 && !w.SheetTextForTest.Contains("Rebase")) throw new InvalidOperationException("갈라졌는데 Merge/Rebase 고르기가 없음");
            Layout.AppendLine($"[09a-pull-preview] size row {incomingView.RowSizeForTest(1)}");
            if (incomingView.RowHeightForTest(1) > 46) throw new InvalidOperationException("접힌 Commit 줄이 너무 높음: " + incomingView.RowSizeForTest(1));
            Save(w, dir, "09a-pull-preview.png");
            await incomingView.OpenForTestAsync(0);
            await Settle();
            var opened = incomingView.OpenDetailTextForTest;
            if (!opened.Contains("ROS 확정 신호를 받은 다음에만")) throw new InvalidOperationException("펼친 Commit 에 메시지 본문이 없음: " + opened);
            if (!opened.Contains("Dev Lee")) throw new InvalidOperationException("펼친 Commit 에 작성자가 없음: " + opened);
            if (incomingView.OpenDetailRowCountForTest < 7) throw new InvalidOperationException($"펼친 Commit 에 바뀐 파일 3개가 다 안 보임: 줄 {incomingView.OpenDetailRowCountForTest}");
            Save(w, dir, "09a2-pull-commit-open.png");
            await incomingView.OpenForTestAsync(1);   // 다른 Commit 을 누르면 먼저 것은 접힘
            await Settle();
            if (incomingView.OpenIndexForTest != 1) throw new InvalidOperationException($"다른 Commit 을 눌렀는데 펼친 곳이 다름: {incomingView.OpenIndexForTest}");
            incomingView.ShowFilesForTest();
            await Settle();
            Save(w, dir, "09a3-pull-files.png");
            incomingView.ShowCommitsForTest();
            if (incomingView.IsFilesShownForTest) throw new InvalidOperationException("Commit 탭을 눌렀는데 파일 목록이 그대로");
            ThemeManager.Apply("rika", dark: true);
            await Settle();
            Save(w, dir, "09a4-pull-dark.png");
            ThemeManager.Apply(ThemeManager.DefaultKey, dark: false);
            await Settle();
            await w.ConfirmSheetForTest();
            await pullTask;
            await Settle();
            if (view.Status.Behind != 0) throw new InvalidOperationException($"Pull 했는데 뒤처진 Commit이 남음: {view.Status.Behind}");
            if (view.Status.Unstaged.Count == 0) throw new InvalidOperationException("Pull 하고 나서 작업 중인 변경이 사라짐");
            // Push 도 같은 큰 창: 올라갈 Commit 을 펼쳐 봄 -> Push
            int aheadBeforePush = view.Status.Ahead;
            var pushTask = view.PushAsync(preview: true);
            await Settle();
            if (w.CurrentSheetForTest is not { Large: true, Fill: CommitTimeline outgoingView })
                throw new InvalidOperationException("Push 창이 큰 창(Commit 타임라인)이 아님");
            int recipeRow = Enumerable.Range(0, outgoingView.ItemCountForTest).FirstOrDefault(i => outgoingView.SubjectForTest(i) == "레시피 기본값 수정", -1);
            if (recipeRow < 0) throw new InvalidOperationException("Push 창에 올라갈 Commit '레시피 기본값 수정' 이 없음");
            await outgoingView.OpenForTestAsync(recipeRow);
            await Settle();
            Save(w, dir, "09-push-preview.png");
            await w.ConfirmSheetForTest();
            await pushTask;
            await Settle();
            if (aheadBeforePush < 1) throw new InvalidOperationException("Push 전에 앞선 Commit이 없음");
            if (view.Status.Ahead != 0) throw new InvalidOperationException($"Push 했는데 앞선 Commit이 남음: {view.Status.Ahead}");

            // ---------- 자동 페치: 다른 사람이 원격에 올림 -> 뒤에서 페치 -> ↓1 + 새 커밋 알림 -> 풀 ----------
            var other = Path.Combine(root, "other");
            await Git(other, "pull", "-q", "--no-rebase", "origin", "main");
            Write(other, "docs/설치.md", "# 설치\n\n설치 파일을 실행\n관리자 권한은 필요 없음\n");
            await CommitAt(other, "설치 문서 보강", DateTime.Now.AddMinutes(-3));
            await Git(other, "push", "-q", "origin", "main");
            await view.AutoFetchNowForTestAsync();
            await Settle();
            if (view.Status.Behind != 1) throw new InvalidOperationException($"자동 Fetch 뒤 받을 Commit 수가 다름: ↓{view.Status.Behind}");
            if (view.Status.Unstaged.Count == 0) throw new InvalidOperationException("자동 Fetch가 작업 중인 변경을 건드림");
            if (!w.ToastTitlesForTest.Any(t => t.Contains("새 Commit 1개")))
                throw new InvalidOperationException("새 Commit 알림이 안 뜸: " + string.Join(" / ", w.ToastTitlesForTest));
            if (view.FetchAgeForTest != "방금 확인") throw new InvalidOperationException($"마지막 확인 표시가 다름: '{view.FetchAgeForTest}'");
            // v3.2: 보이는 제목은 캐릭터 말투, 숫자·Branch 는 그대로 (Tag 는 원래 제목이라 위 점검이 그대로 맞음)
            if (!w.ToastTextsForTest.Contains(KshVoice.Say("source.newCommits", "origin/main", 1)))
                throw new InvalidOperationException("새 Commit 알림이 캐릭터 말투가 아님: " + string.Join(" / ", w.ToastTextsForTest));
            Save(w, dir, "09b-auto-fetch.png");
            await view.PullAsync(preview: false);   // 미리보기 끈 흐름 (바로 git pull)
            await Settle();
            if (view.Status.Behind != 0) throw new InvalidOperationException($"자동 Fetch 뒤 Pull 했는데 뒤처짐이 남음: {view.Status.Behind}");

            // ---------- PR (Bitbucket 주소를 흉내 낸 원격. 인터넷은 안 씀) ----------
            await Git(repoDir, "remote", "add", "bitbucket", "https://bitbucket.org/hinamizawa/inspection-app.git");
            await Git(repoDir, "update-ref", "refs/remotes/bitbucket/main", "refs/heads/main");
            await Git(repoDir, "update-ref", "refs/remotes/bitbucket/develop", "refs/heads/main");
            await Git(repoDir, "branch", "feature/CAS-12-spc-upload", "feature/spc-upload");
            await view.RefreshAsync(full: true);
            if (view.Host?.Kind != HostKind.BitbucketCloud || view.HostRemote != "bitbucket")
                throw new InvalidOperationException($"PR 서비스를 못 알아봄: {view.Host?.Kind} {view.HostRemote}");
            view.SetPullRequestsForTest(new List<PullRequestInfo>
            {
                new(14, "CAS-11 그랩 타임아웃 설정", "feature/CAS-11-grab-timeout", "develop", "Dev Lee", "", DateTimeOffset.Now.AddHours(-3), false),
                new(13, "PLC 시간 표시 수정", "fix/plc-time", "main", "Dev Kim", "", DateTimeOffset.Now.AddDays(-1), true),
            });
            if (view.PullRequestCountForTest != 2) throw new InvalidOperationException($"사이드바 PR 수가 다름: {view.PullRequestCountForTest}");
            var prTask = view.CreatePullRequestAsync("feature/CAS-12-spc-upload");
            await Settle();
            if (!view.IsPrSheetOpenForTest) throw new InvalidOperationException("PR 시트가 안 뜸");
            Save(w, dir, "10-pr-sheet.png");
            w.ScrollSheetToEndForTest();
            await Settle();
            Save(w, dir, "10b-pr-sheet-login.png");
            w.CancelSheetForTest();
            await prTask;
            if (RepoView.TitleFromBranch("feature/CAS-12-spc-upload") != "CAS-12 spc upload") throw new InvalidOperationException("Branch 이름으로 만든 PR 제목이 다름");

            // ---------- PR 화면: 대화 / 답글 / 승인 / 파일 / 병합 시트 (가짜 Bitbucket 서버, 인터넷 안 씀) ----------
            // 다른 사람 PC 에서 PR 브랜치 둘을 만들어 bitbucket/* 로 가져옴: #14 는 깨끗, #13 은 main 과 충돌
            await Git(other, "fetch", "-q", "origin");
            await Git(other, "switch", "-q", "-c", "feature/CAS-11-grab-timeout", "origin/main");
            Write(other, "src/Inspection/Grabber.cs", "namespace Inspection;\n\npublic sealed class Grabber\n{\n    public int Retry { get; set; } = 3;\n    public int RetryDelayMs { get; set; } = 200;\n    public int TimeoutMs { get; set; } = 3000;\n}\n");
            await CommitAt(other, "그랩 타임아웃 설정 추가", DateTime.Now.AddHours(-5));
            Write(other, "docs/그랩.md", "# 그랩\n\n- 타임아웃 기본 3초\n- 다시 시도 2번\n");
            await CommitAt(other, "그랩 타임아웃 문서", DateTime.Now.AddHours(-4));
            await Git(other, "switch", "-q", "-c", "fix/plc-time", "origin/main");
            Write(other, "src/Inspection/Plc.cs", "namespace Inspection;\n\npublic static class Plc\n{\n    public static string Time => System.DateTime.Now.ToString(\"HH:mm:ss\");\n}\n");
            await CommitAt(other, "PLC 시간 밀리초 빼기", DateTime.Now.AddHours(-26));
            await Git(other, "switch", "-q", "-c", "snap-main", "origin/main");
            Write(other, "src/Inspection/Plc.cs", "namespace Inspection;\n\npublic static class Plc\n{\n    public static string Time => System.DateTime.Now.ToString(\"yyyy-MM-dd HH:mm:ss.fff\");\n}\n");
            await CommitAt(other, "PLC 시간에 날짜 넣기", DateTime.Now.AddHours(-20));
            await Git(other, "switch", "-q", "main");
            await Git(repoDir, "fetch", "-q", other, "+feature/CAS-11-grab-timeout:refs/remotes/bitbucket/feature/CAS-11-grab-timeout",
                "+fix/plc-time:refs/remotes/bitbucket/fix/plc-time", "+snap-main:refs/remotes/bitbucket/main");
            async Task<string> Head(string rev) => (await App.Git!.RunAsync(repoDir, "rev-parse", rev)).Output.Trim();
            var fake = new SnapshotFakeBitbucket((await Head("refs/remotes/bitbucket/feature/CAS-11-grab-timeout"))[..12],
                (await Head("refs/remotes/bitbucket/fix/plc-time"))[..12]);
            RepoView.HttpForTest = fake;
            await view.RefreshAsync(full: true);
            view.SelectSidebarPrForTest(14);   // 사이드바에서 PR 을 누르면 PR 화면에서 열림
            await Settle();
            var review = view.ReviewForTest;
            if (!view.IsReviewShown) throw new InvalidOperationException("사이드바 PR 을 눌러도 PR 화면으로 안 감");
            await review.SelectForTest(14);
            await Settle();
            if (review.ListCountForTest != 2) throw new InvalidOperationException($"PR 화면 목록 수가 다름: {review.ListCountForTest}");
            if (review.ReviewForTest == null) throw new InvalidOperationException("PR 상세를 못 읽음: " + string.Join(" / ", fake.Calls.Select(c => c.Method + " " + c.Url)));
            if (review.CommentCountForTest != 4) throw new InvalidOperationException($"댓글 수가 다름: {review.CommentCountForTest}");
            if (review.CommitCountForTest != 2 || review.FileCountForTest != 2)
                throw new InvalidOperationException($"PR Commit/파일 수가 다름: {review.CommitCountForTest}/{review.FileCountForTest}");
            if (review.MergeCheckForTest?.Clean != true || !review.PillsForTest.Contains("충돌 없음"))
                throw new InvalidOperationException("충돌 없는 PR 인데 충돌 없음 표시가 없음: " + string.Join(", ", review.PillsForTest));
            if (review.ReviewForTest.Detail.MergeOptions.Count != 6) throw new InvalidOperationException("Merge 방식 6개를 못 읽음");
            Save(w, dir, "10c-pr-talk.png");
            if (!review.TalkTextForTest.Contains("바꾼 것") || review.TalkTextForTest.Contains("###") || review.TalkTextForTest.Contains("[x]"))
                throw new InvalidOperationException("PR 설명의 마크다운(제목/할 일)이 그대로 보임");
            var commentEditor = review.CommentEditorForTest;
            Layout.AppendLine($"[10c-pr-talk] size comment-tools {commentEditor.VisibleToolCountForTest} of 9, editor {commentEditor.ActualWidth:0}");
            if (commentEditor.VisibleToolCountForTest < 5) throw new InvalidOperationException($"댓글 칸 서식 단추가 너무 적게 보임: {commentEditor.VisibleToolCountForTest}");

            // GitHub 식 댓글 칸: 서식 단추로 만든 글 -> 미리보기
            var editor = review.CommentEditorForTest;
            review.SetCommentForTest("고친 것\n- 타임아웃을 상수 `GrabTimeoutMs` 로 뺌\n- 기본값은 **3초** 그대로");
            editor.Box.Select(0, 4);
            if (!editor.HandleKeyForTest(System.Windows.Input.Key.B, System.Windows.Input.ModifierKeys.Control) || !editor.Text.StartsWith("**고친 것**"))
                throw new InvalidOperationException("댓글 칸 Ctrl+B 가 굵게로 안 감: " + editor.Text);
            editor.ShowPreviewForTest();
            await Settle();
            Save(w, dir, "10c2-pr-comment-preview.png");
            editor.FocusEditor();
            review.SetCommentForTest("");

            // 줄 댓글에 답글 -> 서버에 parent 로 감 -> 다시 읽으면 하나 늘어남
            review.ReplyToForTest(review.ReviewForTest.Comments.First(c => c.Id == "103"));
            review.SetCommentForTest("상수로 빼서 다시 올렸음");
            await Settle();
            if (review.ReplyChipForTest.Contains("```") || !review.ReplyChipForTest.Contains("3000 은 상수로"))
                throw new InvalidOperationException("답글 칩에 코드 블록 말고 글 첫 줄이 보여야 함: " + review.ReplyChipForTest);
            Save(w, dir, "10d-pr-reply.png");
            if (!await review.SendAsync()) throw new InvalidOperationException("답글을 못 보냄");
            await Settle();
            var posted = fake.Calls.LastOrDefault(c => c.Method == "POST" && c.Url.EndsWith("/pullrequests/14/comments"));
            if (posted.Body == null || !posted.Body.Contains("\"parent\":{\"id\":103}")) throw new InvalidOperationException($"답글이 아니라 새 댓글로 감: {posted.Body}");
            if (review.CommentCountForTest != 5) throw new InvalidOperationException($"답글 단 뒤 댓글 수가 다름: {review.CommentCountForTest}");

            // 승인
            await review.ToggleApprovalAsync();
            await Settle();
            if (review.ApproveTextForTest != "승인함" || review.ReviewForTest?.Detail.ApprovedByMe != true) throw new InvalidOperationException("승인했는데 승인함으로 안 바뀜");

            // 파일 + diff
            review.ShowTabForTest("files");
            await Settle();
            if (review.DiffViewForTest.RowCount < 3) throw new InvalidOperationException($"PR 파일 diff 가 비어 있음: {review.DiffViewForTest.RowCount}");
            Save(w, dir, "10e-pr-files.png");
            review.ShowTabForTest("talk");

            // 병합 시트: 서버에서 켠 방식 6개 + 설명 + 그림 -> 스쿼시 고르고 병합
            var mergeTask = review.MergeAsync();
            await Settle();
            if (!view.IsMergeSheetOpenForTest) throw new InvalidOperationException("Merge 시트가 안 뜸");
            Save(w, dir, "10f-pr-merge.png");
            view.ToggleMergeGuideForTest();
            await Settle();
            Save(w, dir, "10f2-pr-merge-guide.png");
            view.ToggleMergeGuideForTest();
            view.ChooseMergeForTest(MergeKind.Squash);
            w.ScrollSheetToEndForTest();
            await Settle();
            Save(w, dir, "10g-pr-merge-squash.png");
            await w.ConfirmSheetForTest();
            await mergeTask;
            await Settle();
            var merged = fake.Calls.LastOrDefault(c => c.Method == "POST" && c.Url.EndsWith("/pullrequests/14/merge"));
            if (merged.Body == null || !merged.Body.Contains("\"merge_strategy\":\"squash\"")) throw new InvalidOperationException($"Squash로 Merge 요청을 안 보냄: {merged.Body}");
            if (review.ListCountForTest != 1) throw new InvalidOperationException("Merge한 PR 이 목록에 남음");
            if (!review.PillsForTest.Contains("Merge됨")) throw new InvalidOperationException("Merge한 PR 에 Merge됨 표시가 없음: " + string.Join(", ", review.PillsForTest));
            if (!w.ToastTitlesForTest.Any(t => t.Contains("#14 Merge 완료"))) throw new InvalidOperationException("Merge 알림이 안 뜸");

            // 충돌 나는 PR: 내 PC 에서 미리 합쳐 보고 충돌 파일을 알려줌
            await review.SelectForTest(13);
            await Settle();
            if (review.MergeCheckForTest is not { Clean: false } c13 || !c13.Conflicts.Contains("src/Inspection/Plc.cs"))
                throw new InvalidOperationException("충돌 나는 PR 인데 충돌을 못 찾음");
            var conflictMerge = review.MergeAsync();
            await Settle();
            Save(w, dir, "10h-pr-conflict.png");

            // 시트의 [내 PC 에서 충돌 풀기]: 작업 중 변경은 스태시 -> fix/plc-time 으로 -> bitbucket/main 병합 -> 3단 화면
            var prev = (Branch: view.Status.Branch, Changes: view.Status.Unstaged.Count, Staged: view.Status.Staged.Count, Stashes: view.StashCountForTest);
            view.ResolveFromMergeSheetForTest();
            await conflictMerge;
            await Settle();
            if (!w.IsSheetOpen) throw new InvalidOperationException("PR 충돌을 내 PC 에서 풀기 시트가 안 뜸");
            Save(w, dir, "10i-pr-resolve-sheet.png");
            await w.ConfirmSheetForTest();
            await view.PrResolveTask;
            var mv = view.MergeViewForTest;
            for (int i = 0; i < 60 && !mv.IsLoadedForTest; i++) await Task.Delay(50);
            await Settle();
            if (view.Status.Branch != "fix/plc-time") throw new InvalidOperationException($"PR 보내는 Branch로 안 바뀜: {view.Status.Branch}");
            if (!mv.IsOpen || !mv.IsLoadedForTest) throw new InvalidOperationException("PR 충돌 풀기에서 3단 화면이 안 열림");
            if (mv.SidesForTest != "fix/plc-time|bitbucket/main") throw new InvalidOperationException($"충돌 양쪽 이름이 다름: {mv.SidesForTest}");
            if (mv.ConflictCountForTest != 1) throw new InvalidOperationException($"PR 충돌 수가 다름: {mv.ConflictCountForTest}");
            Save(w, dir, "10j-pr-resolve-merge.png");
            // 정리: 그만두고 원래 브랜치로, 스태시 꺼내기
            await mv.CloseAsync(ask: false);
            await view.AbortForTest();
            await Git(repoDir, "switch", "-q", prev.Branch!);
            await Git(repoDir, "stash", "pop", "-q", "--index");
            await Git(repoDir, "branch", "-D", "fix/plc-time");
            await view.RefreshAsync(full: true);
            if (view.Status.Unstaged.Count != prev.Changes || view.Status.Staged.Count != prev.Staged || view.StashCountForTest != prev.Stashes)
                throw new InvalidOperationException($"PR 충돌 풀기 정리 뒤 작업 상태가 다름: 변경 {view.Status.Unstaged.Count}, Stash {view.StashCountForTest}");
            RepoView.HttpForTest = null;
            await Git(repoDir, "remote", "remove", "bitbucket");
            await Git(repoDir, "branch", "-D", "feature/CAS-12-spc-upload");
            await view.RefreshAsync(full: true);
            if (view.Host != null) throw new InvalidOperationException("Remote를 지웠는데 PR 서비스가 남음");

            // ---------- 시트 ----------
            var sheetTask = view.NewBranchAsync(null, null);
            await Settle();
            if (!w.IsSheetOpen) throw new InvalidOperationException("새 Branch 시트가 안 뜸");
            Save(w, dir, "11-sheet-new-branch.png");
            w.CancelSheetForTest();
            await sheetTask;

            // ---------- 충돌: 병합 -> 상태 띠 -> 그만두기 ----------
            // README 만 커밋 (작업 중인 다른 변경은 그대로 둠)
            await Git(repoDir, "switch", "-q", "-c", "side");
            Write(repoDir, "README.md", "# Inspection App (side)\n\n검사 프로그램\n");
            await Git(repoDir, "commit", "-q", "-m", "README 제목 바꿈 (side)", "--", "README.md");
            await Git(repoDir, "switch", "-q", "main");
            Write(repoDir, "README.md", "# Inspection App (main)\n\n검사 프로그램\n");
            await Git(repoDir, "commit", "-q", "-m", "README 제목 바꿈 (main)", "--", "README.md");
            await view.RefreshAsync(full: true);
            int changesBefore = view.Status.Unstaged.Count;
            if (await view.MergeForTest("side")) throw new InvalidOperationException("충돌이 나야 하는데 Merge가 됨");
            await Settle();
            s = view.Status;
            if (s.State != RepoState.Merging || s.Conflicted.Count != 1) throw new InvalidOperationException($"충돌 상태가 다름: {s.State}, 충돌 {s.Conflicted.Count}");
            if (!view.IsBannerShownForTest || view.BannerTitleForTest != "Merge 중") throw new InvalidOperationException("Merge 중 띠가 안 보임");
            if (s.Staged.Count != 0) throw new InvalidOperationException($"README 말고 다른 파일이 Merge에 끼어듦: {string.Join(", ", s.Staged.Select(f => f.Path))}");
            Save(w, dir, "12-conflict.png");
            await view.AbortForTest();
            await Settle();
            if (view.Status.State != RepoState.Clean || view.IsBannerShownForTest) throw new InvalidOperationException("Merge 그만두기 뒤에도 Merge 중");
            if (view.Status.Unstaged.Count != changesBefore) throw new InvalidOperationException("Merge를 그만뒀는데 작업 중이던 변경이 달라짐");

            // ---------- 충돌 풀기 (3단): 자동으로 합칠 곳 2 + 충돌 2 -> 고르고 저장 -> 이어가기 ----------
            static string PlcClient(string port, string timeout, string name, string extra) =>
                "namespace Inspection;\n\npublic sealed class PlcClient\n{\n" +
                $"    public int Port {{ get; set; }} = {port};\n" +
                "    public string Host { get; set; } = \"192.168.0.10\";\n\n" +
                $"    public int TimeoutMs {{ get; set; }} = {timeout};\n" +
                "    public int Retry { get; set; } = 2;\n\n" +
                "    public void Connect()\n    {\n        // 연결\n        Log(\"connect\");\n    }\n\n" +
                "    public void Close()\n    {\n        Log(\"close\");\n    }\n\n" +
                $"    public string Name => \"{name}\";\n\n" +
                "    private static void Log(string text) => System.Console.WriteLine(text);\n" + extra + "}\n";
            const string plc = "src/Inspection/PlcClient.cs";
            Write(repoDir, plc, PlcClient("502", "1000", "PLC", ""));
            await Git(repoDir, "add", plc);
            await Git(repoDir, "commit", "-q", "-m", "PLC 클라이언트", "--", plc);
            await Git(repoDir, "switch", "-q", "-c", "feature/plc-retry");
            Write(repoDir, plc, PlcClient("5020", "1000", "PLC-B", "\n    public bool Ping() => true;\n"));
            await Git(repoDir, "commit", "-q", "-m", "PLC 포트, 핑 추가 (feature)", "--", plc);
            await Git(repoDir, "switch", "-q", "main");
            Write(repoDir, plc, PlcClient("5021", "3000", "PLC-A", ""));
            await Git(repoDir, "commit", "-q", "-m", "PLC 포트, 타임아웃 (main)", "--", plc);
            await view.RefreshAsync(full: true);
            if (await view.MergeForTest("feature/plc-retry")) throw new InvalidOperationException("충돌이 나야 하는데 Merge가 됨 (3단)");
            await Settle();
            var plcFile = view.Status.Conflicted.SingleOrDefault() ?? throw new InvalidOperationException("PlcClient.cs 충돌이 없음");
            if (view.BannerPrimaryForTest != "충돌 풀기") throw new InvalidOperationException($"띠 주 버튼이 충돌 풀기가 아님: {view.BannerPrimaryForTest}");
            view.ShowConflict(plcFile);
            await Settle();
            var changesView = view.ChangesForTest;
            if (!changesView.IsConflictCardShownForTest) throw new InvalidOperationException("충돌 파일을 골랐는데 요약 카드가 안 보임");
            if (!changesView.ConflictCardTextForTest.Contains("충돌 2곳")) throw new InvalidOperationException("요약 카드 충돌 수가 다름: " + changesView.ConflictCardTextForTest);
            Save(w, dir, "12b-conflict-card.png");

            await view.OpenMergeAsync(plcFile);
            var merge3 = view.MergeViewForTest;
            for (int i = 0; i < 60 && !merge3.IsLoadedForTest; i++) await Task.Delay(50);
            await Settle();
            if (!merge3.IsOpen || merge3.ConflictCountForTest != 2) throw new InvalidOperationException($"3단 화면 충돌 수가 다름: {merge3.ConflictCountForTest}");
            if (merge3.AutoCountForTest != 2) throw new InvalidOperationException($"자동으로 합친 곳 수가 다름: {merge3.AutoCountForTest}");
            if (merge3.SidesForTest != "main|feature/plc-retry") throw new InvalidOperationException($"3단 양쪽 이름이 다름: {merge3.SidesForTest}");
            if (Math.Abs(merge3.ResultLineHeightForTest - 20) > 0.6) throw new InvalidOperationException($"결과 칸 줄 높이가 양옆과 다름: {merge3.ResultLineHeightForTest} ({merge3.LineDiagForTest})");
            Save(w, dir, "12c-merge.png");
            merge3.TakeForTest(0, ours: true);                 // Port: main
            merge3.TakeForTest(1, ours: false);                // Name: feature 다음에
            merge3.TakeForTest(1, ours: true);                 //       main 도 이어 붙임
            merge3.GoForTest(1);
            await Settle();
            if (merge3.LeftForTest != 0 || merge3.SaveTextForTest != "저장하고 해결됨 표시") throw new InvalidOperationException($"다 골랐는데 남은 충돌 {merge3.LeftForTest}, 단추 '{merge3.SaveTextForTest}'");
            Save(w, dir, "12d-merge-picked.png");
            ThemeManager.Apply("satoko", dark: true);
            await Settle();
            Save(w, dir, "12e-merge-dark.png");
            ThemeManager.Apply(ThemeManager.DefaultKey, dark: false);
            var expected = PlcClient("5021", "3000", "PLC-B", "\n    public bool Ping() => true;\n")
                .Replace("    public string Name => \"PLC-B\";\n", "    public string Name => \"PLC-B\";\n    public string Name => \"PLC-A\";\n");
            if (merge3.ResultForTest + "\n" != expected) throw new InvalidOperationException("3단 결과가 고른 것과 다름:\n" + merge3.ResultForTest);
            await merge3.SaveForTest();
            await Settle();
            if (merge3.IsOpen) throw new InvalidOperationException("저장했는데 3단 화면이 안 닫힘");
            if (view.Status.Conflicted.Count != 0) throw new InvalidOperationException("저장했는데 해결됨으로 안 됨");
            if (File.ReadAllText(Path.Combine(repoDir, plc)).Replace("\r\n", "\n") != expected) throw new InvalidOperationException("저장한 파일 내용이 다름");
            if (!w.ToastTitlesForTest.Any(t => t.Contains("충돌을 다 풀었음"))) throw new InvalidOperationException("다 풀었다는 알림이 안 뜸");
            if (view.BannerPrimaryForTest != "이어가기 (Merge Commit)") throw new InvalidOperationException($"다 풀었는데 띠 주 버튼이 이어가기가 아님: {view.BannerPrimaryForTest}");
            await view.ContinueOperationAsync();
            await Settle();
            if (view.Status.State != RepoState.Clean) throw new InvalidOperationException("이어가기 뒤에도 Merge 중");
            if (view.Status.Unstaged.Count != changesBefore) throw new InvalidOperationException("충돌 풀기 뒤 작업 중이던 변경이 달라짐");

            // ---------- 저장소를 모아 둔 폴더 열기 -> 안의 저장소 고르기 ----------
            var projects = Path.Combine(root, "Project");
            foreach (var name in new[] { "CAS.Vision", "CAS.Ui", "tools/Deploy" })
            {
                var d = Path.Combine(projects, name.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(d);
                await Git(d, "init", "-q", "--initial-branch=main");
                await Git(d, "config", "user.name", "Dev Kim");
                await Git(d, "config", "user.email", "kim@example.com");
                Write(d, "README.md", $"# {Path.GetFileName(d)}\n");
                await CommitAt(d, "시작", DateTime.Today.AddDays(-2));
            }
            int tabsBefore = w.Tabs.Count;
            var scanTask = w.OpenRepoAsync(projects);
            await Settle();
            if (!w.IsScanSheetOpenForTest) throw new InvalidOperationException("폴더 안 저장소 고르기 시트가 안 뜸");
            Save(w, dir, "13-open-folder.png");
            await w.ConfirmSheetForTest();
            await scanTask;
            await Settle();
            if (w.Tabs.Count != tabsBefore + 3) throw new InvalidOperationException($"폴더 안 저장소가 탭으로 안 열림: {w.Tabs.Count - tabsBefore}개");
            foreach (var t in w.Tabs.Where(t => t.Repo.Root.StartsWith(projects, StringComparison.OrdinalIgnoreCase)).ToList()) w.CloseTab(t);
            w.Activate(view);
            await Settle();

            // ---------- 설정, 첫 화면(최근 목록) ----------
            var settings = w.ShowSettings();
            await Settle();
            if (settings.CurrentTab != "general") throw new InvalidOperationException("설정이 일반 탭으로 안 열림");
            if (!w.SheetTextForTest.Contains($"{App.Git!.GitPath} · {App.GitVersion}")) throw new InvalidOperationException("설정에 git 위치·버전이 없음");
            Save(w, dir, "14-settings.png");
            w.ScrollSheetToEndForTest();
            await Settle();
            Save(w, dir, "14b-settings-general-end.png");
            settings.ShowTab("theme");
            await Settle();
            if (settings.CurrentTab != "theme") throw new InvalidOperationException("테마 탭으로 안 바뀜");
            // v3.0: 쓰르라미 울 적에 5 + 걸즈 밴드 크라이 5, 작품별 두 줄
            if (ThemeManager.All.Count != 10 || ThemePalette.SeriesOrder.Any(series => ThemeManager.All.Count(t => t.Series == series) != 5))
                throw new InvalidOperationException("캐릭터 테마가 작품별 5명씩 10명이 아님");
            if (!ThemePalette.SeriesOrder.All(series => w.SheetTextForTest.Contains(series))) throw new InvalidOperationException("테마 탭에 작품 이름이 없음");
            Save(w, dir, "14c0-settings-theme-top.png");
            w.ScrollSheetToEndForTest();
            await Settle();
            Save(w, dir, "14c-settings-theme.png");
            settings.Choose("rika");
            if (ThemeManager.Current.Key != "rika" || AppSettings.Current.Theme != "rika") throw new InvalidOperationException("테마 탭에서 캐릭터를 골라도 안 바뀜");
            // v3.0: KSH Client 가 보낸 테마 편지 -> 켜져 있는 앱이 바로 바꾸고 저장, 편지는 지움 (설정 화면도 같이 바뀜)
            ThemeRequest.Write(ThemeRequest.Source, "momoka", false);
            for (int waited = 0; waited < 40 && (ThemeManager.Current.Key != "momoka" || File.Exists(ThemeRequest.PathFor(ThemeRequest.Source))); waited++)
                await Task.Delay(100);
            await Settle();
            if (ThemeManager.Current.Key != "momoka" || AppSettings.Current.Theme != "momoka" || ThemeManager.IsDark
                || File.Exists(ThemeRequest.PathFor(ThemeRequest.Source)))
                throw new InvalidOperationException("KSH Client 테마 편지(모모카)를 받아도 안 바뀌거나 편지가 남음");
            if (settings.VoiceDetailForTest != $"“{KshVoice.Sample("momoka")}”")
                throw new InvalidOperationException("캐릭터 말투 줄이 모모카 한 마디가 아님: " + settings.VoiceDetailForTest);
            Save(w, dir, "14d-theme-from-client.png");
            settings.Choose(ThemeManager.DefaultKey);
            w.CancelSheetForTest();
            await Settle();
            w.ShowWelcome();
            await Settle();
            Save(w, dir, "15-welcome-recent.png");

            // ---------- v3.0: 새 버전 알약 + 처음 한 번 알림 ----------
            var updateCache = KshUpdate.CachePath;
            KshUpdate.CachePath = Path.Combine(root, "update-check.json");
            if (!KshUpdate.FirstNotice("KSHSource", "9.9.9") || KshUpdate.FirstNotice("KSHSource", "9.9.9"))
                throw new InvalidOperationException("새 버전 알림이 버전마다 한 번만이 아님");
            if (!KshUpdate.IsNewer("3.0.10", "3.0.9") || KshUpdate.IsNewer("3.0.0", "3.0.0+abc1234")) throw new InvalidOperationException("새 버전 비교 규칙이 다름");
            w.ClearToastsForTest();
            w.ShowUpdate("9.9.9");
            w.ShowUpdateToast("9.9.9");
            await Settle();
            if (w.UpdateButton.Visibility != Visibility.Visible || !w.ToastTitlesForTest.Any(t => t.Contains("KSH Source 9.9.9")))
                throw new InvalidOperationException("새 버전 알약이나 알림이 안 보임");
            if (!w.ToastTextsForTest.Contains(KshVoice.Line("hanyu", "update.title", "KSH Source 9.9.9")))
                throw new InvalidOperationException("새 버전 알림이 하뉴 말투가 아님: " + string.Join(" / ", w.ToastTextsForTest));
            Save(w, dir, "15b-update.png");
            w.ClearToastsForTest();

            // ---------- v3.2: 캐릭터 말투 끄기 -> v3.1 글자 그대로, 다시 켜기 ----------
            var voiceSettings = w.ShowSettings("theme");
            await Settle();
            voiceSettings.SetVoice(false);
            if (KshVoice.Enabled || AppSettings.Current.Voice || voiceSettings.VoiceDetailForTest.StartsWith('“'))
                throw new InvalidOperationException("캐릭터 말투를 꺼도 안 꺼짐");
            w.ScrollSheetToEndForTest();
            await Settle();
            Save(w, dir, "15c-voice-off.png");
            w.CancelSheetForTest();
            w.ShowUpdateToast("9.9.9");
            await Settle();
            if (!w.ToastTextsForTest.Contains("KSH Source 9.9.9 이 나왔음")) throw new InvalidOperationException("말투를 꺼도 알림이 원래 글자가 아님: " + string.Join(" / ", w.ToastTextsForTest));
            w.ShowWelcome();
            await Settle();
            if (w.Welcome.SubtitleForTest is not ("저장소를 열어서 시작" or "최근 저장소를 고르거나 새로 열기"))
                throw new InvalidOperationException("말투를 꺼도 첫 화면 한 줄이 원래 글자가 아님: " + w.Welcome.SubtitleForTest);
            w.ClearToastsForTest();
            w.ShowSettings("theme").SetVoice(true);
            w.CancelSheetForTest();
            if (!KshVoice.Enabled || !AppSettings.Current.Voice || w.Welcome.SubtitleForTest is "저장소를 열어서 시작" or "최근 저장소를 고르거나 새로 열기")
                throw new InvalidOperationException("캐릭터 말투를 다시 켜도 첫 화면이 그대로");

            // ---------- v3.3: 안내 글 전체 캐릭터 말투 (git 오류 알림 제목·풀이 + 위험한 확인 창, 경고 낱말은 남음) ----------
            if (w.Tabs.Count > 0) w.Activate(w.Tabs[0]);
            var rejected = new GitResult
            {
                ExitCode = 1, OutputBytes = Array.Empty<byte>(), CommandLine = "git push origin main",
                Error = " ! [rejected]        main -> main (fetch first)\nerror: failed to push some refs",
            };
            w.ShowGitError("Push 거절됨", rejected, "Pull 하기", () => { }, KshVoice.SayOrNull("source.push.rejected"));
            _ = w.ShowSheetAsync(new Sheet(KshVoice.Say("source.ask.discard", "파일 3개"))
            {
                Message = KshVoice.Say("source.msg.discard"), PrimaryText = "버리기", Danger = true,
            });
            await Settle();
            if (!w.ToastTextsForTest.Contains(KshVoice.Line("hanyu", "source.push.rejected")) || !w.ToastTitlesForTest.Contains("Push 거절됨"))
                throw new InvalidOperationException("git 오류 알림이 하뉴 말투가 아니거나 원래 제목(Tag)이 바뀜: " + string.Join(" / ", w.ToastTextsForTest));
            if (Ui.Explain(rejected.Message) != KshVoice.Line("hanyu", "source.why.rejected"))
                throw new InvalidOperationException("git 오류 풀이가 하뉴 말투가 아님: " + Ui.Explain(rejected.Message));
            if (!w.SheetTextForTest.Contains("되돌릴 수 없")) throw new InvalidOperationException("버리기 확인 창에서 경고 낱말이 빠짐: " + w.SheetTextForTest);
            Save(w, dir, "15d-voice-guide.png");
            w.CancelSheetForTest();
            w.ClearToastsForTest();

            w.ShowUpdate(null);
            KshUpdate.CachePath = updateCache;
            await Settle();

            // ---------- 최대화: 작업 표시줄을 덮지 않고 작업 영역에 딱 맞는지 ----------
            var normalSize = (w.ActualWidth, w.ActualHeight);
            w.WindowState = WindowState.Maximized;
            await Settle();
            var (winRect, workRect, monRect) = w.WindowAndWorkAreaForTest;
            Layout.AppendLine($"[16-maximized] size window {winRect} (work {workRect}, monitor {monRect})");
            if (winRect.Left != workRect.Left || winRect.Top != workRect.Top || winRect.Right != workRect.Right || winRect.Bottom != workRect.Bottom)
                throw new InvalidOperationException($"최대화한 창이 작업 영역과 다름: 창 {winRect}, 작업 영역 {workRect}, 모니터 {monRect}");
            if (w.Root.Margin != new Thickness(0)) throw new InvalidOperationException($"최대화했는데 안쪽 여백이 남음: {w.Root.Margin}");
            w.WindowState = WindowState.Normal;
            await Settle();
            if (Math.Abs(w.ActualWidth - normalSize.ActualWidth) > 1 || Math.Abs(w.ActualHeight - normalSize.ActualHeight) > 1)
                throw new InvalidOperationException($"최대화를 풀었는데 크기가 안 돌아옴: {w.ActualWidth}x{w.ActualHeight}");

            // ---------- 설정 옮기기: v0.2 에서 리카로 저장된 설정 -> 기본(하뉴). 그 뒤에 고른 리카는 그대로 ----------
            var keepFolder = AppSettings.FolderPath;
            AppSettings.FolderPath = Path.Combine(root, "old-settings");
            Directory.CreateDirectory(AppSettings.FolderPath);
            File.WriteAllText(Path.Combine(AppSettings.FolderPath, "settings.json"), "{\"Theme\":\"rika\",\"DarkMode\":true}");
            AppSettings.Load();
            var migrated = AppSettings.Current;
            if (migrated.Theme != null || !migrated.DarkMode || migrated.DefaultsVersion != 3 || migrated.AutoFetchMinutes != 10)
                throw new InvalidOperationException($"v0.2 설정 옮기기가 다름: {migrated.Theme} {migrated.DarkMode} {migrated.DefaultsVersion} {migrated.AutoFetchMinutes}");
            migrated.Theme = "rika";
            AppSettings.Save();
            AppSettings.Load();
            if (AppSettings.Current.Theme != "rika") throw new InvalidOperationException("옮긴 뒤 고른 리카가 다시 지워짐");
            AppSettings.FolderPath = keepFolder;
            AppSettings.Load();

            File.WriteAllText(Path.Combine(dir, "layout.txt"), Layout.ToString());
            File.WriteAllText(Path.Combine(dir, "version.txt"), AppInfo.OneLine + " | git " + App.Git.GitPath);
            File.WriteAllText(Path.Combine(dir, "ok.txt"), "ok");
            foreach (var t in w.Tabs.ToList()) w.CloseTab(t);
            TryDelete(root);
            Application.Current.Shutdown(0);
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    // ---------- 예시 저장소 ----------
    // main: 시작 -> 레시피 -> JSON(v0.1.0) -> README -> [feature/grab-retry 병합] -> PLC -> 로그 정리
    // feature/spc-upload (원격에도 있음), 원격에 다른 사람 커밋 1개(뒤처짐), 내 커밋 1개(앞섬), 스태시 1개, 작업 중 변경
    private static async Task BuildRepoAsync(string root, string repo)
    {
        Directory.CreateDirectory(repo);
        await Git(repo, "init", "-q", "--initial-branch=main");
        await Git(repo, "config", "user.name", "Dev Kim");
        await Git(repo, "config", "user.email", "kim@example.com");
        await Git(repo, "config", "core.autocrlf", "false");

        Write(repo, "README.md", "# Inspection App\n\n검사 프로그램\n");
        Write(repo, "src/Inspection/Recipe.cs", RecipeV1);
        await Commit(repo, "프로젝트 시작", 20, 10);
        Write(repo, "src/Inspection/Recipe.cs", RecipeV2);
        await Commit(repo, "레시피 저장 구조 정리", 18, 14);
        Write(repo, "src/Inspection/Export.cs", "namespace Inspection;\n\npublic static class Export\n{\n    public static string ToJson(Result r) => System.Text.Json.JsonSerializer.Serialize(r);\n}\n");
        await Commit(repo, "검사 결과 JSON 내보내기", 15, 16);
        await Git(repo, "tag", "-a", "v0.1.0", "-m", "첫 배포");

        await Git(repo, "switch", "-q", "-c", "feature/grab-retry");
        Write(repo, "src/Inspection/Grabber.cs", "namespace Inspection;\n\npublic sealed class Grabber\n{\n    public int Retry { get; set; } = 3;\n}\n");
        await Commit(repo, "그랩 실패 시 재시도", 12, 11);
        Write(repo, "src/Inspection/Grabber.cs", "namespace Inspection;\n\npublic sealed class Grabber\n{\n    public int Retry { get; set; } = 3;\n    public int RetryDelayMs { get; set; } = 200;\n}\n");
        await Commit(repo, "재시도 간격 설정 추가", 10, 15);

        await Git(repo, "switch", "-q", "main");
        Write(repo, "docs/사용법.md", "# 사용법\n\n1. 레시피를 고름\n2. 검사 시작\n");
        await Commit(repo, "README 사용법 추가", 11, 9);
        await Git(repo, "merge", "-q", "--no-ff", "--no-commit", "feature/grab-retry");
        await Commit(repo, "Merge branch 'feature/grab-retry'", 9, 17);

        await Git(repo, "switch", "-q", "-c", "feature/spc-upload");
        Write(repo, "src/Inspection/Spc.cs", "namespace Inspection;\n\npublic static class Spc\n{\n    public static void Upload(Result r) { }\n}\n");
        await Commit(repo, "SPC 업로드 초안", 5, 13);
        Write(repo, "src/Inspection/Spc.cs", "namespace Inspection;\n\npublic static class Spc\n{\n    public static void Upload(Result r, int retry = 2) { }\n}\n");
        await Commit(repo, "업로드 재시도", 2, 18);

        await Git(repo, "switch", "-q", "main");
        Write(repo, "src/Inspection/Plc.cs", "namespace Inspection;\n\npublic static class Plc\n{\n    public static string Time => System.DateTime.Now.ToString(\"HH:mm:ss.fff\");\n}\n");
        await Commit(repo, "PLC 시간 표시 수정", 6, 10);
        Write(repo, "src/Inspection/Log.cs", "namespace Inspection;\n\npublic static class Log\n{\n    public static void Write(string text) => System.Console.WriteLine(text);\n}\n");
        await Commit(repo, "로그 정리", 3, 16);

        // 원격 (같은 PC 의 빈 저장소)
        var bare = Path.Combine(root, "origin.git");
        Directory.CreateDirectory(bare);
        await Git(bare, "init", "-q", "--bare", "--initial-branch=main");
        await Git(repo, "remote", "add", "origin", bare);
        await Git(repo, "push", "-q", "-u", "origin", "main", "feature/spc-upload");
        await Git(repo, "push", "-q", "origin", "v0.1.0");

        // 다른 사람이 원격에 커밋 하나 (-> 내 쪽은 뒤처짐)
        var other = Path.Combine(root, "other");
        await Git(root, "clone", "-q", bare, other);
        await Git(other, "config", "user.name", "Dev Lee");
        await Git(other, "config", "user.email", "lee@example.com");
        Write(other, "docs/설치.md", "# 설치\n\n설치 파일을 실행\n");
        await Commit(other, "설치 문서 추가", 1, 11);
        await Git(other, "push", "-q", "origin", "main");

        // 내 커밋 하나 (-> 앞섬)
        Write(repo, "src/Inspection/Threshold.cs", "namespace Inspection;\n\npublic static class Threshold\n{\n    public const double Default = 0.82;\n}\n");
        await Commit(repo, "검출 임계값 조정", 1, 15);

        // 스태시
        Write(repo, "src/Inspection/Plc.cs", "namespace Inspection;\n\npublic static class Plc\n{\n    public static string Time => System.DateTime.Now.ToString(\"O\");\n}\n");
        await Git(repo, "stash", "push", "-q", "-m", "PLC 시간 형식 실험");

        // 작업 중 변경: 고친 파일(덩어리 2개), 새 파일, 스테이지한 한글 파일
        Write(repo, "src/Inspection/Recipe.cs", RecipeV3);
        Write(repo, "src/Inspection/Calibration.cs", "namespace Inspection;\n\npublic sealed class Calibration\n{\n    public double PixelSize { get; set; } = 0.0125;\n}\n");
        Write(repo, "docs/사용법.md", "# 사용법\n\n1. 레시피를 고름\n2. 검사 시작\n3. 결과는 JSON 으로 저장됨\n");
        await Git(repo, "add", "--", "docs/사용법.md");
    }

    private const string RecipeV1 = "namespace Inspection;\n\npublic sealed class Recipe\n{\n    public string Name { get; set; } = \"\";\n}\n";

    private const string RecipeV2 =
        "namespace Inspection;\n\n" +
        "// 검사 레시피: 이름 + 검사 항목별 값\n" +
        "public sealed class Recipe\n{\n" +
        "    public string Name { get; set; } = \"\";\n" +
        "    public double Exposure { get; set; } = 1200;\n" +
        "    public double Gain { get; set; } = 1.0;\n" +
        "    public int MinArea { get; set; } = 30;\n" +
        "    public int MaxArea { get; set; } = 5000;\n\n" +
        "    public void Save(string path)\n    {\n" +
        "        System.IO.File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(this));\n" +
        "    }\n\n" +
        "    public static Recipe Load(string path)\n    {\n" +
        "        return System.Text.Json.JsonSerializer.Deserialize<Recipe>(System.IO.File.ReadAllText(path)) ?? new Recipe();\n" +
        "    }\n}\n";

    private const string RecipeV3 =
        "namespace Inspection;\n\n" +
        "// 검사 레시피: 이름 + 검사 항목별 값\n" +
        "public sealed class Recipe\n{\n" +
        "    public string Name { get; set; } = \"\";\n" +
        "    public double Exposure { get; set; } = 1500;\n" +
        "    public double Gain { get; set; } = 1.0;\n" +
        "    public int MinArea { get; set; } = 30;\n" +
        "    public int MaxArea { get; set; } = 5000;\n" +
        "    public bool UseCalibration { get; set; } = true;\n\n" +
        "    public void Save(string path)\n    {\n" +
        "        System.IO.File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(this));\n" +
        "    }\n\n" +
        "    public static Recipe Load(string path)\n    {\n" +
        "        if (!System.IO.File.Exists(path)) return new Recipe();\n" +
        "        return System.Text.Json.JsonSerializer.Deserialize<Recipe>(System.IO.File.ReadAllText(path)) ?? new Recipe();\n" +
        "    }\n}\n";

    private static void Write(string repo, string relative, string text)
    {
        var full = Path.Combine(repo, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text, Utf8);
    }

    private static async Task Git(string dir, params string[] args)
    {
        var r = await App.Git!.RunAsync(dir, args);
        if (!r.Ok) throw new InvalidOperationException($"git {string.Join(' ', args)} 실패: {r.Message}");
    }

    private static Task Commit(string repo, string message, int daysAgo, int hour)
    {
        var date = DateTime.Today.AddDays(-daysAgo).AddHours(hour).AddMinutes(daysAgo * 7 % 60);
        return CommitAt(repo, message, date);
    }

    private static async Task CommitAt(string repo, string message, DateTime date)
    {
        await Git(repo, "add", "-A");
        await Git(repo, "commit", "-q", "-m", message, "--date", date.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
    }

    private static void TryDelete(string dir)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(dir, true);
        }
        catch
        {
        }
    }

    public static void Fail(Exception ex)
    {
        try
        {
            if (App.SnapshotDir is { } dir)
            {
                File.WriteAllText(Path.Combine(dir, "error.txt"), ex.ToString());
                File.WriteAllText(Path.Combine(dir, "layout.txt"), Layout.ToString());
                if (Application.Current?.MainWindow is MainWindow w) SaveElement(w, dir, "zz-failed.png");
            }
        }
        catch { }
        Application.Current?.Shutdown(1);
    }

    // ---------- 레이아웃 점검 ----------
    // 화면마다 말없이 잘린 글자, 창 밖으로 나간 요소를 기록 (CI 로그 경고. 빌드 실패는 아님)
    private static readonly StringBuilder Layout = new();

    private static void CheckLayout(MainWindow w, string screen)
    {
        if (w.Content is not FrameworkElement root) return;
        root.UpdateLayout();
        var seen = new HashSet<string>();
        void Issue(string text) { if (seen.Add(text)) Layout.AppendLine($"[{screen}] {text}"); }

        Layout.AppendLine($"[{screen}] size window {w.ActualWidth:0}x{w.ActualHeight:0}");
        foreach (var el in Descendants(root))
        {
            if (!el.IsVisible || el.ActualWidth <= 0 || el.Opacity == 0) continue;
            if (el is TextBlock tb && tb.TextWrapping == TextWrapping.NoWrap && tb.TextTrimming == TextTrimming.None)
            {
                double need = TextWidth(tb);
                double have = tb.ActualWidth - tb.Padding.Left - tb.Padding.Right;
                if (need > have + 1) Issue($"text cut: \"{Short(tb.Text)}\" needs {need:0.0}px, has {have:0.0}px");
            }
            if (InsideScroll(el, root)) continue;
            var r = el.TransformToAncestor(root).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
            if (r.Left < -1 || r.Top < -1 || r.Right > root.ActualWidth + 1 || r.Bottom > root.ActualHeight + 1)
                Issue($"outside window: {el.GetType().Name} {el.Name} {r.Left:0},{r.Top:0} {r.Width:0}x{r.Height:0}");
        }
    }

    private static IEnumerable<FrameworkElement> Descendants(DependencyObject parent)
    {
        int n = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement fe)
            {
                if (fe.Visibility != Visibility.Visible) continue;
                yield return fe;
            }
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    private static bool InsideScroll(DependencyObject el, DependencyObject root)
    {
        for (var p = VisualTreeHelper.GetParent(el); p != null && p != root; p = VisualTreeHelper.GetParent(p))
            if (p is ScrollContentPresenter) return true;
        return false;
    }

    private static double TextWidth(TextBlock tb)
    {
        double dip = VisualTreeHelper.GetDpi(tb).PixelsPerDip;
        double Measure(string text, double size, FontWeight weight, FontFamily family, FontStyle style)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var ft = new FormattedText(text, CultureInfo.CurrentUICulture, tb.FlowDirection,
                new Typeface(family, style, weight, tb.FontStretch), size, Brushes.Black, null,
                TextOptions.GetTextFormattingMode(tb), dip);
            return ft.WidthIncludingTrailingWhitespace;
        }
        if (tb.Inlines.Count > 0 && tb.Inlines.All(i => i is Run))
            return tb.Inlines.Cast<Run>().Sum(r => Measure(r.Text, r.FontSize, r.FontWeight, r.FontFamily, r.FontStyle));
        return Measure(tb.Text, tb.FontSize, tb.FontWeight, tb.FontFamily, tb.FontStyle);
    }

    private static string Short(string text)
    {
        text = text.Replace("\r", " ").Replace("\n", " ");
        return text.Length > 30 ? text[..30] + "…" : text;
    }

    // 애니메이션과 비동기로 읽는 diff 가 끝날 때까지
    private static Task Settle() => Task.Delay(700);

    // 페치처럼 시간이 걸리는 일 뒤에 뜨는 것을 기다림 (최대 15초)
    private static async Task WaitUntil(Func<bool> condition, string failure)
    {
        for (int i = 0; i < 150 && !condition(); i++) await Task.Delay(100);
        if (!condition()) throw new InvalidOperationException(failure);
    }

    private static void Save(MainWindow w, string dir, string name)
    {
        w.UpdateLayout();
        CheckLayout(w, Path.GetFileNameWithoutExtension(name));
        SaveElement(w, dir, name);
    }

    private static void SaveElement(FrameworkElement w, string dir, string name)
    {
        double width = w.ActualWidth, height = w.ActualHeight;
        int pw = (int)Math.Ceiling(width * 2), ph = (int)Math.Ceiling(height * 2);
        var shot = new RenderTargetBitmap(pw, ph, 192, 192, PixelFormats.Pbgra32);
        shot.Render(w);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x4B, 0x52, 0x5C)), null, new Rect(0, 0, width, height));
            dc.DrawImage(shot, new Rect(0, 0, width, height));
        }
        var final = new RenderTargetBitmap(pw, ph, 192, 192, PixelFormats.Pbgra32);
        final.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(final));
        using var fs = File.Create(Path.Combine(dir, name));
        encoder.Save(fs);
    }
}
