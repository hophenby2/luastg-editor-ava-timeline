LuaSTG Editor Ava 0.78.3 · Windows x64 · LuaSTG Sub 0.21.129

将整个压缩包解压到有写入权限的文件夹，双击 LuaSTGEditorAva.exe。无需另装 .NET、Python 或 Wine。请保留 Sub 子目录。

打开 .lstges 或 .lstgproj，在工具栏、Compile 菜单或节点右键菜单中选择“符卡控制器”。选定符卡、种子、自机位置和帧数，点击“开始采样”。默认同时采集对象参数和帧内循环变量。点选对象后可查看 self、local、任务、循环和下属对象，Ctrl+C 复制选中行。滚轮缩放，拖动时间轴或用左右键逐帧查看。

控制器使用内置发行版和 AEX 0.8.22-beta.2 的 THlib。为了保证采样起点一致，默认使用灵梦、自机不射击。曲线激光采用 Sub 的 SampleByTime 读取路径，宽度显示对象当前的 w。不同引擎和 THlib 版本的弹道可能不同。
采样期间 Sub 可能短暂显示窗口。请等编辑器显示采样完成。单次最多 36000 帧或 384 MiB，密集场景可先缩短时长或关闭参数采样。

Run、Test SpellCard、Test from scene node 默认使用内置 Sub 调试，启动前把完整工程发布到 Sub\mod\模组名。可在 Settings → Compiler 修改文件夹输出目录。单独使用控制器不发布 mod。调试副本复用 Sub\NativeDebug\current，日志在 Sub\engine.log。请勿将工程源文件放入调试缓存或发布目录。

本包内含 Sub 发行版引擎、AEX 的脚本及资源、PlayerExtensions 和 StageBackgroundExtensions 插件。自定义工程仍需自行携带其资源和其他插件。

在 Mac 上用 Wine 测试 Windows 版
已在 CrossOver 的 64 位容器、D3DMetal 模式下验证符卡采样。用容器运行解压目录顶层的 LuaSTGEditorAva.exe，保留完整目录。原版 Wine 11 在本机未通过 Sub 的显卡检测。
Wine 环境下，控制器在图形设备初始化前运行 Sub 的帧逻辑、对象池和碰撞检测。图片声明用于设置碰撞盒，自动读取纹理尺寸目前支持 PNG。不会播放音频或渲染粒子，依赖渲染、音频或粒子数量的脚本可能有差异。普通游戏调试需要 Direct2D，在本机的 Wine 中无法启动游戏画面，请在 Windows 上使用。
