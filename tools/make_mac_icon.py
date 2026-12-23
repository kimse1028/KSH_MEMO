# KSH Mac 앱 아이콘(.icns) 만들기 (3.4 KSH Note, 3.5 부터 Source · Usage · Client 도)
# Mac 아이콘은 둥근 네모(824/1024) 안에 그림을 넣는 게 규칙이라, 캐릭터 얼굴 스티커를 테마 바탕색 둥근 네모 위에 얹음
# (macOS 26 부터 이 모양이 아니면 회색 네모 안에 작게 갇혀 보임)
# 쓰는 법: python3 tools/make_mac_icon.py <얼굴 1024 png> <폴더> [캐릭터]
#   KSH Note   = mion  (Calendar-Themes-5-GitHub.zip 의 mion/mion-icon.png)    -> KSHNote/macos
#   KSH Source = hanyu (Calendar-Themes-5-GitHub.zip 의 hanyu/hanyu-icon.png)  -> KSHSource/macos
#   KSH Usage  = rena  (Calendar-Themes-5-GitHub.zip 의 rena/rena-icon.png)    -> KSHUsage/KSHUsage.Avalonia/macos
#   KSH Mahjong = satoko (Calendar-Themes-5-GitHub.zip 의 satoko/satoko-icon.png) -> KSHMahjong/KSHMahjong/macos (3.6)
#   KSH Client = nina  (Girls-Band-Cry-Themes.zip 의 nina/nina-icon.png)       -> KSHClient.Avalonia/macos
#   색 = Shared/KshThemes.cs 의 그 캐릭터 Surface -> AccentSoft (위 -> 아래), 테두리 AccentLine
import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

src, out = Path(sys.argv[1]), Path(sys.argv[2])
key = sys.argv[3] if len(sys.argv) > 3 else "mion"
S = 1024
BODY, R = 824, 185          # Apple 아이콘 격자: 824 네모, 모서리 약 185

# 캐릭터별 (Surface, AccentSoft, AccentLine). 원래(3.4): 미온 값만 고정
COLORS = {
    "mion": ("#FBFDFC", "#DAE8DB", "#86B49A"),
    "rena": ("#FEFCFA", "#F5E1D1", "#D89E80"),
    "hanyu": ("#FDFCFE", "#E9DEEF", "#B396C2"),
    "satoko": ("#FFFDF9", "#F1E3CB", "#C39E77"),
    "nina": ("#FEFCFC", "#F1DCDF", "#CC8F9E"),
}


def rgb(h):
    return tuple(int(h[i:i + 2], 16) for i in (1, 3, 5))


TOP, BOTTOM = rgb(COLORS[key][0]), rgb(COLORS[key][1])   # Surface -> AccentSoft
EDGE = rgb(COLORS[key][2]) + (90,)                        # AccentLine 흐리게

canvas = Image.new("RGBA", (S, S), (0, 0, 0, 0))
off = (S - BODY) // 2

# 그림자 (Apple 템플릿처럼 아래로 살짝)
shadow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
ImageDraw.Draw(shadow).rounded_rectangle((off, off + 12, off + BODY, off + BODY + 12), R, fill=(0, 0, 0, 70))
canvas.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(18)))

# 바탕: 위에서 아래로 옅은 초록
grad = Image.new("RGBA", (BODY, BODY))
px = grad.load()
for y in range(BODY):
    t = y / (BODY - 1)
    c = tuple(round(TOP[i] + (BOTTOM[i] - TOP[i]) * t) for i in range(3)) + (255,)
    for x in range(BODY):
        px[x, y] = c
mask = Image.new("L", (BODY, BODY), 0)
ImageDraw.Draw(mask).rounded_rectangle((0, 0, BODY - 1, BODY - 1), R, fill=255)
canvas.paste(grad, (off, off), mask)
ImageDraw.Draw(canvas).rounded_rectangle((off, off, off + BODY - 1, off + BODY - 1), R, outline=EDGE, width=3)

# 얼굴: 네모 안 86% 폭, 가운데에서 살짝 아래
face = Image.open(src).convert("RGBA")
face = face.crop(face.getbbox())
scale = BODY * 0.86 / face.width
face = face.resize((round(face.width * scale), round(face.height * scale)), Image.LANCZOS)
canvas.alpha_composite(face, ((S - face.width) // 2, (S - face.height) // 2 + 14))

out.mkdir(parents=True, exist_ok=True)
canvas.save(out / "AppIcon.icns", sizes=[(16, 16), (32, 32), (64, 64), (128, 128), (256, 256), (512, 512), (1024, 1024)])
print("ok", out / "AppIcon.icns")
