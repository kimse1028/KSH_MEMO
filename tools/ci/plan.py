# ksh.yml 의 plan 단계: 앱별 버전과 이번에 돌릴 것을 정함 (2026-12-17 CI 간소화, v3.9.0 앱별 버전)
#  - PR / main push: 바뀐 파일로 앱을 고름 -> 그 앱만 check (테스트 + 빌드 + 점검 모드). .iss 를 고친 앱은 설치 파일도 만들어 봄.
#    versions.props 는 번호가 바뀐 앱만
#  - main 병합(push): versions.props 에서 번호가 올라간 앱(태그 <앱>-v<버전> 이 아직 없는 앱)만 package -> release (자동 릴리스).
#    release 단계가 그 커밋에 태그를 만듦 (2026-12-18 사용자 "매번 태그 푸시 힘듦")
#  - 앱 태그(note-v3.9.1 처럼)를 직접 올려도 그 앱만 릴리스 (자동이 안 될 때)
#  - 다섯 앱이 모두 같은 새 번호면(v3.9.0) 예전처럼 태그 v<버전> 한 릴리스로 묶음 (BUNDLE): v3.8.1 까지의 앱은 태그 v* 만 볼 줄 알아서
#  - 수동 실행: 앱 다섯 check + package, selftest 를 켜면 integration 까지
#  - Mac 판 (3.4 Note, 3.5 Source · Usage · Client. Mahjong 은 Windows 전용): 그 앱 Mac 폴더를 고치면 mac 점검, 릴리스·수동이면 .dmg 도 (mac_matrix)
#  - 원래(v3.8.1 까지): Directory.Build.props 버전 하나, 태그 v* 하나로 다섯 앱을 늘 한 릴리스로 냄
# 입력(환경 변수): EVENT, BASE(PR 의 base sha 또는 push 의 before), SELFTEST, GITHUB_REF, GITHUB_OUTPUT
import json
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET

from release_notes import section

# 앱 목록 (여기 한 곳). iss_publish = .iss 파일 기준 publish 폴더 경로, prop = versions.props 의 그 앱 버전 이름
APPS = [
    dict(key="note", prop="KshNoteVersion", name="KSH Note", project="StickyTodo/StickyTodo.csproj", exe="StickyTodo.exe", tests="",
         timeout=180, draft="ci-snapshots-note", prefix="KSHNote", zip=True,
         iss="installer/StickyTodo.iss", iss_publish="..\\publish\\note",
         paths=["StickyTodo/", "installer/"]),
    dict(key="source", prop="KshSourceVersion", name="KSH Source", project="HinamizawaGit/HinamizawaGit/HinamizawaGit.csproj", exe="HinamizawaGit.exe",
         tests="HinamizawaGit/HinamizawaGit.Tests", timeout=300, draft="ci-snapshots-git", prefix="KSHSource", zip=True,
         iss="HinamizawaGit/installer/HinamizawaGit.iss", iss_publish="..\\..\\publish\\source",
         paths=["HinamizawaGit/"]),
    dict(key="usage", prop="KshUsageVersion", name="KSH Usage", project="KSHUsage/KSHUsage/KSHUsage.csproj", exe="KSHUsage.exe",
         tests="KSHUsage/KSHUsage.Tests", timeout=240, draft="ci-snapshots-usage", prefix="KSHUsage", zip=True,
         iss="KSHUsage/installer/KSHUsage.iss", iss_publish="..\\..\\publish\\usage",
         paths=["KSHUsage/"]),
    # 3.6: Windows 전용 (2026-12-23 사용자 "맥은 안해도 될듯"). 화면은 Avalonia 라 나중에 Mac 판을 낼 수는 있음 -> 그땐 MAC_APPS 에 추가
    dict(key="mahjong", prop="KshMahjongVersion", name="KSH Mahjong", project="KSHMahjong/KSHMahjong/KSHMahjong.csproj", exe="KSHMahjong.exe",
         tests="KSHMahjong/KSHMahjong.Tests", timeout=600,   # 3.8 작혼 같이 보기 한 국까지 (원래 420)
         draft="ci-snapshots-mahjong", prefix="KSHMahjong", zip=True,
         iss="KSHMahjong/installer/KSHMahjong.iss", iss_publish="..\\..\\publish\\mahjong",
         paths=["KSHMahjong/"]),
    dict(key="client", prop="KshClientVersion", name="KSH Client", project="KSHClient/KSHClient.csproj", exe="KSHClient.exe", tests="",
         timeout=240, draft="ci-snapshots-client", prefix="KSHClient", zip=False,
         iss="KSHClient/installer/KSHClient.iss", iss_publish="..\\..\\publish\\client",
         paths=["KSHClient/"]),
]
# 여기가 바뀌면 앱 다섯 다 (공용 테마·CI 자체). 버전 표 versions.props 는 번호가 바뀐 앱만 (아래 bumped)
COMMON = ["Shared/", "Directory.Build.props", "KSH.slnx", "tools/ci/", ".github/workflows/ksh.yml"]

