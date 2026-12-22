# macOS 版

需要 Apple Silicon 和 macOS 15 或更新版本。内置的音频、图像和 LuaJIT 库要求 macOS 15。Intel Mac 没有对应的内置 Metal 调试库。

从 [Releases](https://github.com/hophenby2/luastg-editor-ava-timeline/releases) 下载 `LuaSTG-Editor-Ava-osx-arm64.zip`，用 Finder 解压，打开 `LuaSTG Editor Ava.app`。也可以将整个应用拷贝到“应用程序”。请保留应用内部的文件和签名属性。应用使用本地临时签名，未经过 Apple 公证。

快捷键支持 ⌘N、⌘O、⌘S、⌘⇧S、⌘W、⌘Z、⌘⇧Z、⌘X/C/V。
原有 Ctrl 快捷键仍可使用。Mac 的退格键也可删除选中的节点。
文件菜单与工具栏使用原生文件选择/保存对话框。

Insert Before / After 在选中节点前后插入同级节点，选中 Repeat 等容器时也不改变层级。
需要插入循环内部时选择 Insert As Child。目标位置不允许该节点时会提示，避免自动改变循环范围。

右键节点的 Switch Ban 切换该节点是否参与编译，禁用后灰显并显示“已禁用”。
再次切换可恢复，也支持撤销、重做和保存。不可禁用的节点会禁用该菜单项。

## 打开工程

通过 Open 打开 `.lstges` 或 `.lstgproj`。也支持向应用传递文件路径，以及 Finder 的“打开方式”。
保存与 Lua 导出沿用 Ava/Sharp-X 的节点实现和文件格式。
原版 Sharp 与 Sharp-X 的部分节点定义不同，实际项目迁移时请先另存副本并查看错误列表。

## 符卡控制器

选中一张符卡或其子节点，点击工具栏的 **符卡控制器**。右键菜单和 Compile 菜单也有相同入口。
下拉列表包含当前文件及工程引用文件中已启用的符卡。只编译选中的 Boss 和符卡，保留公共代码、对象、弹型和资源定义，跳过关卡和其他符卡。

1. 输入随机种子和自机坐标，或用“设置起点”在画布点选。X 范围为 −184 到 184，Y 范围为 −208 到 192。按住 Shift 点击可重新选点。
2. 点击“开始采样”。自机受保护且不射击，种子同时用于引擎 ran 和 Lua math.random。第 1 帧是符卡 init 开始执行的逻辑帧。默认帧数根据符卡时长计算，动态时长可手动填写。
3. 拖动弹幕密度图或下方滑块，或输入帧号跳转。空格播放和暂停，左右键逐帧，Home 和 End 跳至首尾。支持 0.25× 到 2× 播放。
4. 点选画布或列表中的对象，检查坐标、速度、角度、分组和最近 60 帧轨迹。可以按类型、类名或 #编号筛选，滚轮缩放，拖动平移。画布显示逻辑位置和激光路径，判定尺寸来自对象属性。自定义碰撞脚本和纯渲染特效可能没有对应的几何形状。

修改种子、起点或符卡后点击“重新采样”。时间轴用于回看已采集的帧。每次采样复用应用内的原生引擎和 `NativeDebug/current/` 中的工作区，启动前会关闭现有调试预览，不发布到 game/mod。单次上限为 36000 帧或 384 MiB，达到任一上限后仍可查看已有帧。关闭窗口或重新采样会释放旧帧数据。

### 对象参数

两个选项默认勾选，可分别关闭。更改后点击“重新采样”生效。两项都关闭时只保留原有位置、判定和激光记录。

- **采样参数** 记录创建参数、每帧结束时的 `self` 属性、任务调用栈、局部变量和闭包引用的外层变量。工程回调中已经退出的作用域会另列为“本帧 local”。
- **采样帧内循环变量** 逐次记录采样工程中的 Repeat、Advanced Repeat、`for`、`while` 和 `repeat ... until`。循环记录对应本轮正文结束时的值，Repeat 的变量还未执行下一步递增。跨帧等待时，当前停留的进度在“帧末”，本轮结束后才会出现该轮记录。只开启这一项也可查看循环记录。

点选对象，在右侧展开任务、嵌套表、下属对象或某次迭代。任务路径中的点分隔父任务和子任务。
行号对应本次编译的 Lua，`L` 代表 `_editor_output.lua`。输入变量名或值可筛选，选中行按 ⌘C 复制。左、右键切帧，面板会随选定对象更新。

参数按帧压缩，随原采样文件释放。密集弹幕会增加采样时间和记录体积，可缩短帧数或只勾选需要的选项。
对象引用显示为编号，循环引用指向已经记录的路径。函数和原生资源只展示来源或类型。嵌套表最多展开 32 层，每次快照最多遍历 4096 个嵌套项，超过 2048 字节的字符串会标记截断。单帧参数过大时会停止采样并保留此前完整帧。


## 原生调试与发布

**Settings → Compiler → 使用内置精简调试库** 默认开启。控制器、Run、Test SpellCard 和 Test from scene node 使用同一套 LuaSTG-x / Cocoa / Metal 引擎，路径为 `Contents/Helpers/LuaSTG Native Debug.app`。正常使用无须设置外部引擎目录。调试时保留 THlib 战斗和暂停模块、默认自机、Boss 外观、练习背景及经典资源，直接进入所选场景。返回标题菜单会退出预览。

若工程依赖 Boss Rush HD 特定关卡或专属接口，可以选配外部完整库。在 Compiler 中设置外部 `Boss Rush HD/macos` 目录，取消选中内置精简库选项。此模式另需兼容的 `macos/dist/Boss Rush HD.app`、与 Boss Rush HD 同级的 `LuaSTG_aex*/game/packages` 以及 Python 3 和命令行工具。

**Pack Project** 直接生成完整的 mod 文件夹。运行、单张符卡调试、场景调试也会在启动前同步打包。默认先检查已有的 AEX 0.8.22-beta.2 安装，找不到时使用 `~/Library/Application Support/LuaSTG Editor Ava/mod`。可以在 Compiler 中更改目录。修改目录不会移动旧文件。仅用控制器采样不会发布 mod。

代码使用编辑器当前内容，工程引用文件和声明的资源会一并导出。
符卡调试使用宿主的灵梦自机和默认 Boss 图像。缺省背景映射到宿主背景。
Debug Cheat 设置可让自机在调试中保持保护状态。每次重新运行会关闭编辑器上一次启动的预览。
原生窗口使用游戏原有按键，关闭窗口或 ⌘Q 可结束预览。
暂停菜单的重开和 Esc 后按 R 会恢复本次调试的初态，重新创建自机、Boss、弹幕和场景协程。符卡调试仍保留选中的符卡。
切换到其他窗口时游戏会沿用宿主的自动暂停行为，回到预览后按 Z 选择“返回游戏”。
不录像的预览已补全实时自机输入，支持方向键、射击、低速和数字小键盘。录制、回放与联机仍沿用原输入分支。

预览固定复用以下目录，不再为每次调试新建带时间戳的目录

```text
~/Library/Application Support/LuaSTG Editor Ava/NativeDebug/current/
  project/                      当前工程编译结果及资源
  data/editor_config.json       本次运行参数、种子和起点
  data/lstg_log.txt             引擎日志
  data/bossrush/User/           预览专用存档
```

日志和可编辑自定义节点存放在 `~/Library/Application Support/LuaSTG Editor Ava/`。设置沿用上游 `Environment.SpecialFolder.ApplicationData` 下的 `lstg-ava/settings.json`。切换运行库不改变工程文件。请勿把工程源文件放到预览缓存和 mod 目录中。

## 源码构建

在仓库根目录执行 `bash packaging/macos/build.sh osx-arm64`。也可双击源码目录下的 `启动 macOS 编辑器.command`，它仅在没有应用时构建。更新源码后请主动重新构建并重启应用。详见 [构建与验证](BUILD.md)。
