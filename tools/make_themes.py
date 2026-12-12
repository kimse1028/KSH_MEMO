# 캐릭터 테마 그림 만들기 (v2.10)
# 쓰는 법: python tools/make_themes.py <테마 묶음 폴더> <StickyTodo/Assets/Themes>
#   테마 묶음 폴더 = Calendar-Themes-5-GitHub.zip 푼 곳 (mion/, rena/, rika/, hanyu/, satoko/, github/)
# 캐릭터마다 만드는 것 (Assets/Themes/<이름>/)
#   icon.ico      창/작업표시줄/알림 영역 아이콘 (묶음의 <이름>.ico 그대로: 16~128 BMP, 256 PNG)
#   head-48.png   상단 바 얼굴 (titlebar/<이름>-48.png 그대로, 화면에선 20px)
#   profile-144.png 설정 화면 캐릭터 고르기 원형 그림
#   sd-384.png    노트 든 SD (빈 날 안내, 패널 오른쪽 아래). 높이 384 (폭은 그림대로)
#   full-760.png  달력 뒤 전신. 높이 760
import os, shutil, sys
from PIL import Image

NAMES = ["mion", "rena", "rika", "hanyu", "satoko"]

def crop_alpha(im, cut=8):
    a = im.getchannel("A").point(lambda v: 255 if v > cut else 0)
    return im.crop(a.getbbox())

def fit_height(im, h):
    return im.resize((max(1, round(im.width * h / im.height)), h), Image.LANCZOS)

def main(src, out):
    for n in NAMES:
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
    if len(sys.argv) != 3:
        sys.exit(__doc__ or "python tools/make_themes.py <테마 묶음 폴더> <출력 폴더>")
    main(sys.argv[1], sys.argv[2])
