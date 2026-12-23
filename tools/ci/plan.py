# ksh.yml 의 plan 단계: 버전과 이번에 돌릴 것을 정함 (2026-12-17 CI 간소화)
#  - PR / main push: 바뀐 파일로 앱을 고름 -> 그 앱만 check (테스트 + 빌드 + 점검 모드). .iss 를 고친 앱은 설치 파일도 만들어 봄
#  - 태그 v*: 앱 다섯 package (단일 exe + 설치 파일 + zip) -> release
#  - main 병합(push) 인데 Directory.Build.props 버전의 태그 v<버전> 이 아직 없으면: 태그와 똑같이 package -> release (자동 릴리스).
#    release 단계가 그 커밋에 태그를 만듦 (2026-12-18 사용자 "매번 태그 푸시 힘듦". 원래: 태그는 사용자가 PC 에서 git push)
#  - 수동 실행: 앱 다섯 check + package, selftest 를 켜면 integration 까지
#  - Mac 판 (3.4 Note, 3.5 Source · Usage · Client, 3.6 Mahjong): 그 앱 Mac 폴더를 고치면 mac 점검, 태그·수동이면 .dmg 도 (mac_matrix)
# 입력(환경 변수): EVENT, BASE(PR 의 base sha 또는 push 의 before), SELFTEST, GITHUB_REF, GITHUB_OUTPUT
import json
import os
import subprocess
import xml.etree.ElementTree as ET

# 앱 목록 (여기 한 곳). iss_publish = .iss 파일 기준 publish 폴더 경로
APPS = [
    dict(key="note", name="KSH Note", project="StickyTodo/StickyTodo.csproj", exe="StickyTodo.exe", tests="",
         timeout=180, draft="ci-snapshots-note", prefix="KSHNote", zip=True,
         iss="installer/StickyTodo.iss", iss_publish="..\\publish\\note",
         paths=["StickyTodo/", "installer/"]),
    dict(key="source", name="KSH Source", project="HinamizawaGit/HinamizawaGit/HinamizawaGit.csproj", exe="HinamizawaGit.exe",
         tests="HinamizawaGit/HinamizawaGit.Tests", timeout=300, draft="ci-snapshots-git", prefix="KSHSource", zip=True,
         iss="HinamizawaGit/installer/HinamizawaGit.iss", iss_publish="..\\..\\publish\\source",
         paths=["HinamizawaGit/"]),
    dict(key="usage", name="KSH Usage", project="KSHUsage/KSHUsage/KSHUsage.csproj", exe="KSHUsage.exe",
         tests="KSHUsage/KSHUsage.Tests", timeout=240, draft="ci-snapshots-usage", prefix="KSHUsage", zip=True,
         iss="KSHUsage/installer/KSHUsage.iss", iss_publish="..\\..\\publish\\usage",
         paths=["KSHUsage/"]),
    # 3.6: 처음부터 Avalonia 한 벌이라 Windows 설치 파일도 Mac dmg 도 같은 프로젝트
    dict(key="mahjong", name="KSH Mahjong", project="KSHMahjong/KSHMahjong/KSHMahjong.csproj", exe="KSHMahjong.exe",
         tests="KSHMahjong/KSHMahjong.Tests", timeout=240, draft="ci-snapshots-mahjong", prefix="KSHMahjong", zip=True,
         iss="KSHMahjong/installer/KSHMahjong.iss", iss_publish="..\\..\\publish\\mahjong",
         paths=["KSHMahjong/"]),
    dict(key="client", name="KSH Client", project="KSHClient/KSHClient.csproj", exe="KSHClient.exe", tests="",
         timeout=240, draft="ci-snapshots-client", prefix="KSHClient", zip=False,
         iss="KSHClient/installer/KSHClient.iss", iss_publish="..\\..\\publish\\client",
         paths=["KSHClient/"]),
]
# 여기가 바뀌면 앱 다섯 다 (공용 테마·버전·CI 자체)
COMMON = ["Shared/", "Directory.Build.props", "KSH.slnx", "tools/ci/", ".github/workflows/ksh.yml"]