# Mac 판 (Avalonia). macOS 러너의 mac 단계(앱마다 한 줄 행렬)가 맡음 (점검 + 태그 때 .dmg)
#  3.4 KSH Note, 3.5 부터 Source · Usage · Client 도 (3.6 Mahjong 은 Windows 전용이라 없음). paths = Mac 판 폴더 + WPF 판과 같이 쓰는 파일, macos = Info.plist·아이콘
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
    dict(key="client", name="KSH Client", project="KSHClient.Avalonia/KSHClient.Avalonia.csproj", exe="KSHClient",
         draft="ci-snapshots-clientmac", prefix="KSHClient", macos="KSHClient.Avalonia/macos/",
         paths=["KSHClient.Avalonia/", "KSHClient/Services/"]),
]

KEYS = [a["key"] for a in APPS]
MAC_KEYS = [a["key"] for a in MAC_APPS]
VERSION = r"(\d+)\.(\d+)\.(\d+)"

event = os.environ.get("EVENT", "")
ref = os.environ.get("GITHUB_REF", "")
base = (os.environ.get("BASE") or "").strip()
manual = event == "workflow_dispatch"
app_tag = re.fullmatch(rf"refs/tags/({'|'.join(KEYS)})-v({VERSION})", ref)


def fail(message):
    print(f"::error title=KSH plan::{message}")
    sys.exit(1)


def parse(text):
    return tuple(int(n) for n in text.split("."))


def read_versions(text):
    root = ET.fromstring(text)
    return {a["key"]: (root.findtext(f".//{a['prop']}") or "").strip() for a in APPS}


with open("versions.props", encoding="utf-8") as f:
    versions = read_versions(f.read())
for a in APPS:
    if not re.fullmatch(VERSION, versions[a["key"]]):
        fail(f"versions.props 의 {a['prop']} 가 3.9.1 같은 번호가 아님: '{versions[a['key']]}'")
# 앱 csproj 가 표의 번호를 안 가져다 쓰면 버전이 1.0.0 으로 나감 -> 늘 "새 버전 있음" 으로 보임
for a in APPS + MAC_APPS:
    prop = next(x["prop"] for x in APPS if x["key"] == a["key"])
    with open(a["project"], encoding="utf-8-sig") as f:
        if f"<Version>$({prop})</Version>" not in f.read():
            fail(f"{a['project']} 에 <Version>$({prop})</Version> 가 없음")


def remote_tags():
    # 저장소에 지금 있는 태그 전부 (checkout 뒤에 달린 것까지 보려고 원격에 물음). 못 물으면 None = 자동 릴리스 안 함
    try:
        out = subprocess.run(["git", "ls-remote", "--tags", "--refs", "origin"], capture_output=True, text=True, check=True, timeout=60).stdout
        return {line.split("refs/tags/", 1)[1].strip() for line in out.splitlines() if "refs/tags/" in line}
    except (subprocess.CalledProcessError, subprocess.TimeoutExpired):
        print("::warning title=KSH plan::태그 목록을 못 읽어서 릴리스할 앱을 못 정함 (이번엔 릴리스 안 함)")
        return None


