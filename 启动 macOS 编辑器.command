#!/bin/bash
set -euo pipefail
task_root="$(cd "$(dirname "$0")" && pwd)"
if [[ "$(uname -m)" == arm64 ]]; then task_rid=osx-arm64; else task_rid=osx-x64; fi
task_app="$task_root/artifacts/macos/$task_rid/LuaSTG Editor Ava.app"
if [[ ! -d "$task_app" ]]; then "$task_root/packaging/macos/build.sh" "$task_rid"; fi
if [[ "$#" -gt 0 ]]; then open -a "$task_app" "$@"; else open "$task_app"; fi
