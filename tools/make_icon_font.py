# KSH 아이콘 글꼴 (Mac 판, 3.5): Windows 의 Segoe Fluent Icons 와 같은 글자 번호에 Fluent UI System Icons(MIT) 모양을 넣은 작은 글꼴
# WPF 판 코드가 쓰는 "\uE73E" 같은 아이콘 글자를 그대로 쓰려고 만듦 (Segoe 글꼴은 Mac 에 없고 다시 배포도 못 함)
# 쓰는 법: python3 tools/make_icon_font.py <@fluentui/svg-icons 의 icons 폴더> Shared/Avalonia/KshIcons.ttf
#   (npm pack @fluentui/svg-icons 로 받음. 아이콘을 더 쓰면 아래 표에 한 줄 더하고 다시 만듦)
import sys
from pathlib import Path
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.pens.cu2quPen import Cu2QuPen
from fontTools.pens.transformPen import TransformPen
from fontTools.svgLib.path import SVGPath

# Segoe 글자 번호 -> Fluent 아이콘 (20 regular)
MAP = {
    0xE73E: "checkmark",          # CheckMark
    0xE8FB: "checkmark",          # Accept
    0xE710: "add",                # Add
    0xE738: "subtract",           # Remove
    0xE921: "subtract",           # ChromeMinimize
    0xE922: "maximize",           # ChromeMaximize
    0xE923: "square_multiple",    # ChromeRestore
    0xE8BB: "dismiss",            # ChromeClose
    0xE711: "dismiss",            # Cancel
    0xE76B: "chevron_left",
    0xE76C: "chevron_right",
    0xE70D: "chevron_down",
    0xE70E: "chevron_up",
    0xE72B: "arrow_left",         # Back
    0xE72A: "arrow_right",        # Forward
    0xE712: "more_horizontal",    # More
    0xE713: "settings",
    0xE72C: "arrow_clockwise",    # Refresh
    0xE895: "arrow_sync",         # Sync
    0xE896: "arrow_download",     # Download
    0xE898: "arrow_upload",       # Upload
    0xE8AB: "arrow_swap",         # Switch
    0xE97A: "arrow_reply",        # Reply
    0xE8C8: "copy",
    0xE943: "code",
    0xE91B: "image",              # Photo
    0xE90A: "comment",
    0xE8EC: "tag",
    0xE8A7: "open",               # OpenInNewWindow
    0xE838: "folder_open",
    0xE81C: "history",
    0xE823: "clock",              # Recent
    0xE7BA: "warning",
    0xE783: "error_circle",       # Error
    0xE946: "info",
    0xE7B8: "box",                # Package
    0xE774: "globe",
    0xE753: "cloud",
    0xE739: "checkbox_unchecked", # Checkbox
    0xE73A: "checkbox_checked",   # CheckboxComposite
    0xE72E: "lock_closed",        # Lock
    0xE71B: "link",
    0xE8B7: "folder",             # Folder
    0xE721: "search",             # Search
    0xE718: "pin",                # Pin
    0xE77A: "pin_off",            # Unpin
    0xE74D: "delete",             # Delete
    0xE70F: "edit",               # Edit
    0xE768: "play",               # Play
    0xE71A: "stop",               # Stop
    0xE769: "pause",              # Pause
    0xE8E5: "document",           # OpenFile
    0xE756: "window_console",     # CommandPrompt
    0xE890: "eye",                # View
}

src, out = Path(sys.argv[1]), Path(sys.argv[2])
UPM = 1000
S = UPM / 20.0   # 20x20 그림 -> 글자 칸 하나 가득

glyphs = {".notdef": TTGlyphPen(None).glyph()}
cmap = {}
order = [".notdef"]
for code, name in sorted(MAP.items()):
    gname = f"u{code:04X}"
    pen = TTGlyphPen(None)
    # SVG(아래로 y) -> 글꼴(위로 y). 바탕선 아래로 0.2 내려서 글자 가운데쯤에 오게
    tp = TransformPen(Cu2QuPen(pen, 0.5, reverse_direction=True), (S, 0, 0, -S, 0, UPM * 0.8))
    SVGPath(str(src / f"{name}_20_regular.svg")).draw(tp)
    glyphs[gname] = pen.glyph()
    cmap[code] = gname
    order.append(gname)

fb = FontBuilder(UPM, isTTF=True)
fb.setupGlyphOrder(order)
fb.setupCharacterMap(cmap)
fb.setupGlyf(glyphs)
fb.setupHorizontalMetrics({g: (UPM, 0) for g in order})
fb.setupHorizontalHeader(ascent=800, descent=-200)
fb.setupNameTable({"familyName": "KSH Icons", "styleName": "Regular",
                   "copyright": "Glyphs from Fluent UI System Icons, Copyright (c) Microsoft Corporation, MIT License"})
fb.setupOS2(sTypoAscender=800, sTypoDescender=-200, sTypoLineGap=0, usWinAscent=800, usWinDescent=200)
fb.setupPost()
fb.save(str(out))
print("ok", out, len(cmap), "glyphs")
