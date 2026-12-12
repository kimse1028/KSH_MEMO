# 마스코트 미온 이미지 만들기 (v2.8): 반투명 잡티 제거, 여백 자르기, 앱 아이콘/상단 바/빈 날/달력 뒤 그림
# 사용: python tools/make_mion.py <얼굴.png> <노트 든 SD.png> <전신(검은 배경).png> <출력 폴더>
#       결과 mion.ico, mion-head-48.png, mion-sd-384.png, mion-character-760.png 를 StickyTodo/Assets 로,
#       readme-mion-*.png 는 docs/images 로 (mion-sd.png, mion-face.png)
# 필요: pip install pillow numpy scipy
import struct, io, sys
import numpy as np
from PIL import Image, ImageFilter
from scipy import ndimage

FACE, SD, FULL, OUT = sys.argv[1:5]

def clean_rgba(im, min_keep=0.02):
    a = np.array(im.convert('RGBA'))
    al = a[:, :, 3].astype(np.int32)
    al[al >= 240] = 255          # 안쪽이 250~254로 살짝 비침 -> 불투명
    al[al < 12] = 0              # 거의 안 보이는 잡티
    lab, n = ndimage.label(al > 0)
    sizes = ndimage.sum(np.ones_like(al), lab, range(1, n + 1))
    keep = np.zeros(n + 1, bool)
    biggest = sizes.max()
    for i, s in enumerate(sizes, 1):
        keep[i] = s >= biggest * min_keep
    al[~keep[lab]] = 0           # 떨어진 점(잡티) 지움
    a[:, :, 3] = al.astype(np.uint8)
    a[al == 0, :3] = 0
    out = Image.fromarray(a, 'RGBA')
    return out.crop(out.getbbox())

def resize(im, size):
    # 투명 가장자리가 검게 번지지 않게 premultiplied 로 줄임
    return im.convert('RGBa').resize(size, Image.LANCZOS).convert('RGBA')

def fit_height(im, h):
    w = round(im.width * h / im.height)
    return resize(im, (w, h))

def square(im, pad_ratio):
    side = round(max(im.size) * (1 + pad_ratio))
    canvas = Image.new('RGBA', (side, side), (0, 0, 0, 0))
    canvas.paste(im, ((side - im.width) // 2, (side - im.height) // 2), im)
    return canvas

def icon_frame(sq, s):
    f = resize(sq, (s, s))
    if s <= 32:
        f = f.filter(ImageFilter.UnsharpMask(radius=0.6, percent=60, threshold=1))
    return f

def write_ico(frames, path):
    # 128 이하는 32bit BMP(+AND 마스크), 256은 PNG. 예전 haru.ico 와 같은 구성 (System.Drawing.Icon/WPF 둘 다 읽음)
    blobs = []
    for f in frames:
        s = f.width
        if s >= 256:
            b = io.BytesIO(); f.save(b, 'PNG'); blobs.append(b.getvalue()); continue
        px = np.array(f)
        bgra = px[:, :, [2, 1, 0, 3]][::-1].tobytes()
        row = ((s + 31) // 32) * 4
        mask = bytearray()
        for y in range(s - 1, -1, -1):
            bits = bytearray(row)
            for x in range(s):
                if px[y, x, 3] == 0:
                    bits[x // 8] |= 0x80 >> (x % 8)
            mask += bits
        header = struct.pack('<IiiHHIIiiII', 40, s, s * 2, 1, 32, 0, len(bgra) + len(mask), 0, 0, 0, 0)
        blobs.append(header + bgra + bytes(mask))
    out = struct.pack('<HHH', 0, 1, len(frames))
    offset = 6 + 16 * len(frames)
    for f, b in zip(frames, blobs):
        s = f.width
        out += struct.pack('<BBBBHHII', 0 if s >= 256 else s, 0 if s >= 256 else s, 0, 0, 1, 32, len(b), offset)
        offset += len(b)
    open(path, 'wb').write(out + b''.join(blobs))

def cut_black(im):
    # 검은 배경(테두리와 이어진 아주 어두운 곳)만 투명하게. 신발/양말 같은 안쪽 어두운 색은 남김
    rgb = np.array(im.convert('RGB')).astype(np.int32)
    mx = rgb.max(axis=2)
    dark = mx < 20
    lab, n = ndimage.label(dark)
    border = set(np.unique(np.concatenate([lab[0], lab[-1], lab[:, 0], lab[:, -1]]))) - {0}
    # 머리카락/팔에 둘러싸인 검은 구멍도 배경 (순수 검정에 가까운 덩어리만. 선/양말 같은 짙은 색은 평균이 훨씬 밝음)
    idx = np.arange(1, n + 1)
    areas = ndimage.sum(np.ones_like(mx), lab, idx)
    means = ndimage.mean(mx, lab, idx)
    holes = {i for i, a_, m_ in zip(idx, areas, means) if a_ >= 20 and m_ < 4}
    bg = np.isin(lab, list(border | holes))
    fg = ~bg
    # 가장자리 1~2px 부드럽게: 배경 바로 옆 픽셀은 밝기로 알파 추정 (검은색과 섞인 테두리)
    near = ndimage.binary_dilation(bg, iterations=2) & fg
    alpha = np.where(fg, 255, 0).astype(np.float64)
    est = np.clip((mx - 20) / 70.0, 0, 1)
    alpha[near] = np.maximum(est[near], 0.35) * 255
    a = np.zeros(rgb.shape[:2] + (4,), np.uint8)
    # 섞인 테두리 색 되돌리기 (검정과 섞인 만큼 밝게)
    f = np.where(near, np.clip(alpha / 255.0, 0.35, 1), 1)[..., None]
    a[:, :, :3] = np.clip(rgb / f, 0, 255).astype(np.uint8)
    a[:, :, 3] = alpha.astype(np.uint8)
    a[alpha == 0, :3] = 0
    out = Image.fromarray(a, 'RGBA')
    return clean_rgba(out, min_keep=0.01)

face = clean_rgba(Image.open(FACE))
sd = clean_rgba(Image.open(SD))
full = cut_black(Image.open(FULL))
print('face', face.size, 'sd', sd.size, 'full', full.size)

sq = square(face, 0.03)
sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
frames = [icon_frame(sq, s) for s in sizes]
write_ico(frames, f'{OUT}/mion.ico')
icon_frame(sq, 48).save(f'{OUT}/mion-head-48.png', optimize=True)      # 상단 바 (20px 표시, 2x 이상 선명)
fit_height(sd, 384).save(f'{OUT}/mion-sd-384.png', optimize=True)       # 빈 날, 검색 없음
fit_height(full, 760).save(f'{OUT}/mion-character-760.png', optimize=True)  # 달력 뒤
fit_height(sd, 560).save(f'{OUT}/readme-mion-sd.png', optimize=True)    # README
fit_height(square(face, 0.0), 400).save(f'{OUT}/readme-mion-face.png', optimize=True)
