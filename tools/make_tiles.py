# KSH Mahjong 패 그림 만들기 (3.6): riichi-mahjong-tiles (CC0, https://github.com/FluffyStuff/riichi-mahjong-tiles) 의 Export/Regular PNG 를
# 앱이 쓰는 번호 이름(0~36.png)과 크기(180x240)로 줄임. 패 바탕(상아색 판)은 앱이 직접 그리므로 무늬만 씀
# 쓰는 법: python3 tools/make_tiles.py <riichi-mahjong-tiles 폴더> KSHMahjong/KSHMahjong/Assets/Tiles
import sys
from pathlib import Path
from PIL import Image

NAMES = [f"{s}{n}" for s in ("Man", "Pin", "Sou") for n in range(1, 10)] \
    + ["Ton", "Nan", "Shaa", "Pei", "Haku", "Hatsu", "Chun"] \
    + ["Man5-Dora", "Pin5-Dora", "Sou5-Dora"]          # 34~36 = 적도라 (KSHMahjong.Core/Tiles.cs 와 같은 번호)

src, out = Path(sys.argv[1]) / "Export" / "Regular", Path(sys.argv[2])
out.mkdir(parents=True, exist_ok=True)
for i, name in enumerate(NAMES):
    Image.open(src / f"{name}.png").convert("RGBA").resize((180, 240), Image.LANCZOS).save(out / f"{i}.png")
print(len(NAMES), "장")
