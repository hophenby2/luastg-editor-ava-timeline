using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using LuaSTGEditorAva.Input;
using LuaSTGEditorAva.Services;
using LuaSTGEditorSharp.Services;
using LstgHeadless;

namespace LuaSTGEditorAva
{
    public partial class App : Application
    {
        public App() { Name = "LuaSTG Editor Ava"; }

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            EditorAppContext.CurrentSettings = LinuxSettings.Instance;
            EditorAppContext.CurrentDebugSettings = LinuxSettings.Instance;
            DocumentSession.EnsureInitialized();
            var pluginEntry = VersionPlugins.Create(LinuxSettings.Instance.TargetLSTGVersion);
            if (pluginEntry != null)
            {
                LuaSTGEditorSharp.Plugin.PluginHandler.RegisterPlugin(pluginEntry);
            }
            AvaloniaInputSelector.Register(new AvaloniaInputRegistry());
            AvaloniaInputSelector.AfterRegister();
            ThemeManager.Apply(LinuxSettings.Instance.CurrentTheme);

            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var main = new MainWindow();
                EditorAppContext.Dialogs = new AvaloniaDialogService(() => main);
                EditorAppContext.FileDialogs = new AvaloniaFileDialogs();
                EditorAppContext.MainWindow = main;
                EditorAppContext.MessageNavigator = new AvaloniaMessageNavigator(main);
                desktop.MainWindow = main;
                main.Opened += (sender, args) => Dispatcher.UIThread.Post(async () =>
                    await main.OpenFilesAsync(desktop.Args ?? System.Array.Empty<string>()));
                var activation = this.TryGetFeature<IActivatableLifetime>();
                if (activation != null)
                    activation.Activated += (sender, args) =>
                    {
                        if (args is FileActivatedEventArgs files)
                            Dispatcher.UIThread.Post(async () =>
                            {
                                foreach (var file in files.Files)
                                {
                                    string path = file.Path.LocalPath;
                                    await main.OpenFilesAsync(new[] { path });
                                }
                                main.Activate();
                            });
                    };
            }

            base.OnFrameworkInitializationCompleted();
        }
    }
}