# Mac 판 (Avalonia). macOS 러너의 mac 단계(앱마다 한 줄 행렬)가 맡음 (점검 + 태그 때 .dmg)
#  3.4 KSH Note, 3.5 부터 Source · Usage · Client, 3.6 부터 Mahjong 도. paths = Mac 판 폴더 + WPF 판과 같이 쓰는 파일, macos = Info.plist·아이콘
#  exe = 점검 모드로 돌리는 dll 이름, draft = 화면 캡처 초안 릴리스
#  원래(3.4): MAC_PATHS = ["KSHNote/", "StickyTodo/Models/", ...] 하나
MAC_APPS = [
    dict(key="note", name="KSH Note", project="KSHNote/KSHNote.csproj", exe="StickyTodo", draft="ci-snapshots-notemac",
         prefix="KSHNote", macos="KSHNote/macos/",
         paths=["KSHNote/", "StickyTodo/Models/", "StickyTodo/Services/TodoStore.cs", "StickyTodo/Services/TodoSearch.cs",
                "StickyTodo/Services/AppInfo.cs"]),
    dict(key="source", name="KSH Source", project="KSHSource/KSHSource.csproj", exe="HinamizawaGit", draft="ci-snapshots-sourcemac",
         prefix="KSHSource", macos="KSHSource/macos/",
         paths=["KSHSource/", "HinamizawaGit/HinamizawaGit.Core/", "HinamizawaGit/HinamizawaGit/Services/AppSettings.cs",
                "HinamizawaGit/HinamizawaGit/Services/AppInfo.cs", "HinamizawaGit/HinamizawaGit/SnapshotFakeBitbucket.cs"]),
    dict(key="usage", name="KSH Usage", project="KSHUsage/KSHUsage.Avalonia/KSHUsage.Avalonia.csproj", exe="KSHUsage",
         draft="ci-snapshots-usagemac", prefix="KSHUsage", macos="KSHUsage/KSHUsage.Avalonia/macos/",
         paths=["KSHUsage/KSHUsage.Avalonia/", "KSHUsage/KSHUsage.Core/", "KSHUsage/KSHUsage/Services/UsageSettings.cs",
                "KSHUsage/KSHUsage/Services/AppInfo.cs"]),
    dict(key="mahjong", name="KSH Mahjong", project="KSHMahjong/KSHMahjong/KSHMahjong.csproj", exe="KSHMahjong",
         draft="ci-snapshots-mahjongmac", prefix="KSHMahjong", macos="KSHMahjong/KSHMahjong/macos/",
         paths=["KSHMahjong/KSHMahjong/", "KSHMahjong/KSHMahjong.Core/"]),
    dict(key="client", name="KSH Client", project="KSHClient.Avalonia/KSHClient.Avalonia.csproj", exe="KSHClient",
         draft="ci-snapshots-clientmac", prefix="KSHClient", macos="KSHClient.Avalonia/macos/",
         paths=["KSHClient.Avalonia/", "KSHClient/Services/"]),
]

event = os.environ.get("EVENT", "")
ref = os.environ.get("GITHUB_REF", "")
base = (os.environ.get("BASE") or "").strip()
is_tag = ref.startswith("refs/tags/v")
manual = event == "workflow_dispatch"

version = ET.parse("Directory.Build.props").find(".//Version").text.strip()
if is_tag:
    version = ref[len("refs/tags/v"):]


def tag_exists(tag):
    # 저장소에 지금 있는 태그 (checkout 뒤에 달린 것까지 보려고 원격에 물음). 못 물으면 있다고 봄 = 자동 릴리스 안 함
    try:
        out = subprocess.run(["git", "ls-remote", "--tags", "origin", f"refs/tags/{tag}"],
                             capture_output=True, text=True, check=True, timeout=60).stdout
        return bool(out.strip())
    except (subprocess.CalledProcessError, subprocess.TimeoutExpired):
        return True