def pending(tags):
    # 번호를 올렸는데 아직 안 나간 앱. 태그 v<버전> (다섯을 한 릴리스로 낸 것) 도 나간 것으로 봄
    if tags is None:
        return []
    rows = []
    for a in APPS:
        key, version = a["key"], versions[a["key"]]
        if f"{key}-v{version}" in tags or f"v{version}" in tags:
            continue
        # 나간 것보다 낮은 번호면 앱들이 새 버전으로 안 봄
        shipped = [parse(m[1]) for t in tags if (m := re.fullmatch(rf"(?:{key}-)?v({VERSION})", t))]
        if shipped and parse(version) < max(shipped):
            fail(f"{a['name']} {version} 이 이미 나간 {'.'.join(map(str, max(shipped)))} 보다 낮음 (versions.props)")
        rows.append(a)
    return rows


if app_tag:
    key = app_tag[1]
    if versions[key] != app_tag[2]:
        fail(f"태그 {ref[len('refs/tags/'):]} 와 versions.props 의 {key} 버전 {versions[key]} 이 다름")
    to_release = [a for a in APPS if a["key"] == key]
else:
    to_release = pending(remote_tags())
# 번호를 올렸으면 바뀐 점도 있어야 함 (릴리스 설명에 그대로 나감). PR 에서 미리 막음
for a in to_release:
    if section(a["key"], versions[a["key"]]) is None:
        fail(f"release-notes/{a['key']}.md 에 '## {versions[a['key']]}' 바뀐 점이 없음")

release = bool(to_release) and (app_tag is not None or (event == "push" and ref == "refs/heads/main"))
# BUNDLE: 다섯 앱이 모두 같은 새 번호면 태그 v<버전> 한 릴리스 (맨 위 설명)
bundle = len(to_release) == len(APPS) and len({versions[k] for k in KEYS}) == 1


def files_of(app):
    # 릴리스에 붙일 파일 (없는 건 건너뜀: Mac 러너가 안 잡혀서 dmg 가 빠져도 Windows 릴리스는 냄)
    p, v = app["prefix"], versions[app["key"]]
    out = [f"dist/installer-out/{p}-Setup-{v}.exe"]
    if app["zip"]:
        out.append(f"dist/{p}-{v}-win-x64-portable.zip")
    if app["key"] in MAC_KEYS:
        out += [f"dist/{p}-{v}-mac-arm64.dmg", f"dist/{p}-{v}-mac-x64.dmg"]
    return out


def release_rows():
    if bundle:
        v = versions[KEYS[0]]
        return [dict(key="all", name="KSH", version=v, tag=f"v{v}", latest="true", files="\n".join(f for a in APPS for f in files_of(a)))]
    # GitHub 의 Latest (releases/latest, README 받기 링크) 는 늘 KSH Client: 처음 온 사람은 Client 하나만 받으면 됨
    return [dict(key=a["key"], name=a["name"], version=versions[a["key"]], tag=f"{a['key']}-v{versions[a['key']]}",
                 latest="true" if a["key"] == "client" else "false", files="\n".join(files_of(a))) for a in to_release]


def changed_files():
    # 비교할 기준이 없으면(새 브랜치 첫 push 등) None = 전부
    if not base or set(base) == {"0"}:
        return None
    try:
        out = subprocess.run(["git", "diff", "--name-only", base, "HEAD"], capture_output=True, text=True, check=True).stdout
        return [l.strip() for l in out.splitlines() if l.strip()]
    except subprocess.CalledProcessError:
        return None


def bumped():
    # versions.props 에서 번호가 바뀐 앱. 기준에 이 파일이 없으면(v3.9.0 이 처음) 전부
    old = subprocess.run(["git", "show", f"{base}:versions.props"], capture_output=True, text=True, encoding="utf-8")
    before = read_versions(old.stdout) if old.returncode == 0 else {}
    return {k for k in KEYS if before.get(k) != versions[k]}


