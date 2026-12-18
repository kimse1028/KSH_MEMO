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
# 단일 파일: .NET dll 은 전부 실행 파일 하나(StickyTodo) 안에, 네이티브 .dylib 만 옆에.
# Contents/MacOS 에 Mach-O 파일만 남아야 서명이 됨 (dll 이 따로 있으면 "code object is not signed at all (System.*.dll)")
dotnet publish "$ROOT/KSHNote/KSHNote.csproj" -c Release -r "$RID" --self-contained true \
  -p:Version="$VERSION" -p:UseAppHost=true -p:PublishSingleFile=true -p:DebugType=None -o "$WORK/bin"
ls -la "$WORK/bin"

mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -a "$WORK/bin/." "$APP/Contents/MacOS/"
cp "$ROOT/KSHNote/macos/AppIcon.icns" "$APP/Contents/Resources/AppIcon.icns"
sed "s/__VERSION__/$VERSION/g" "$ROOT/KSHNote/macos/Info.plist" > "$APP/Contents/Info.plist"
plutil -lint "$APP/Contents/Info.plist"
chmod +x "$APP/Contents/MacOS/StickyTodo"
rm -f "$APP/Contents/MacOS/"*.pdb

# 안쪽 .dylib 부터 하나씩 ad-hoc 서명 -> 실행 파일 -> .app (Avalonia 안내대로 --deep 안 씀)
for f in "$APP/Contents/MacOS/"*.dylib "$APP/Contents/MacOS/StickyTodo"; do
  codesign --force --sign - "$f"
done
codesign --force --sign - "$APP"
codesign --verify --verbose=2 "$APP"

# 묶은 앱이 진짜 켜지는지: 이 러너와 같은 칩이면 .app 안의 실행 파일로 점검 모드를 한 번 돌림 (단일 파일 확인)
if [ "$(uname -m)" = "$ARCH" ] || { [ "$(uname -m)" = "x86_64" ] && [ "$ARCH" = "x64" ]; }; then
  "$APP/Contents/MacOS/StickyTodo" --snapshot "$WORK/smoke" > /dev/null 2>&1 || true
  if [ ! -f "$WORK/smoke/ok.txt" ]; then
    echo "::error title=KSH Note.app 점검::$(head -n 1 "$WORK/smoke/error.txt" 2>/dev/null || echo '켜지지 않음')"
    exit 1
  fi
  echo "::notice title=KSH Note.app ($ARCH)::묶은 앱 점검 통과 · $(cat "$WORK/smoke/version.txt")"
fi

# .dmg: 열면 왼쪽에 앱, 오른쪽에 Applications 바로가기 (끌어다 놓으면 설치)
ln -s /Applications "$WORK/dmg/Applications"
rm -f "$DMG"
hdiutil create -volname "KSH Note" -srcfolder "$WORK/dmg" -ov -format UDZO "$DMG"
ls -la "$DMG"