# main 에 병합됐는데 이 버전 태그가 아직 없으면 자동 릴리스 (버전을 안 올린 병합은 태그가 이미 있어서 그냥 점검만)
auto_release = event == "push" and ref == "refs/heads/main" and not tag_exists(f"v{version}")
release = is_tag or auto_release


def changed_files():
    # 비교할 기준이 없으면(새 브랜치 첫 push 등) None = 전부
    if not base or set(base) == {"0"}:
        return None
    try:
        out = subprocess.run(["git", "diff", "--name-only", base, "HEAD"], capture_output=True, text=True, check=True).stdout
        return [l.strip() for l in out.splitlines() if l.strip()]
    except subprocess.CalledProcessError:
        return None


def touches(files, prefixes):
    return any(f == p or f.startswith(p) for f in files for p in prefixes)


def row(app, pack=False):
    r = {k: v for k, v in app.items() if k != "paths"}
    r["pack"] = pack
    return r


def mac_row(app, check, pack):
    r = {k: v for k, v in app.items() if k not in ("paths", "macos")}
    r["check"] = check
    r["pack"] = pack
    return r


package = release or manual
check_rows = []
mac_rows = []
if release:
    # 태그·자동 릴리스는 PR 에서 이미 점검함 -> 설치 파일·dmg 만
    mac_rows = [mac_row(a, False, True) for a in MAC_APPS]
elif manual:
    check_rows = [row(a) for a in APPS]
    mac_rows = [mac_row(a, True, True) for a in MAC_APPS]
else:
    files = changed_files()
    everything = files is None or touches(files, COMMON)
    for a in APPS:
        if everything or touches(files, a["paths"]):
            iss_dir = a["iss"].rsplit("/", 1)[0] + "/"
            check_rows.append(row(a, pack=files is not None and touches(files, [a["iss"], iss_dir])))
    # Mac: 그 앱 폴더를 고치면 점검. PR 에서도 dmg 를 만들어 봄: Mac 묶는 스크립트나 그 앱 Info.plist·아이콘을 고쳤을 때만 (.iss 규칙과 같음)
    for a in MAC_APPS:
        check = everything or touches(files, a["paths"])
        pack = files is not None and touches(files, ["tools/ci/package-mac.sh", a["macos"]])
        if check or pack:
            mac_rows.append(mac_row(a, check, pack))
    print("changed:", "all" if files is None else len(files), "files")

mac_pack = any(r["pack"] for r in mac_rows)
selftest = manual and (os.environ.get("SELFTEST", "true").lower() != "false")

out = {
    "version": version,
    # release 단계를 돌릴지 (태그 v* 이거나 자동 릴리스), 릴리스 태그 이름
    "release": "true" if release else "false",
    "tag": f"v{version}",
    "check": "true" if check_rows else "false",
    "check_matrix": json.dumps({"include": check_rows}, ensure_ascii=False),
    "package": "true" if package else "false",
    "package_matrix": json.dumps({"include": [row(a) for a in APPS]}, ensure_ascii=False),
    "selftest": "true" if selftest else "false",
    "mac": "true" if mac_rows else "false",
    "mac_matrix": json.dumps({"include": mac_rows}, ensure_ascii=False),
    # dmg 를 하나라도 만들면 KSH Client 로 진짜 설치·제거를 해 봄 (mac-selftest)
    "mac_pack": "true" if mac_pack else "false",
}
with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as f:
    for k, v in out.items():
        f.write(f"{k}={v}\n")
print(f"::notice title=KSH plan::v{version}{' · 자동 릴리스 (태그 없음)' if auto_release else ''} · check: {', '.join(r['key'] + (' +설치 파일' if r['pack'] else '') for r in check_rows) or '없음'}"
      f" · mac: {', '.join(r['key'] + ('' if r['check'] else ' (점검 없이)') + (' +dmg' if r['pack'] else '') for r in mac_rows) or '안 함'}"
      f" · package: {'다섯 다' if package else '안 함'} · selftest: {'함' if selftest else '안 함'}")
