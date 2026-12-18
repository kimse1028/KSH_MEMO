# KSH Note Mac 앱 아이콘(.icns) 만들기 (3.4, Mac 판)
# Mac 아이콘은 둥근 네모(824/1024) 안에 그림을 넣는 게 규칙이라, 미온 얼굴 스티커를 테마 바탕색 둥근 네모 위에 얹음
# (macOS 26 부터 이 모양이 아니면 회색 네모 안에 작게 갇혀 보임)
# 쓰는 법: python3 tools/make_mac_icon.py <미온 얼굴 1024 png> KSHNote/macos
#   얼굴 원본 = Calendar-Themes-5-GitHub.zip 의 mion/mion-icon.png
import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

src, out = Path(sys.argv[1]), Path(sys.argv[2])
S = 1024
BODY, R = 824, 185          # Apple 아이콘 격자: 824 네모, 모서리 약 185
TOP, BOTTOM = (0xFB, 0xFD, 0xFC), (0xDA, 0xE8, 0xDB)   # 미온 Surface -> AccentSoft
EDGE = (0x86, 0xB4, 0x9A, 90)                           # 미온 AccentLine 흐리게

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
