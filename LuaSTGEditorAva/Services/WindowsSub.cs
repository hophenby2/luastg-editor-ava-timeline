using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace LuaSTGEditorAva.Services;

// 解压后的 Sub 发行版直接运行，预览项目与正常发布的 mod 保持分离。
internal static class WindowsSub
{
    public static string DirectoryPath => Path.Combine(AppContext.BaseDirectory, "Sub");
    public static string Workspace => Path.Combine(DirectoryPath, "NativeDebug");
    public static string Executable => Path.Combine(DirectoryPath, "LuaSTGSub.exe");
    public static string Status => Path.Combine(DirectoryPath, "User", "ava-status.txt");

    public static void Prepare(BossRushMacDebug.Plan plan, Action<string> log)
    {
        if (!File.Exists(Executable) || !File.Exists(Path.Combine(DirectoryPath, "ava", "root.lua")))
            throw new FileNotFoundException("未找到内置 LuaSTG Sub。请将发行包完整解压至可写文件夹。");
        Directory.CreateDirectory(Path.GetDirectoryName(Status));
        File.Delete(Status);
        if (plan.SmokeFrames > 0) File.Delete(plan.ReportPath);
        var t = plan.Timeline;
        File.WriteAllText(Path.Combine(Workspace, "current", "config.json"), JsonSerializer.Serialize(new
        {
            mode = plan.Mode, stage = plan.Stage ?? "", cheat = plan.Cheat, smoke = plan.SmokeFrames,
            seed = t?.Seed ?? 0, x = t?.X ?? 0, y = t?.Y ?? -176, frames = t?.Frames ?? 0,
            parameters = t?.SampleParameters ?? false, loops = t?.SampleLoopVariables ?? false, sub = true
        }));
        log("LuaSTG Sub 0.21.129 x64   " + Executable);
    }

    public static ProcessStartInfo StartInfo(BossRushMacDebug.Plan plan)
    {
        var settings = LinuxSettings.Instance;
        bool capture = plan.Timeline != null;
        var info = new ProcessStartInfo(Executable)
        {
            UseShellExecute = false, WorkingDirectory = DirectoryPath,
            WindowStyle = capture ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
            CreateNoWindow = true
        };
        bool windowed = capture || settings.DebugWindowed;
        info.ArgumentList.Add("start_game=true is_debug=true setting.nosplash=true setting.avaPreview=true " +
            "setting.mod='__ava_preview' setting.windowed=" + (windowed ? "true" : "false") +
            " setting.resx=" + (capture ? 640 : settings.DebugResolutionX) +
            " setting.resy=" + (capture ? 480 : settings.DebugResolutionY) +
            " cheat=" + (plan.Cheat ? "true" : "false"));
        info.ArgumentList.Add("--logging.standard_output.enable=true");
        return info;
    }

    public static string ReadStatus()
    {
        if (!File.Exists(Status)) return null;
        try
        {
            using var reader = new StreamReader(new FileStream(Status, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete));
            return reader.ReadToEnd().Trim();
        }
        catch (IOException) { return null; }
    }
}
