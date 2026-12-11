# 옛 앱 아이콘(체크 노트) 생성기. v2.0부터 앱 아이콘은 하루 SD (StickyTodo/Assets/haru-sd.ico), 옛 결과물은 docs/old-icon
# 앱 아이콘 생성 스크립트 (Pillow 필요)
# 사용: python tools/make_icon.py StickyTodo/Assets/app.ico StickyTodo/Assets/app-512.png preview.png
import sys
from PIL import Image, ImageDraw, ImageFilter

BG_TOP = (0x2E, 0x2B, 0x27)
BG_BOT = (0x1A, 0x19, 0x17)
LINE   = (0x45, 0x40, 0x3A)
CREAM  = (0xEC, 0xE6, 0xDA)
AMBER  = (0xE8, 0xB0, 0x4B)
INK    = (0x24, 0x22, 0x1F)

def rr(d, box, r, fill):
    d.rounded_rectangle(box, radius=r, fill=fill)

def stroke(d, pts, w, fill):
    d.line(pts, fill=fill, width=int(w), joint="curve")
    for (x, y) in (pts[0], pts[-1]):
        d.ellipse((x - w/2, y - w/2, x + w/2, y + w/2), fill=fill)

def draw(size, small):
    S = 4                       # 4배로 그려서 줄이기 (안티앨리어싱)
    N = 1024 * S
    k = N / 1024.0
    def s(*v): return tuple(x * k for x in v)

    img = Image.new("RGBA", (N, N), (0, 0, 0, 0))

    # 타일: 세로 그라데이션 둥근 사각형
    if small:
        tile, rad = s(40, 40, 984, 984), 230 * k
    else:
        tile, rad = s(72, 72, 952, 952), 210 * k
    grad = Image.new("RGBA", (N, N))
    gd = ImageDraw.Draw(grad)
    for y in range(N):
        t = y / (N - 1)
        c = tuple(int(BG_TOP[i] + (BG_BOT[i] - BG_TOP[i]) * t) for i in range(3)) + (255,)
        gd.line((0, y, N, y), fill=c)
    mask = Image.new("L", (N, N), 0)
    ImageDraw.Draw(mask).rounded_rectangle(tile, radius=rad, fill=255)
    img.paste(grad, (0, 0), mask)
    d = ImageDraw.Draw(img)
    if not small:
        d.rounded_rectangle(tile, radius=rad, outline=LINE + (255,), width=int(6 * k))

    # 카드 위치
    if small:
        card = s(190, 210, 834, 860); cr = 90 * k; band_bottom = 400 * k
    else:
        card = s(236, 246, 788, 812); cr = 72 * k; band_bottom = 398 * k

    # 카드 그림자
    if not small:
        sh = Image.new("RGBA", (N, N), (0, 0, 0, 0))
        ImageDraw.Draw(sh).rounded_rectangle(
            (card[0], card[1] + 26 * k, card[2], card[3] + 26 * k), radius=cr, fill=(0, 0, 0, 150))
        sh = sh.filter(ImageFilter.GaussianBlur(30 * k))
        img.alpha_composite(sh)
        d = ImageDraw.Draw(img)

    # 카드 본체(크림) + 위쪽 노란 띠
    rr(d, card, cr, CREAM + (255,))
    band = Image.new("RGBA", (N, N), (0, 0, 0, 0))
    bm = Image.new("L", (N, N), 0)
    ImageDraw.Draw(bm).rounded_rectangle(card, radius=cr, fill=255)
    ImageDraw.Draw(bm).rectangle((0, band_bottom, N, N), fill=0)
    band.paste(Image.new("RGBA", (N, N), AMBER + (255,)), (0, 0), bm)
    img.alpha_composite(band)
    d = ImageDraw.Draw(img)

    # 달력 고리 구멍 2개
    if not small:
        for cx in (392, 632):
            x, y, r = cx * k, 322 * k, 26 * k
            d.ellipse((x - r, y - r, x + r, y + r), fill=INK + (255,))

    # 체크 표시
    if small:
        pts = [s(330, 632), s(462, 758), s(700, 520)]; w = 104 * k
    else:
        pts = [s(366, 610), s(474, 716), s(668, 522)]; w = 72 * k
    stroke(d, pts, w, INK + (255,))

    return img.resize((size, size), Image.LANCZOS)

out_ico, out_png, out_preview = sys.argv[1], sys.argv[2], sys.argv[3]
sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
frames = {sz: draw(sz, small=(sz <= 32)) for sz in sizes}
big = frames[256]
big.save(out_ico, sizes=[(sz, sz) for sz in sizes],
         append_images=[frames[sz] for sz in sizes if sz != 256])
draw(512, False).save(out_png)

# 미리보기: 어두운/밝은 바탕에 여러 크기
sample = [16, 24, 32, 48, 64, 128, 256]
W = sum(sample) + 40 * (len(sample) + 1)
prev = Image.new("RGBA", (W, 2 * 300), (0, 0, 0, 255))
pd = ImageDraw.Draw(prev)
pd.rectangle((0, 0, W, 300), fill=(0x20, 0x20, 0x20, 255))
pd.rectangle((0, 300, W, 600), fill=(0xF3, 0xF3, 0xF3, 255))
for row in (0, 1):
    x = 40
    for sz in sample:
        prev.alpha_composite(frames[sz], (x, row * 300 + 150 - sz // 2))
        x += sz + 40
prev.save(out_preview)
print("ok")
