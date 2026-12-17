# ksh.yml 의 plan 단계: 버전과 이번에 돌릴 것을 정함 (2026-12-17 CI 간소화)
#  - PR / main push: 바뀐 파일로 앱을 고름 -> 그 앱만 check (테스트 + 빌드 + 점검 모드). .iss 를 고친 앱은 설치 파일도 만들어 봄
#  - 태그 v*: 앱 넷 package (단일 exe + 설치 파일 + zip) -> release
#  - 수동 실행: 앱 넷 check + package, selftest 를 켜면 integration 까지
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
    dict(key="client", name="KSH Client", project="KSHClient/KSHClient.csproj", exe="KSHClient.exe", tests="",
         timeout=240, draft="ci-snapshots-client", prefix="KSHClient", zip=False,
         iss="KSHClient/installer/KSHClient.iss", iss_publish="..\\..\\publish\\client",
         paths=["KSHClient/"]),
]
# 여기가 바뀌면 앱 넷 다 (공용 테마·버전·CI 자체)
COMMON = ["Shared/", "Directory.Build.props", "KSH.slnx", "tools/ci/", ".github/workflows/ksh.yml"]

event = os.environ.get("EVENT", "")
ref = os.environ.get("GITHUB_REF", "")
base = (os.environ.get("BASE") or "").strip()
is_tag = ref.startswith("refs/tags/v")
manual = event == "workflow_dispatch"

version = ET.parse("Directory.Build.props").find(".//Version").text.strip()
if is_tag:
    version = ref[len("refs/tags/v"):]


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


check_rows = []
if is_tag:
    pass   # 태그는 PR 에서 이미 점검함 -> 설치 파일만
elif manual:
    check_rows = [row(a) for a in APPS]
else:
    files = changed_files()
    everything = files is None or touches(files, COMMON)
    for a in APPS:
        if everything or touches(files, a["paths"]):
            iss_dir = a["iss"].rsplit("/", 1)[0] + "/"
            check_rows.append(row(a, pack=files is not None and touches(files, [a["iss"], iss_dir])))
    print("changed:", "all" if files is None else len(files), "files")

package = is_tag or manual
selftest = manual and (os.environ.get("SELFTEST", "true").lower() != "false")

out = {
    "version": version,
    "check": "true" if check_rows else "false",
    "check_matrix": json.dumps({"include": check_rows}, ensure_ascii=False),
    "package": "true" if package else "false",
    "package_matrix": json.dumps({"include": [row(a) for a in APPS]}, ensure_ascii=False),
    "selftest": "true" if selftest else "false",
}
with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as f:
    for k, v in out.items():
        f.write(f"{k}={v}\n")
print(f"::notice title=KSH plan::v{version} · check: {', '.join(r['key'] + (' +설치 파일' if r['pack'] else '') for r in check_rows) or '없음'}"
      f" · package: {'넷 다' if package else '안 함'} · selftest: {'함' if selftest else '안 함'}")
