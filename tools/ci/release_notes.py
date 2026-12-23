# 릴리스 설명 만들기 (ksh.yml 의 release 단계). 쓰는 법: python3 tools/ci/release_notes.py <note|source|usage|mahjong|client|all> <버전>  -> 화면에 출력
#  - 바뀐 점: release-notes/<앱>.md 의 "## <버전>" 부분 그대로
#  - 앱 하나: 바뀐 점 + 업데이트·설치하는 법 짧게. Client: 바뀐 점 + 처음 설치 안내(release-notes/install.md)
#  - all: 다섯 앱을 한 릴리스로 낼 때 (plan.py 의 BUNDLE)
# 원래(v3.8.1 까지): ksh.yml 안에 모든 앱 공용 설명 하나 (바뀐 점 없음)
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
NAMES = {"note": "KSH Note", "source": "KSH Source", "usage": "KSH Usage", "mahjong": "KSH Mahjong", "client": "KSH Client"}
LATEST = "https://github.com/kimse1028/KSH_MEMO/releases/latest"   # 늘 KSH Client 릴리스 (ksh.yml make_latest)

# 앱 하나 릴리스에 붙는 한두 줄 (전체 안내는 Client 릴리스에)
APP_NOTES = {
    "note": ["할 일 데이터(`%LocalAppData%\\StickyTodo\\data.json`)와 설정은 그대로 남음"],
    "source": ["[Git for Windows](https://git-scm.com/install/windows) 가 있어야 함 (Mac 은 첫 화면 [Git 받기])",
               "설정(`%LocalAppData%\\HinamizawaGit\\settings.json`)과 저장소 폴더는 그대로 남음"],
    "usage": ["claude.ai 에 로그인해서 사용량을 읽음 (claude.ai 가 바뀌면 잠시 안 될 수 있음). 원본 [claude-usage-widget](https://github.com/SlavomirDurej/claude-usage-widget) (MIT) 방식을 다시 짬",
              "설정과 로그인(`%LocalAppData%\\KSHUsage`)은 그대로 남음"],
    "mahjong": ["Windows 전용. 혼자 하는 훈련 앱이라 작혼에 접속하거나 사람과 두는 대국 화면을 읽지 않음",
                "설정과 훈련 기록(`%LocalAppData%\\KSHMahjong`)은 그대로 남음"],
}
PREFIX = {"note": "KSHNote", "source": "KSHSource", "usage": "KSHUsage", "mahjong": "KSHMahjong", "client": "KSHClient"}


def section(key, version):
    # release-notes/<앱>.md 에서 "## 3.9.1" 다음부터 다음 "## " 앞까지. 없거나 비었으면 None
    path = ROOT / "release-notes" / f"{key}.md"
    if not path.exists():
        return None
    m = re.search(rf"^## {re.escape(version)}[ \t]*\r?$(.*?)(?=^## |\Z)", path.read_text(encoding="utf-8"), re.M | re.S)
    return (m.group(1).strip() or None) if m else None


def body(key, version):
    install = (ROOT / "release-notes" / "install.md").read_text(encoding="utf-8").replace("{version}", version).strip()
    if key == "all":
        parts = [f"**{NAMES[k]}**\n{text}" for k in NAMES if (text := section(k, version))]
        return "## 바뀐 점\n" + "\n\n".join(parts) + "\n\n" + install + "\n"
    changes = "## 바뀐 점\n" + (section(key, version) or "") + "\n\n"
    if key == "client":
        return changes + install + "\n"
    lines = [
        f"- 이미 쓰고 있으면: 앱 위쪽 `{version} 업데이트` 알약이나 KSH Client 의 {NAMES[key]} 카드에서 [업데이트]",
        f"- 처음이면: [KSH Client]({LATEST}) 를 받아 설치하고 {NAMES[key]} 카드에서 [설치]",
        f"- Client 없이: 아래 `{PREFIX[key]}-Setup-{version}.exe` 를 바로 실행. 설치 없이 쓰려면 `{PREFIX[key]}-{version}-win-x64-portable.zip`"
        + ("" if key == "mahjong" else f", Mac 은 `{PREFIX[key]}-{version}-mac-arm64.dmg` (Intel 은 `-mac-x64.dmg`)"),
    ] + [f"- {n}" for n in APP_NOTES[key]]
    return changes + "## 받기\n" + "\n".join(lines) + "\n"


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    print(body(sys.argv[1], sys.argv[2]), end="")