def touches(files, prefixes):
    return any(f == p or f.startswith(p) for f in files for p in prefixes)


def row(app, pack=False):
    r = {k: v for k, v in app.items() if k not in ("paths", "prop")}
    r["pack"] = pack
    r["version"] = versions[app["key"]]
    return r


def mac_row(app, check, pack):
    r = {k: v for k, v in app.items() if k not in ("paths", "macos")}
    r["check"] = check
    r["pack"] = pack
    r["version"] = versions[app["key"]]
    return r


package = release or manual
package_apps = APPS if manual else to_release if release else []
check_rows = []
mac_rows = []
if release:
    # 태그·자동 릴리스는 PR 에서 이미 점검함 -> 나가는 앱의 설치 파일·dmg 만
    mac_rows = [mac_row(a, False, True) for a in MAC_APPS if any(r["key"] == a["key"] for r in to_release)]
elif manual:
    check_rows = [row(a) for a in APPS]
    mac_rows = [mac_row(a, True, True) for a in MAC_APPS]
else:
    files = changed_files()
    everything = files is None or touches(files, COMMON)
    new_version = bumped() if files is not None and "versions.props" in files else set()
    for a in APPS:
        if everything or a["key"] in new_version or touches(files, a["paths"]):
            iss_dir = a["iss"].rsplit("/", 1)[0] + "/"
            check_rows.append(row(a, pack=files is not None and touches(files, [a["iss"], iss_dir])))
    # Mac: 그 앱 폴더를 고치면 점검. PR 에서도 dmg 를 만들어 봄: Mac 묶는 스크립트나 그 앱 Info.plist·아이콘을 고쳤을 때만 (.iss 규칙과 같음)
    for a in MAC_APPS:
        check = everything or a["key"] in new_version or touches(files, a["paths"])
        pack = files is not None and touches(files, ["tools/ci/package-mac.sh", a["macos"]])
        if check or pack:
            mac_rows.append(mac_row(a, check, pack))
    print("changed:", "all" if files is None else len(files), "files")

mac_pack = any(r["pack"] for r in mac_rows)
selftest = manual and (os.environ.get("SELFTEST", "true").lower() != "false")

out = {
    # release 단계를 돌릴지 + 앱마다 한 줄 (태그, 파일, Latest 여부)
    "release": "true" if release else "false",
    "release_matrix": json.dumps({"include": release_rows() if release else []}, ensure_ascii=False),
    "check": "true" if check_rows else "false",
    "check_matrix": json.dumps({"include": check_rows}, ensure_ascii=False),
    "package": "true" if package else "false",
    "package_matrix": json.dumps({"include": [row(a) for a in package_apps]}, ensure_ascii=False),
    "selftest": "true" if selftest else "false",
    "mac": "true" if mac_rows else "false",
    "mac_matrix": json.dumps({"include": mac_rows}, ensure_ascii=False),
    # dmg 를 하나라도 만들면 KSH Client 로 진짜 설치·제거를 해 봄 (mac-selftest)
    "mac_pack": "true" if mac_pack else "false",
}
with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as f:
    for k, v in out.items():
        f.write(f"{k}={v}\n")

going = ", ".join(f"{r['name']} {r['version']} ({r['tag']})" for r in release_rows())
if going:
    print(f"::notice title={'릴리스' if release else '병합하면 릴리스' if event == 'pull_request' else '아직 안 나간 버전'}::{going}")
print(f"::notice title=KSH plan::check: {', '.join(r['key'] + (' +설치 파일' if r['pack'] else '') for r in check_rows) or '없음'}"
      f" · mac: {', '.join(r['key'] + ('' if r['check'] else ' (점검 없이)') + (' +dmg' if r['pack'] else '') for r in mac_rows) or '안 함'}"
      f" · package: {', '.join(a['key'] for a in package_apps) or '안 함'} · selftest: {'함' if selftest else '안 함'}")
