# 构建和验证

[README](README.md) 介绍发行包与平台要求。源码需要 .NET SDK 10 和 Python 3.9 以上版本，首次还原 NuGet 包需要联网。所有引擎和运行资源都在 [dependencies](dependencies/README.md) 中。Windows 版既能在 Windows 上构建，也能从 Mac 交叉发布。Mac 版需要 Apple Silicon、macOS 15 及 Xcode 命令行工具。

## Mac

```bash
bash packaging/macos/build.sh osx-arm64
app="$PWD/artifacts/macos/osx-arm64/LuaSTG Editor Ava.app"
codesign --verify --deep --strict "$app"
exe="$app/Contents/MacOS/LuaSTGEditorAva"
demo="$app/Contents/MacOS/Templates/Timeline Demo.lstges"
"$exe" --smoke-test
"$exe" --native-debug-smoke "$demo" --timeline --seed 817 --x 44 --y -145 --frames 150 --inspect-frame 61
"$exe" --native-debug-smoke "$demo" --spell --mod-directory "$PWD/artifacts/check/mod"
```

脚本把内置预览应用放在 `Contents/Helpers`，单独签名后再签名外层编辑器。打包会保留托管程序集的扩展属性，并在临时目录解压后再次验证。手动打包请使用 `ditto -c -k --sequesterRsrc --keepParent`。运行调试需要图形会话。

## Windows

在源码根目录的 PowerShell 中执行。尽量使用较短的目录，以便旧版 Windows 工具处理嵌套资源路径。

```powershell
py -3 packaging/runtimes.py windows
Expand-Archive -Path artifacts/windows/*.zip -DestinationPath artifacts/check
Set-Location artifacts/check/LuaSTG-Editor-Ava-Sub-win-x64
Start-Process .\LuaSTGEditorAva.exe -Wait -ArgumentList '--smoke-test' -RedirectStandardOutput checks.log
Get-Content checks.log
Start-Process .\LuaSTGEditorAva.exe -Wait -ArgumentList '--native-debug-smoke "Templates\Timeline Demo.lstges" --timeline --seed 817 --x 44 --y -145 --frames 150 --inspect-frame 61' -RedirectStandardOutput timeline.log -RedirectStandardError errors.log
Get-Content timeline.log, errors.log
```

原生 Windows 的游戏调试使用 Sub 的正常图形入口，需要支持 Direct3D 11 和 Direct2D 的图形环境。Wine 下独立采样和命令行自检使用无窗口路径，保留 Sub 对象池、物理和碰撞逻辑。依赖渲染、音频或粒子系统的脚本存在差异。Mac 请优先使用原生发行包。

## 核对结果

- `--smoke-test` 验证模板往返读写、编译、节点编辑、参数探针、文件夹打包和插件注册。
- 示例的 `TIMELINE` 应显示 `frames=150` 和非零弹幕峰值。第 61 帧的 `PARAMETERS` 应包含 `wave`、`direction`、`speed` 以及 16 次循环。同一平台再加上 `--no-parameters --no-loop-variables`，轨迹哈希应保持不变。
- `--spell` 自检会发布完整示例 mod 并进入符卡调试，执行 240 帧后检查自机和弹幕。运行前请先退出已有的调试预览。
- GitHub Actions 的 [Timeline release checks](.github/workflows/timeline.yml) 可手动验证两端的原生构建、解压、编辑器自检和打包。图形窗口、交互及弹道需在具备相应 GPU 的环境中验证。
