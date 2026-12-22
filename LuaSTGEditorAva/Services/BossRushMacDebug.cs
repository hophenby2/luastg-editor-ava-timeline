using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LstgHeadless;
using LuaSTGEditorSharp.EditorData;
using LuaSTGEditorSharp.EditorData.Node.Project;
using LuaSTGEditorSharp.EditorData.Node.Boss;
using LuaSTGEditorSharp.EditorData.Node.Stage;
using Newtonsoft.Json;

namespace LuaSTGEditorAva.Services
{
    public static class BossRushMacDebug
    {
        private static string WorkspaceDirectory => OperatingSystem.IsWindows() ? WindowsSub.Workspace :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "Application Support", "LuaSTG Editor Ava", "NativeDebug");
        private static string PackDirectory => Path.Combine(WorkspaceDirectory, "pack");
        public static string PreviewDirectory => Path.Combine(WorkspaceDirectory, "current");
        private static string LocalPreview => Path.Combine(PreviewDirectory, "LuaSTG Native Debug.app");
        private static string BundledPreview => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "..", "Helpers", "LuaSTG Native Debug.app"));
        private static string PreviewExecutable(string app) => Path.Combine(app, "Contents", "MacOS", "LuaSTGNativeDebug");

        private static FileStream LockWorkspace(string name)
        {
            Directory.CreateDirectory(WorkspaceDirectory);
            try { return new FileStream(Path.Combine(WorkspaceDirectory, "." + name + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException error) { throw new IOException("另一个编辑器正在准备原生调试或打包，请稍后重试。", error); }
        }

        public static FileStream LockPreview() => LockWorkspace("preview");

        public static async Task StopCachedPreviewAsync()
        {
            string executable = OperatingSystem.IsWindows() ? WindowsSub.Executable : PreviewExecutable(LocalPreview);
            // 编辑器重开后也只结束这份缓存内的预览，不影响 Boss Rush 正式游戏。
            var candidates = OperatingSystem.IsWindows()
                ? Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable))
                : Process.GetProcesses();
            foreach (var process in candidates)
            {
                using (process)
                {
                    string path;
                    try { path = process.MainModule?.FileName; }
                    catch (Exception error) when (error is System.ComponentModel.Win32Exception || error is InvalidOperationException) { continue; }
                    if (!string.Equals(path, executable, OperatingSystem.IsWindows()
                        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) &&
                        !(OperatingSystem.IsMacOS() && path == PreviewExecutable(BundledPreview))) continue;
                    try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) { continue; }
                    await process.WaitForExitAsync();
                }
            }
        }

        public sealed class Plan
        {
            public string RunDirectory { get; set; }
            public string OutputDirectory { get; set; }
            public string Mode { get; set; }
            public string Stage { get; set; }
            public bool Cheat { get; set; }
            public int SmokeFrames { get; set; }
            public bool LiteRuntime { get; set; } = LinuxSettings.Instance.UseLiteMacRuntime;
            public bool TraceInput { get; set; }
            public SpellCaptureOptions Timeline { get; set; }
            public string PublishedModDirectory { get; set; }
            public List<string> SourceDocuments { get; set; } = new List<string>();
            [JsonIgnore]
            public bool UseBundledMac => OperatingSystem.IsMacOS() && LiteRuntime && Directory.Exists(BundledPreview);
            public string ApplicationPath => OperatingSystem.IsWindows() ? WindowsSub.Executable :
                UseBundledMac ? BundledPreview : Path.Combine(RunDirectory, "LuaSTG Native Debug.app");
            public string DataDirectory => OperatingSystem.IsWindows() ? WindowsSub.DirectoryPath : Path.Combine(RunDirectory, "data");
            public string ReportPath => OperatingSystem.IsWindows() ? Path.Combine(DataDirectory, "User", "editor-test.json")
                : Path.Combine(DataDirectory, "bossrush", "User", "editor-test.json");
            public ProcessStartInfo StartInfo()
            {
                if (OperatingSystem.IsWindows()) return WindowsSub.StartInfo(this);
                var info = new ProcessStartInfo(PreviewExecutable(ApplicationPath))
                {
                    UseShellExecute = false, WorkingDirectory = RunDirectory
                };
                info.Environment["BOSSRUSH_MAC_DATA"] = DataDirectory;
                info.Environment.Remove("BOSSRUSH_MAC_TEST");
                if (Timeline != null) info.Environment["BOSSRUSH_MAC_HEADLESS"] = "1";
                return info;
            }
        }

        public static Plan ExportAndPublish(DocumentData document, TreeNode spell, TreeNode stage, bool cheat,
            string modDirectory, Action<string> log, int smokeFrames = 0, bool prepareDebug = true)
        {
            using var packLock = LockWorkspace("pack");
            string staging = Path.Combine(PackDirectory, "project");
            var full = ExportTo(document, null, null, cheat, 0, PackDirectory);
            try
            {
                // 完整发布与选中符卡预览使用固定工作目录，不再按调试次数积累副本。
                string published = FolderModPack.Publish(full, document, modDirectory, log);
                var plan = prepareDebug ? ExportTo(document, spell, stage, cheat, smokeFrames, PreviewDirectory) : full;
                if (!prepareDebug) plan.OutputDirectory = published;
                plan.PublishedModDirectory = published;
                SaveManifest(plan);
                return plan;
            }
            finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
        }

        public static void SaveManifest(Plan plan)
            => File.WriteAllText(Path.Combine(plan.RunDirectory, "manifest.json"), JsonConvert.SerializeObject(plan, Formatting.Indented));

        internal static Plan ExportTimeline(SpellTimeline.Catalog catalog, TreeNode spell, SpellCaptureOptions options)
        {
            if (spell is not BossSpellCard || IsBanned(spell) || spell.GetLogicalParent() is not BossDefine boss)
                throw new InvalidDataException("请选择已启用的 Boss 符卡。");
            var previous = GlobalCompileData.SpellPreviewFilter;
            try
            {
                GlobalCompileData.SpellPreviewFilter = node => !IsBanned(node) && node switch
                {
                    BossDefine => node == boss,
                    BossSpellCard => node == spell,
                    StageGroup or Stage or BossMoveTo or LuaSTGEditorSharp.EditorData.Node.Boss.Dialog => false,
                    _ => true
                };
                var plan = ExportTo(catalog.Root, spell, null, true, 0, PreviewDirectory, catalog.Sources, options);
                plan.Timeline = options;
                SaveManifest(plan);
                return plan;
            }
            finally { GlobalCompileData.SpellPreviewFilter = previous; }
        }

        public static Plan Export(DocumentData document, TreeNode spell, TreeNode stage, bool cheat, int smokeFrames = 0)
        {
            using var packLock = LockWorkspace("pack");
            return ExportTo(document, spell, stage, cheat, smokeFrames, PackDirectory);
        }

        internal static string IncludePath(DocumentData doc, ProjectFile include)
        {
            if (string.IsNullOrEmpty(doc.DocPath)) throw new InvalidDataException("请先保存工程，再调试包含的文件。");
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(doc.DocPath), include.Path.Replace('\\', '/')));
        }

        private static Plan ExportTo(DocumentData document, TreeNode spell, TreeNode stage, bool cheat, int smokeFrames, string run,
            IReadOnlyDictionary<string, DocumentData> sources = null, SpellCaptureOptions capture = null)
        {
            string output = Path.Combine(run, "project");
            foreach (var doc in sources?.Values ?? document.parent ?? new[] { document }.AsEnumerable())
                if (!string.IsNullOrEmpty(doc.DocPath) && Path.GetFullPath(doc.DocPath).StartsWith(output + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("工程源文件不能放在调试输出目录内：" + doc.DocPath);
            if (Directory.Exists(output)) Directory.Delete(output, true);
            Directory.CreateDirectory(output);
            var plan = new Plan { RunDirectory = run, OutputDirectory = output,
                Mode = spell != null ? "spell" : stage != null ? "stage" : "run", Cheat = cheat, SmokeFrames = smokeFrames };
            if (stage != null)
            {
                while (stage != null && !LuaSTGEditorSharp.Plugin.PluginHandler.Plugin.MatchStageNodeTypes(stage.GetType())) stage = stage.Parent;
                if (stage == null) throw new InvalidOperationException("请先选择一个场景或场景内的节点。");
                plan.Stage = stage.NonMacrolize(0) + "@" + stage.GetLogicalParent().NonMacrolize(0);
            }
            var savedSpell = GlobalCompileData.SCDebugger;
            var savedStage = GlobalCompileData.StageDebugger;
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                GlobalCompileData.SCDebugger = spell; GlobalCompileData.StageDebugger = stage;
                void Compile(DocumentData doc, string filename)
                {
                    string identity = string.IsNullOrEmpty(doc.DocPath) ? "unsaved-" + doc.DocHash : Path.GetFullPath(doc.DocPath);
                    if (!visited.Add(identity)) throw new InvalidDataException("工程重复引用或循环引用：" + identity);
                    if (!string.IsNullOrEmpty(doc.DocPath)) plan.SourceDocuments.Add(identity);
                    if (!names.Add(filename)) throw new InvalidDataException("编译输出文件重名：" + filename);
                    doc.GatherCompileInfo(new HeadlessAppSettings());
                    string code = string.Concat(doc.TreeNodes[0].ToLua(0));
                    if (capture != null && (capture.SampleParameters || capture.SampleLoopVariables))
                        code = SpellProbes.Insert(code, capture);
                    File.WriteAllText(Path.Combine(output, filename), code, new UTF8Encoding(false));
                    foreach (var resource in doc.CompileProcess.resourceFilePath)
                    {
                        string relative = resource.Key.Replace('\\', '/');
                        if (Path.IsPathRooted(relative) || relative.Split('/').Any(p => p == ".."))
                            throw new InvalidDataException("资源输出路径无效：" + relative);
                        string source = resource.Value.Replace('\\', Path.DirectorySeparatorChar);
                        if (!Path.IsPathRooted(source))
                        {
                            if (string.IsNullOrEmpty(doc.DocPath)) throw new InvalidDataException("使用相对路径资源前请先保存文件。");
                            source = Path.Combine(Path.GetDirectoryName(doc.DocPath), source);
                        }
                        string target = Path.Combine(output, relative); Directory.CreateDirectory(Path.GetDirectoryName(target));
                        File.Copy(source, target, true);
                    }
                    foreach (var include in Walk(doc.TreeNodes[0]).OfType<ProjectFile>().Where(n => !IsBanned(n)))
                    {
                        string path = IncludePath(doc, include);
                        var child = sources?.GetValueOrDefault(path) ?? doc.parent?.FirstOrDefault(d => d.DocPath == path)
                            ?? DocumentSession.OpenAsync(path).GetAwaiter().GetResult().Document;
                        Compile(child, Path.GetFileNameWithoutExtension(path) + ".lua");
                    }
                }
                Compile(document, "_editor_output.lua");
                SaveManifest(plan);
                return plan;
            }
            finally { GlobalCompileData.SCDebugger = savedSpell; GlobalCompileData.StageDebugger = savedStage; }
        }

        public static async Task PrepareAsync(Plan plan, string macDirectory, Action<string> log)
        {
            // 复用隔离数据，但本次运行必须生成自己的检查结果。
            if (File.Exists(plan.ReportPath)) File.Delete(plan.ReportPath);
            if (OperatingSystem.IsWindows())
            {
                WindowsSub.Prepare(plan, log);
                return;
            }
            if (plan.UseBundledMac)
            {
                // 随包引擎为只读。将所有项目、运行参数和存档留在用户数据目录。
                string resources = Path.Combine(BundledPreview, "Contents", "Resources");
                if (!File.Exists(PreviewExecutable(BundledPreview)) ||
                    !File.Exists(Path.Combine(resources, "game", "macos", "editor_debug.lua")))
                    throw new FileNotFoundException("内置调试库不完整，请重新解压 Mac 发行包。");
                var config = new Dictionary<string, object>
                {
                    ["output"] = plan.OutputDirectory, ["mode"] = plan.Mode, ["lite"] = true,
                    ["stage"] = plan.Stage ?? "", ["cheat"] = plan.Cheat, ["smoke"] = plan.SmokeFrames,
                    ["trace"] = plan.TraceInput, ["resources"] = Path.Combine(resources, "classic")
                };
                if (plan.Timeline is { } t)
                {
                    config["frames"] = t.Frames; config["seed"] = t.Seed;
                    config["x"] = t.X; config["y"] = t.Y;
                    config["parameters"] = t.SampleParameters; config["loops"] = t.SampleLoopVariables;
                }
                Directory.CreateDirectory(plan.DataDirectory);
                await File.WriteAllTextAsync(Path.Combine(plan.DataDirectory, "editor_config.json"),
                    JsonConvert.SerializeObject(config), new UTF8Encoding(false));
                log("使用内置 LuaSTG-x / Metal 调试库  " + BundledPreview);
                return;
            }
            string script = Path.Combine(AppContext.BaseDirectory, "NativeDebug", "prepare.py");
            var info = new ProcessStartInfo("/usr/bin/python3") { UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string arg in new[] { script, "--macos", Path.GetFullPath(macDirectory), "--manifest", Path.Combine(plan.RunDirectory, "manifest.json") })
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info) ?? throw new InvalidOperationException("无法启动原生调试准备程序。");
            async Task Read(StreamReader reader)
            {
                string line; while ((line = await reader.ReadLineAsync()) != null) log(line);
            }
            await Task.WhenAll(Read(process.StandardOutput), Read(process.StandardError), process.WaitForExitAsync());
            if (process.ExitCode != 0) throw new InvalidOperationException("原生调试准备失败，详情见 Debug Log。");
        }

        public static IEnumerable<TreeNode> Walk(TreeNode node)
        {
            yield return node;
            foreach (var child in node.Children) foreach (var item in Walk(child)) yield return item;
        }
        private static bool IsBanned(TreeNode node) => node.IsBanned || (node.Parent != null && IsBanned(node.Parent));
    }
}
