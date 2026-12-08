#!/bin/sh
export AVALONIA_TELEMETRY_OPTOUT=1
# Builds self-contained RJW Mod Manager for Windows, Linux and macOS and packs them into out/dist.
# Needs the .NET 8 SDK. macOS bundles are ad-hoc signed when rcodesign (apple-codesign) or codesign is available —
# Apple Silicon refuses to start unsigned arm64 programs.
set -e
cd "$(dirname "$0")"
VER=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/App/App.csproj)
OUT=out; DIST=$OUT/dist
rm -rf "$DIST"; mkdir -p "$DIST"

publish() {
  dotnet publish src/App/App.csproj -c Release -r "$1" --self-contained true \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
    -o "$OUT/$1" -v q
}
docs() { cp docs/README_EN.txt docs/README_RU.txt docs/README_ZH.txt docs/README_JA.txt docs/README_KO.txt "$1/"; }

# ---- Windows ----
publish win-x64
W=$OUT/pkg/RJWModManager-windows; rm -rf "$W"; mkdir -p "$W"
cp "$OUT/win-x64/RJWModManager.exe" "$W/"; docs "$W"
(cd "$OUT/pkg" && rm -f "../../$DIST/RJWModManager-$VER-windows-x64.zip" && zip -qr "../../$DIST/RJWModManager-$VER-windows-x64.zip" RJWModManager-windows)

# ---- Linux ----
publish linux-x64
X=$OUT/pkg/RJWModManager-linux; rm -rf "$X"; mkdir -p "$X"
cp "$OUT/linux-x64/RJWModManager" "$X/"; chmod +x "$X/RJWModManager"
cp src/App/Assets/icon-256.png "$X/rjwmodmanager.png"
cat > "$X/rjwmodmanager.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=RJW Mod Manager
Comment=RimWorld + RJW mod manager
Exec=sh -c 'cd "\$(dirname "%k")" && ./RJWModManager'
Icon=rjwmodmanager
Terminal=false
Categories=Game;Utility;
EOF
docs "$X"
tar -C "$OUT/pkg" -czf "$DIST/RJWModManager-$VER-linux-x64.tar.gz" RJWModManager-linux

# ---- macOS (.app bundle) ----
SIGNER=""
if command -v codesign >/dev/null 2>&1; then SIGNER=codesign
elif command -v rcodesign >/dev/null 2>&1; then SIGNER=rcodesign
elif [ -x "$HOME/.cargo/bin/rcodesign" ]; then SIGNER="$HOME/.cargo/bin/rcodesign"; fi
for RID in osx-arm64 osx-x64; do
  publish $RID
  ARCH=${RID#osx-}
  P=$OUT/pkg/mac-$ARCH; rm -rf "$P"; mkdir -p "$P"
  APP="$P/RJWModManager.app"; mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
  cp "$OUT/$RID/RJWModManager" "$OUT/$RID/"*.dylib "$APP/Contents/MacOS/"
  chmod +x "$APP/Contents/MacOS/RJWModManager"
  cp src/App/Assets/icon.icns "$APP/Contents/Resources/RJWModManager.icns"
  cat > "$APP/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>RJW Mod Manager</string>
  <key>CFBundleDisplayName</key><string>RJW Mod Manager</string>
  <key>CFBundleIdentifier</key><string>io.github.rjwmodmanager</string>
  <key>CFBundleExecutable</key><string>RJWModManager</string>
  <key>CFBundleIconFile</key><string>RJWModManager.icns</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$VER</string>
  <key>CFBundleVersion</key><string>$VER</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>LSApplicationCategoryType</key><string>public.app-category.utilities</string>
</dict>
</plist>
EOF
  if [ "$SIGNER" = codesign ]; then codesign --force --deep -s - "$APP"
  elif [ -n "$SIGNER" ]; then "$SIGNER" sign "$APP" >/dev/null
  else echo "WARNING: no code signer — $ARCH bundle is unsigned"; fi
  docs "$P"
  (cd "$P" && zip -qry "../../../$DIST/RJWModManager-$VER-macos-$ARCH.zip" RJWModManager.app README_*.txt)
done

# ---- sources ----
rm -f "$DIST/RJWModManager-$VER-source.zip"
zip -qr "$DIST/RJWModManager-$VER-source.zip" build.sh nuget.config RJWModManager.sln docs src -x "*/bin/*" "*/obj/*"
ls -la "$DIST"
