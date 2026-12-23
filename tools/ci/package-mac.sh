#!/usr/bin/env bash
# KSH Mac 판 묶기: publish -> "<앱 이름>.app" -> .dmg  (ksh.yml 의 mac 단계, macOS 러너에서)
#   쓰는 법: tools/ci/package-mac.sh <note|source|usage|client> <버전> <osx-arm64|osx-x64>
#   결과: KSHNote-<버전>-mac-arm64.dmg / KSHSource-... / KSHUsage-... / KSHClient-...  (KSH Client Mac 판이 이 이름으로 찾음)
#   원래(3.4): tools/ci/package-mac.sh <버전> <rid> 로 KSH Note 하나만
# 서명: Apple 개발자 인증서가 없어서 ad-hoc 서명만 (Apple Silicon 은 서명 없는 실행 파일을 아예 안 켬).
#       그래서 브라우저로 받은 dmg 는 처음 켤 때 "확인되지 않은 개발자" 경고가 뜸 -> 릴리스 설명에 여는 법 적음
#       (KSH Client 가 받아서 넣은 앱은 "인터넷에서 받음" 표시가 없어서 경고 없이 켜짐)
set -euo pipefail
KEY="$1"
VERSION="$2"
RID="$3"
ARCH="${RID#osx-}"
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"

# 앱 목록: 프로젝트, 실행 파일(= AssemblyName = Info.plist 의 CFBundleExecutable), .app 이름, 릴리스 파일 앞부분, Info.plist·아이콘 폴더
case "$KEY" in
  note)   PROJECT="KSHNote/KSHNote.csproj";                        EXE="StickyTodo";    NAME="KSH Note";   PREFIX="KSHNote";   MACOS="KSHNote/macos" ;;
  source) PROJECT="KSHSource/KSHSource.csproj";                    EXE="HinamizawaGit"; NAME="KSH Source"; PREFIX="KSHSource"; MACOS="KSHSource/macos" ;;
  usage)  PROJECT="KSHUsage/KSHUsage.Avalonia/KSHUsage.Avalonia.csproj"; EXE="KSHUsage"; NAME="KSH Usage"; PREFIX="KSHUsage"; MACOS="KSHUsage/KSHUsage.Avalonia/macos" ;;
  client) PROJECT="KSHClient.Avalonia/KSHClient.Avalonia.csproj"; EXE="KSHClient";     NAME="KSH Client"; PREFIX="KSHClient"; MACOS="KSHClient.Avalonia/macos" ;;
  *) echo "모르는 앱: $KEY (note|source|usage|client)"; exit 2 ;;
esac

WORK="$ROOT/publish/mac-$KEY-$ARCH"
APP="$WORK/dmg/$NAME.app"
DMG="$ROOT/$PREFIX-$VERSION-mac-$ARCH.dmg"

rm -rf "$WORK"
# 단일 파일: .NET dll 은 전부 실행 파일 하나 안에, 네이티브 .dylib 만 옆에.
# Contents/MacOS 에 Mach-O 파일만 남아야 서명이 됨 (dll 이 따로 있으면 "code object is not signed at all (System.*.dll)")
dotnet publish "$ROOT/$PROJECT" -c Release -r "$RID" --self-contained true \
  -p:Version="$VERSION" -p:UseAppHost=true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false \
  -p:DebugType=None -o "$WORK/bin"
ls -la "$WORK/bin"

mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -a "$WORK/bin/." "$APP/Contents/MacOS/"
cp "$ROOT/$MACOS/AppIcon.icns" "$APP/Contents/Resources/AppIcon.icns"
sed "s/__VERSION__/$VERSION/g" "$ROOT/$MACOS/Info.plist" > "$APP/Contents/Info.plist"
plutil -lint "$APP/Contents/Info.plist"
chmod +x "$APP/Contents/MacOS/$EXE"
rm -f "$APP/Contents/MacOS/"*.pdb

# Mach-O 가 아닌 파일(설정 json 등)이 MacOS 폴더에 남으면 서명이 깨짐 -> 미리 알림
for f in "$APP/Contents/MacOS/"*; do
  if ! file -b "$f" | grep -q "Mach-O"; then
    echo "::error title=$NAME.app::Contents/MacOS 에 Mach-O 가 아닌 파일: $(basename "$f")"
    exit 1
  fi
done

# 안쪽 .dylib 부터 하나씩 ad-hoc 서명 -> 실행 파일 -> .app (Avalonia 안내대로 --deep 안 씀)
for f in "$APP/Contents/MacOS/"*.dylib "$APP/Contents/MacOS/$EXE"; do
  [ -e "$f" ] || continue
  codesign --force --sign - "$f"
done
codesign --force --sign - "$APP"
codesign --verify --verbose=2 "$APP"

# 묶은 앱이 진짜 켜지는지: 이 러너와 같은 칩이면 .app 안의 실행 파일로 점검 모드를 한 번 돌림 (단일 파일 확인)
if [ "$(uname -m)" = "$ARCH" ] || { [ "$(uname -m)" = "x86_64" ] && [ "$ARCH" = "x64" ]; }; then
  "$APP/Contents/MacOS/$EXE" --snapshot "$WORK/smoke" > "$WORK/smoke.log" 2>&1 || true
  if [ ! -f "$WORK/smoke/ok.txt" ]; then
    echo "::error title=$NAME.app 점검::$(head -n 1 "$WORK/smoke/error.txt" 2>/dev/null || echo '켜지지 않음')"
    tail -n 30 "$WORK/smoke.log" || true
    exit 1
  fi
  echo "::notice title=$NAME.app ($ARCH)::묶은 앱 점검 통과 · $(cat "$WORK/smoke/version.txt" 2>/dev/null || echo "$VERSION")"
fi

# .dmg: 열면 왼쪽에 앱, 오른쪽에 Applications 바로가기 (끌어다 놓으면 설치)
ln -s /Applications "$WORK/dmg/Applications"
rm -f "$DMG"
# 원래: hdiutil create -volname "$NAME" -srcfolder "$WORK/dmg" -ov -format UDZO "$DMG"
# 크기를 안 주면 hdiutil 이 딱 맞게 어림하다가 가끔 모자라서 멈춤 (v3.6.0 KSH Usage: No space left on device).
# 넉넉히 줘도 압축하는 형식이라 .dmg 는 안 커짐
SIZE=$(( $(du -sm "$WORK/dmg" | cut -f1) + 80 ))
hdiutil create -volname "$NAME" -srcfolder "$WORK/dmg" -size "${SIZE}m" -ov -format UDZO "$DMG"
ls -la "$DMG"
