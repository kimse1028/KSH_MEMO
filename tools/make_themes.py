# 캐릭터 테마 그림 만들기 (v2.10, v3.0 에서 묶음 여러 개)
# 쓰는 법: python tools/make_themes.py <테마 묶음 폴더> <Shared/Themes> [캐릭터 이름 ...]
#   테마 묶음 폴더 = Calendar-Themes-5-GitHub.zip(쓰르라미: mion/ rena/ rika/ hanyu/ satoko/)
#                    Girls-Band-Cry-Themes.zip(걸즈 밴드 크라이: nina/ momoka/ subaru/ tomo/ rupa/) 푼 곳
#   이름을 안 주면 묶음 안의 캐릭터 폴더(<이름>/<이름>.ico 가 있는 폴더)를 전부 만듦
#   원래: NAMES = ["mion", "rena", "rika", "hanyu", "satoko"] 고정 (v2.10), 출력은 StickyTodo/Assets/Themes
# 캐릭터마다 만드는 것 (Shared/Themes/<이름>/). Note, Source, Client 가 같은 파일을 씀
#   icon.ico      창/작업표시줄/알림 영역 아이콘 (묶음의 <이름>.ico 그대로: 16~128 BMP, 256 PNG)
#   head-48.png   상단 바 얼굴 (titlebar/<이름>-48.png 그대로, 화면에선 20px)
#   profile-144.png 설정 화면 캐릭터 고르기 원형 그림
#   sd-384.png    노트 든 SD (빈 날 안내, 패널 오른쪽 아래). 높이 384 (폭은 그림대로)
#   full-760.png  달력 뒤 전신. 높이 760
import os, shutil, sys
from PIL import Image

def crop_alpha(im, cut=8):
    a = im.getchannel("A").point(lambda v: 255 if v > cut else 0)
    return im.crop(a.getbbox())

def fit_height(im, h):
    return im.resize((max(1, round(im.width * h / im.height)), h), Image.LANCZOS)

def characters(src):
    return sorted(n for n in os.listdir(src) if os.path.isfile(os.path.join(src, n, f"{n}.ico")))

def main(src, out, names):
    for n in names or characters(src):
        d = os.path.join(out, n)
        os.makedirs(d, exist_ok=True)
        shutil.copyfile(os.path.join(src, n, f"{n}.ico"), os.path.join(d, "icon.ico"))
        shutil.copyfile(os.path.join(src, n, "titlebar", f"{n}-48.png"), os.path.join(d, "head-48.png"))
        Image.open(os.path.join(src, n, f"{n}-profile.png")).convert("RGBA") \
            .resize((144, 144), Image.LANCZOS).save(os.path.join(d, "profile-144.png"), optimize=True)
        sd = crop_alpha(Image.open(os.path.join(src, n, f"{n}-sd.png")).convert("RGBA"))
        fit_height(sd, 384).save(os.path.join(d, "sd-384.png"), optimize=True)
        full = crop_alpha(Image.open(os.path.join(src, n, f"{n}-2d.png")).convert("RGBA"))
        fit_height(full, 760).save(os.path.join(d, "full-760.png"), optimize=True)
        print(n, "ok")

if __name__ == "__main__":
    if len(sys.argv) < 3:
        sys.exit("python tools/make_themes.py <테마 묶음 폴더> <출력 폴더(Shared/Themes)> [캐릭터 이름 ...]")
    main(sys.argv[1], sys.argv[2], sys.argv[3:])
