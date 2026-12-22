#!/bin/bash
set -euo pipefail

task_root="$(cd "$(dirname "$0")/../.." && pwd)"
task_rid="${1:-osx-arm64}"
case "$task_rid" in osx-arm64|osx-x64) ;; *) echo 'Usage: build.sh [osx-arm64|osx-x64]' >&2; exit 2 ;; esac
task_output="$task_root/artifacts/macos/$task_rid"
task_app="$task_output/LuaSTG Editor Ava.app"
mkdir -p "$task_output"
task_staging="$(mktemp -d "$task_output/.build.XXXXXX")"
trap 'rm -rf "$task_staging"' EXIT
task_bundle="$task_staging/LuaSTG Editor Ava.app"
mkdir -p "$task_bundle/Contents/MacOS" "$task_bundle/Contents/Resources"

# Reflection is used to discover nodes, plugins and JSON types. Keep those assemblies intact.
dotnet publish "$task_root/LuaSTGEditorAva/LuaSTGEditorAva.csproj" \
  -c Release -r "$task_rid" --self-contained true \
  -p:PublishTrimmed=false -p:PublishSingleFile=false \
  --artifacts-path "$task_staging/obj" -o "$task_bundle/Contents/MacOS"
cp "$task_root/packaging/macos/Info.plist" "$task_bundle/Contents/Info.plist"
cp "$task_root/LICENSE" "$task_bundle/Contents/Resources/LICENSE"
date '+%Y%m%d-%H%M%S' > "$task_bundle/Contents/MacOS/macos-build.txt"

if [[ "$(uname -s)" == Darwin ]]; then
  task_version="$(sed -n 's/.*<Version>\([^<]*\)<\/Version>.*/\1/p' "$task_root/Directory.Build.props")"
  /usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $task_version" "$task_bundle/Contents/Info.plist"
  /usr/libexec/PlistBuddy -c "Set :CFBundleVersion $task_version" "$task_bundle/Contents/Info.plist"
  if [[ "$task_rid" == osx-arm64 ]]; then
    /usr/libexec/PlistBuddy -c "Set :LSMinimumSystemVersion 15.0" "$task_bundle/Contents/Info.plist"
    python3 -B "$task_root/packaging/runtimes.py" macos "$task_bundle"
  fi
  task_iconset="$task_staging/AppIcon.iconset"
  mkdir -p "$task_iconset"
  for task_size in 16 32 128 256 512; do
    sips -z "$task_size" "$task_size" "$task_root/LuaSTGEditorAva/Assets/Icons/AppIcon.png" \
      --out "$task_iconset/icon_${task_size}x${task_size}.png" >/dev/null
    task_double=$((task_size * 2))
    sips -z "$task_double" "$task_double" "$task_root/LuaSTGEditorAva/Assets/Icons/AppIcon.png" \
      --out "$task_iconset/icon_${task_size}x${task_size}@2x.png" >/dev/null
  done
  iconutil -c icns "$task_iconset" -o "$task_bundle/Contents/Resources/AppIcon.icns"
  codesign --force --deep --sign - "$task_bundle"
  codesign --verify --deep --strict "$task_bundle"
  task_zip="LuaSTG-Editor-Ava-$task_rid.zip"
  # .NET 托管程序集的签名位于文件扩展属性，解压后也必须保留。
  ditto -c -k --keepParent --sequesterRsrc "$task_bundle" "$task_staging/$task_zip"
  ditto -xk "$task_staging/$task_zip" "$task_staging/verify"
  codesign --verify --deep --strict "$task_staging/verify/LuaSTG Editor Ava.app"
  mv "$task_staging/$task_zip" "$task_output/$task_zip"
  echo "Built: $task_output/$task_zip"
fi

if [[ -d "$task_app" ]]; then rm -rf "$task_app"; fi
mv "$task_bundle" "$task_app"
echo "Built: $task_app"
