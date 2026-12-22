using System;
using Avalonia;

namespace LuaSTGEditorAva
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                Services.MacPlatform.Initialize();
            }
            catch
            {
            }
            if (OperatingSystem.IsWindows() && args.Length > 1 && args[0] is "--native-debug-smoke" or "--pack-mod")
            {
                // WinExe 的重定向管道没有控制台句柄，直接向管道写 UTF-8。
                if (Console.IsOutputRedirected)
                    Console.SetOut(new System.IO.StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true });
                var settings = Services.LinuxSettings.Instance;
                LuaSTGEditorSharp.Services.EditorAppContext.CurrentSettings = settings;
                LuaSTGEditorSharp.Services.EditorAppContext.CurrentDebugSettings = settings;
                LstgHeadless.DocumentSession.EnsureInitialized();
                var plugin = Services.VersionPlugins.Create(settings.TargetLSTGVersion);
                if (plugin != null) LuaSTGEditorSharp.Plugin.PluginHandler.RegisterPlugin(plugin);
            }
            if (args.Length > 0 && args[0] == "--smoke-test")
            {
                Environment.ExitCode = MacSmokeTest.Run(args);
                return;
            }
            if (args.Length > 1 && args[0] == "--native-debug-smoke")
            {
                Environment.ExitCode = NativeDebugSmoke.Run(args).GetAwaiter().GetResult();
                return;
            }
            if (args.Length > 1 && args[0] == "--pack-mod")
            {
                Environment.ExitCode = Services.FolderModPack.RunAsync(args).GetAwaiter().GetResult();
                return;
            }
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .LogToTrace();
        }
    }
}
