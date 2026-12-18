#!/usr/bin/env bash
# KSH Note Mac 판 (3.4): publish -> "KSH Note.app" -> .dmg  (ksh.yml 의 mac 단계, macOS 러너에서)
#   쓰는 법: tools/ci/package-mac.sh <버전> <osx-arm64|osx-x64>
#   결과: KSHNote-<버전>-mac-arm64.dmg / KSHNote-<버전>-mac-x64.dmg
# 서명: Apple 개발자 인증서가 없어서 ad-hoc 서명만 (Apple Silicon 은 서명 없는 실행 파일을 아예 안 켬).
#       그래서 처음 켤 때 "확인되지 않은 개발자" 경고가 뜸 -> 릴리스 설명에 여는 법 적음
set -euo pipefail
VERSION="$1"
RID="$2"
ARCH="${RID#osx-}"
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
WORK="$ROOT/publish/mac-$ARCH"
APP="$WORK/dmg/KSH Note.app"
DMG="$ROOT/KSHNote-$VERSION-mac-$ARCH.dmg"

rm -rf "$WORK"
dotnet publish "$ROOT/KSHNote/KSHNote.csproj" -c Release -r "$RID" --self-contained true \
  -p:Version="$VERSION" -p:UseAppHost=true -o "$WORK/bin"

mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -a "$WORK/bin/." "$APP/Contents/MacOS/"
cp "$ROOT/KSHNote/macos/AppIcon.icns" "$APP/Contents/Resources/AppIcon.icns"
sed "s/__VERSION__/$VERSION/g" "$ROOT/KSHNote/macos/Info.plist" > "$APP/Contents/Info.plist"
plutil -lint "$APP/Contents/Info.plist"
chmod +x "$APP/Contents/MacOS/StickyTodo"
rm -f "$APP/Contents/MacOS/"*.pdb

# 안쪽 파일부터 하나씩 ad-hoc 서명, 마지막에 .app (Avalonia 안내: --deep 은 안 씀)
find "$APP/Contents/MacOS" -type f \( -name '*.dylib' -o -name 'StickyTodo' \) -print0 |
  while IFS= read -r -d '' f; do codesign --force --sign - "$f"; done
codesign --force --sign - "$APP"
codesign --verify --verbose=2 "$APP"

# .dmg: 열면 왼쪽에 앱, 오른쪽에 Applications 바로가기 (끌어다 놓으면 설치)
ln -s /Applications "$WORK/dmg/Applications"
rm -f "$DMG"
hdiutil create -volname "KSH Note" -srcfolder "$WORK/dmg" -ov -format UDZO "$DMG"
ls -la "$DMG"
