# LuaSTG Editor Ava Timeline

在编辑器里选择一张符卡，指定种子和自机起点，逐帧检查弹幕、激光、对象和 Lua 变量。支持 `.lstges`、`.lstgproj`，保留节点编辑、关卡调试和文件夹 mod 打包。

## 下载

| 平台 | 完整包 | 启动方式 |
| --- | --- | --- |
| macOS 15 及以上，Apple Silicon | [下载 Mac 版](https://github.com/hophenby2/luastg-editor-ava-timeline/releases/latest/download/LuaSTG-Editor-Ava-osx-arm64.zip) | 用 Finder 解压，打开 `LuaSTG Editor Ava.app` |
| Windows 10 / 11，x64 | [下载 Windows 版](https://github.com/hophenby2/luastg-editor-ava-timeline/releases/latest/download/LuaSTG-Editor-Ava-Sub-win-x64.zip) | 完整解压到可写目录，运行顶层 `LuaSTGEditorAva.exe` |

两个包均包含 .NET 8、Avalonia、编辑器模板、引擎和调试所需脚本与资源。正常运行、打包和符卡控制器无需另装 SDK、Python、Wine、Boss Rush HD 或 AEX。Windows 版请保留整个 `Sub` 文件夹。自定义工程用到的外部插件、字体和素材仍需随工程提供。

[发行记录和 SHA-256 校验值](https://github.com/hophenby2/luastg-editor-ava-timeline/releases) · [Mac 使用说明](MACOS.md) · [Windows 使用说明](packaging/windows/README.txt) · [依赖来源](dependencies/README.md)

Mac 版采用本地临时签名，未经过 Apple 公证。首次打开可能出现系统安全提示。请核对来源和校验值，参照 [Apple 说明](https://support.apple.com/zh-cn/102445) 处理。请只运行可信工程，调试和采样会执行工程里的 Lua 代码。

## 用示例查看第一条弹道

1. 在新建文件窗口选择本地模板 **Timeline Demo**，另存到工作目录。也可以打开自己的工程。
2. 通过工具栏、Compile 或节点右键菜单打开 **符卡控制器**，选择 `Spiral`。设种子为 `817`，自机起点为 `(44, -145)`，帧数为 `150`。
3. 保持 **采样参数** 和 **采样帧内循环变量** 勾选，点击 **开始采样**。
4. 跳到第 61 帧，点选 Boss，展开参数面板，可以看到 `self.wave`、任务局部变量、16 次循环及下属对象。拖动时间轴或用左右方向键逐帧查看，空格播放和暂停。

每次采样只运行所选符卡，保留它需要的公共定义。自机不射击且受保护。起点按游戏坐标设置，回放使用已记录的逻辑帧。更换设置后需要重新采样。单次上限为 36,000 帧或 384 MiB。密集场景可以减少帧数或关闭参数采样。

## 调试和打包

- **Run**、**Test SpellCard**、**Test from scene node** 在启动前把完整工程发布为文件夹 mod。单独打开控制器采样不会发布 mod。
- 在 **Settings → Compiler** 设置输出目录。Windows 默认为 `Sub/mod`。Mac 优先使用已有的 AEX 目录，否则使用 `~/Library/Application Support/LuaSTG Editor Ava/mod`。
- 调试工作区固定复用 `NativeDebug/current`。发布时旧的同名 mod 备份到输出目录同级的 `.ava-mod-backups`。请将工程源文件放在这些目录之外。
- Mac 使用 LuaSTG-x / Metal，Windows 使用 LuaSTG Sub 0.21.129 / AEX 0.8.22-beta.2。两套引擎的随机数、对象和碰撞实现存在差别，同一种子不保证跨平台轨迹一致。

## 从源码构建

使用 .NET SDK 10 和 Python 3.9 或更新版本。首次还原 NuGet 包需要联网。仓库已包含 [五个运行库压缩包和校验清单](dependencies/)，常规构建直接使用它们。

```bash
git clone https://github.com/hophenby2/luastg-editor-ava-timeline.git
cd luastg-editor-ava-timeline
```

在 Apple Silicon Mac 上安装 Xcode 命令行工具后运行以下命令。产物在 `artifacts/macos/osx-arm64/`。

```bash
bash packaging/macos/build.sh osx-arm64
```

在 Windows 上运行以下命令。产物在 `artifacts/windows/`。

```powershell
py -3 packaging/runtimes.py windows
```

也可以在 Mac 或 Linux 上运行 `bash packaging/windows/build.sh` 交叉构建 Windows 版。直接运行 `dotnet publish` 不会组装游戏引擎。两端验证命令见 [BUILD.md](BUILD.md)。

## 来源

本分支基于 [burpdev/LuaSTG-Editor-Ava](https://github.com/burpdev/LuaSTG-Editor-Ava/tree/2b695b40b9c1a1e124e21631b07639b24b90c406)，沿用 [LuaSTG Editor Sharp X](https://github.com/Sharp-X-Team/LuaSTG-Editor-Sharp-X) 的工程与节点体系。编辑器代码适用仓库内的 [MIT 许可证](LICENSE)。第三方引擎、框架、字体、音乐和图像保留各自的许可与来源说明。
