using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using LstgHeadless;
using LuaSTGEditorAva.Services;
using LuaSTGEditorSharp.Plugin;
using Newtonsoft.Json.Linq;

namespace LuaSTGEditorAva
{
    internal static class NativeDebugSmoke
    {
        public static async Task<int> Run(string[] args)
        {
            try
            {
                LuaSTGEditorSharp.Services.EditorAppContext.Dialogs = new FailOnError();
                if (args.Contains("--full-runtime")) LinuxSettings.Instance.UseLiteMacRuntime = false;
                if (args.Contains("--lite-runtime")) LinuxSettings.Instance.UseLiteMacRuntime = true;
                var session = await DocumentSession.OpenAsync(args[1]);
                if (args.Contains("--timeline"))
                {
                    int Option(string name, int fallback)
                    {
                        int i = Array.IndexOf(args, name);
                        return i < 0 ? fallback : int.Parse(args[i + 1], CultureInfo.InvariantCulture);
                    }
                    var catalog = await SpellTimeline.Catalog.LoadAsync(session.Document, session.Collection);
                    var card = catalog.Spells[Option("--card", 1) - 1];
                    var options = new SpellCaptureOptions(Option("--seed", 12345), Option("--x", 0),
                        Option("--y", -176), Option("--frames", 300),
                        !args.Contains("--no-parameters"), !args.Contains("--no-loop-variables"));
                    using var timeline = new SpellTimeline();
                    await timeline.CaptureAsync(catalog, card, options, Console.WriteLine, () => { }, CancellationToken.None);
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    int peak = 0, objects = 0, laserPoints = 0;
                    int inspect = Option("--inspect-frame", 1) - 1;
                    if (inspect < 0 || inspect >= timeline.Count) throw new ArgumentOutOfRangeException("--inspect-frame");
                    for (int f = 0; f < timeline.Count; f++)
                    {
                        var rows = timeline.Read(f);
                        if (f == inspect)
                        {
                            var parameters = timeline.Parameters(f);
                            if (options.SampleParameters || options.SampleLoopVariables)
                            {
                                if (parameters?.Count != rows.Length) throw new InvalidDataException("对象参数数量不匹配。");
                                if (args.Contains("--inspect-frame"))
                                {
                                    int id = Option("--inspect-id", rows.FirstOrDefault(o => o.Type == SpellTimeline.Kind.Boss).Id);
                                    var record = parameters.Read(id) ?? throw new InvalidDataException($"第 {f+1} 帧没有对象 #{id}。");
                                    Console.WriteLine($"PARAMETERS: #{id} children={parameters.Children(id).Count} " +
                                        record.ToString(Newtonsoft.Json.Formatting.None));
                                }
                            }
                            else if (parameters != null) throw new InvalidDataException("未关闭参数采样。");
                        }
                        var points = timeline.ReadLasers(f);
                        laserPoints = Math.Max(laserPoints, points.Length);
                        if (points.Any(p => !float.IsFinite(p.X + p.Y + p.Width)))
                            throw new InvalidDataException("曲线激光节点坐标无效。");
                        hash.AppendData(MemoryMarshal.AsBytes(points.AsSpan()));
                        var player = rows.Single(o => o.Type == SpellTimeline.Kind.Player);
                        if (f == 0 && (player.X != options.X || player.Y != options.Y))
                            throw new InvalidDataException($"自机起点不符 {player.X}, {player.Y}");
                        peak = Math.Max(peak, timeline.Bullets(f));
                        objects = Math.Max(objects, rows.Count(o => o.Type == SpellTimeline.Kind.Object));
                        foreach (var o in rows.Where(o => o.Type != SpellTimeline.Kind.Other))
                            hash.AppendData(MemoryMarshal.AsBytes(new[] { o }.AsSpan()));
                    }
                    Console.WriteLine($"TIMELINE: {card.ScreenString} frames={timeline.Count} peak={peak} objects={objects} " +
                        $"laserPoints={laserPoints} reason={timeline.EndReason} hash={Convert.ToHexString(hash.GetHashAndReset())}");
                    return 0;
                }
                var nodes = BossRushMacDebug.Walk(session.Document.TreeNodes[0]).ToArray();
                var spell = args.Contains("--spell") ? nodes.First(n => PluginHandler.Plugin.MatchBossSCNodeTypes(n.GetType())) : null;
                var stage = args.Contains("--stage") ? nodes.First(n => PluginHandler.Plugin.MatchStageNodeTypes(n.GetType())) : null;
                bool interactive = args.Contains("--interactive");
                int directoryOption = Array.IndexOf(args, "--mod-directory");
                string modDirectory = directoryOption >= 0 ? args[directoryOption + 1] : LinuxSettings.Instance.FolderModOutputDirectory;
                using var previewLock = BossRushMacDebug.LockPreview();
                await BossRushMacDebug.StopCachedPreviewAsync();
                var plan = BossRushMacDebug.ExportAndPublish(session.Document, spell, stage, true,
                    modDirectory, Console.WriteLine, interactive ? 0 : 240);
                plan.TraceInput = args.Contains("--input-trace");
                BossRushMacDebug.SaveManifest(plan);
                Console.WriteLine("NATIVE_DEBUG_RUN=" + plan.RunDirectory);
                await BossRushMacDebug.PrepareAsync(plan, LinuxSettings.Instance.BossRushMacDirectory, Console.WriteLine);
                var info = plan.StartInfo(); info.RedirectStandardOutput = true; info.RedirectStandardError = true;
                using var process = Process.Start(info);
                using var log = new StreamWriter(Path.Combine(plan.RunDirectory, "engine.log")) { AutoFlush = true };
                async Task Pump(StreamReader reader)
                {
                    string line; while ((line = await reader.ReadLineAsync()) != null)
                    {
                        lock (log) log.WriteLine(line);
                        if (line.Contains("AVA_DEBUG") || line.Contains("BOSSRUSH_ERROR") || line.Contains("BOSSRUSH_BOOT_ERROR"))
                            Console.WriteLine(line);
                        if (line.StartsWith("BOSSRUSH_ERROR:") || line.StartsWith("BOSSRUSH_BOOT_ERROR:"))
                            if (!process.HasExited) process.Kill(true);
                    }
                }
                var stdout = Pump(process.StandardOutput); var stderr = Pump(process.StandardError);
                try { await process.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(interactive ? 600 : 75)).Token); }
                catch (OperationCanceledException) { process.Kill(true); throw new TimeoutException("原生调试超时，日志：" + plan.RunDirectory); }
                await Task.WhenAll(stdout, stderr);
                if (interactive) return process.ExitCode;
                if (OperatingSystem.IsWindows() && WindowsSub.ReadStatus() is string status && status.StartsWith("ERROR "))
                    throw new InvalidOperationException(status.Substring(6));
                if (process.ExitCode != 0 || !File.Exists(plan.ReportPath)) throw new InvalidOperationException("原生调试未完成：" + plan.RunDirectory);
                var report = JObject.Parse(File.ReadAllText(plan.ReportPath));
                if (OperatingSystem.IsWindows())
                {
                    if (!report["version"].ToString().Contains("Sub") || (int)report["frames"] != plan.SmokeFrames ||
                        ((spell != null || stage != null) && !(bool)report["player"]))
                        throw new InvalidOperationException("Sub 调试未进入预期场景。" + report);
                }
                else if (!report["version"].ToString().Contains("Metal") || !(bool)report["player"])
                    throw new InvalidOperationException("未验证 Metal 或自机对象。");
                if (spell != null && (int)report["peak"] == 0) throw new InvalidOperationException("符卡测试没有生成弹幕。");
                Console.WriteLine("NATIVE_DEBUG_PASS=" + report.ToString(Newtonsoft.Json.Formatting.None));
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }

        private sealed class FailOnError : LuaSTGEditorSharp.Services.IDialogService
        {
            public void ShowError(string message, string title = "LuaSTG Editor Ava")
                => throw new InvalidOperationException(message);
        }
    }
}
