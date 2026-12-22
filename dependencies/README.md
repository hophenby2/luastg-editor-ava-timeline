# 运行库清单

这五个文件都是普通 Git 文件。构建脚本先核对 [SHA-256](sha256.json)，再将目标平台需要的内容解压到干净的发布目录。Release 中已完成组装。调试配置、模板工程、采样 Lua 和控制器使用本仓库当前源码，更新控制器时不用重建引擎。

| 文件 | 用途 | 来源 |
| --- | --- | --- |
| `luastg-x-metal-arm64.zip` | 原生引擎、Frameworks、Metal 适配、精简战斗库、默认自机和背景 | [Boss Rush HD 的 macOS 移植](https://github.com/hophenby2/bossrush/tree/master/macos) 的 26.11.8v2 构建，使用 [LuaSTG-x 20260913](https://github.com/Xrysnow/LuaSTG-x/releases/tag/20260913) |
| `sub-win-x64.zip` | LuaSTGSub.exe、D3DCompiler、XAudio2、参数压缩库和许可 | [LuaSTG Sub v0.21.129 x64](https://github.com/Legacy-LuaSTG-Engine/LuaSTG-Sub/releases/tag/v0.21.129) 和 [zlib 1.3.2](https://github.com/madler/zlib/tree/v1.3.2) |
| `aex-thlib.zip` | Windows 启动脚本、THlib 脚本、字体、LuaSocket | [LuaSTG aex+](https://github.com/Legacy-LuaSTG-Engine/Bundle-After-Ex-Plus) 0.8.22-beta.2 |
| `aex-plugins.zip` | Windows 自机和背景扩展 | 同版本 PlayerExtensions、StageBackgroundExtensions |
| `thlib-resources.zip` | Windows 基础资源和 Mac 的经典资源查找目录 | 同版本 thlib-resources |

Mac 运行库由 `NativeDebug/lite.py` 从应用构建产物提取。保留游戏循环、兼容层和调试所需资源，未随附完整 Boss Rush 游戏、用户存档、调试缓存或个人工程。Mac 可执行文件的编译路径已去除本机用户名，组装时重新签名。引擎许可在内置调试应用的 `Contents/Resources/licenses` 和 Windows 的 `Sub/license` 中。

AEX 的 `thlib-resources` 和两个扩展包附带的 README 标明部分素材版权未知，仅供学习参考。编辑器的 MIT 许可不适用于这些素材。对外发行自己的游戏时请核对各项授权，并使用自己有权分发的资源。

## 维护者更新依赖

只在需要更换引擎或资源版本时执行。使用 Mac、已构建的兼容版 Boss Rush HD 应用、AEX 发行包的 game 目录（同级保留 doc）、Sub 发行目录、zlib 源码及 MinGW-w64 的 x64 编译器。

```bash
python3 -B packaging/runtimes.py freeze \
  --mac "$MAC_APP" --aex "$AEX_GAME" --sub "$SUB_RELEASE" --zlib "$ZLIB_SOURCE"
```

更新时请检查两个平台的签名、内置示例、运行库许可、资源清单及校验值。普通用户和常规源码构建不需要执行此步骤。
