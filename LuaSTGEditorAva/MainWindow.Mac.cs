using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using LuaSTGEditorAva.Services;
using LuaSTGEditorSharp.EditorData;
using LuaSTGEditorSharp.Services;

namespace LuaSTGEditorAva
{
    public partial class MainWindow
    {
        private bool nativeDebugPreparing;

        private async Task RunBossRushNativeAsync(bool run, TreeNode spell, TreeNode stage)
        {
            if (nativeDebugPreparing) { SetStatus("原生调试正在准备中。"); return; }
            if (session?.Document == null) { SetStatus("请先打开或新建文件。"); return; }
            nativeDebugPreparing = true;
            try
            {
                if (TestError(packing: false)) return;
                if (LinuxSettings.Instance.DebugSaveProj && !SaveActiveFileSync()) return;
                using var previewLock = run ? BossRushMacDebug.LockPreview() : null;
                if (run)
                {
                    if (activeEngine != null)
                    {
                        var previous = activeEngine;
                        activeEngine = null;
                        if (!previous.HasExited) await previous.StopAsync();
                        previous.Dispose();
                    }
                    await BossRushMacDebug.StopCachedPreviewAsync();
                }
                this.FindControl<TabControl>("BottomTabs").SelectedIndex = 2;
                AppendDebugLog(run ? (OperatingSystem.IsWindows() ? "=== LuaSTG Sub / Windows ===" :
                    "=== LuaSTG-x / Metal 原生调试 ===") : "=== 文件夹 mod 打包 ===");
                var plan = BossRushMacDebug.ExportAndPublish(session.Document, spell, stage, LinuxSettings.Instance.DebugCheat,
                    LinuxSettings.Instance.FolderModOutputDirectory, AppendDebugLog, prepareDebug: run);
                if (!run)
                {
                    SetStatus("mod 文件夹已打包：" + plan.PublishedModDirectory);
                    return;
                }
                AppendDebugLog("当前工程已编译：" + plan.OutputDirectory);
                SetStatus("正在准备原生调试应用…");
                await BossRushMacDebug.PrepareAsync(plan, LinuxSettings.Instance.BossRushMacDirectory,
                    line => Avalonia.Threading.Dispatcher.UIThread.Post(() => AppendDebugLog(line)));
                WineRunner.EngineCapture capture = null;
                var launched = WineRunner.LaunchWithLog(plan.StartInfo(), line => EngineLog(line), code =>
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        FlushEngineLog(); AppendDebugLog("--- 原生调试退出：" + code + " ---");
                        if (!ReferenceEquals(activeEngine, capture)) return;
                        activeEngine = null;
                        SetStatus("原生调试已退出（" + code + "）。");
                    }));
                if (launched.Error != null) throw new InvalidOperationException(launched.Error);
                capture = launched.Capture; activeEngine = capture;
                SetStatus("原生调试已启动；mod 已同步到：" + plan.PublishedModDirectory);
            }
            catch (Exception error)
            {
                AppendDebugLog(error.ToString());
                EditorAppContext.Dialogs.ShowError(error.Message, run ? "原生调试失败" : "mod 文件夹打包失败");
                SetStatus(run ? "原生调试失败。" : "mod 文件夹打包失败。");
            }
            finally { nativeDebugPreparing = false; }
        }

        private void ConfigureMacShortcuts()
        {
            if (!OperatingSystem.IsMacOS()) return;
            foreach (var shortcut in new[]
            {
                ("NewMenu", "Meta+N"), ("OpenMenu", "Meta+O"), ("SaveMenu", "Meta+S"),
                ("SaveAsMenu", "Meta+Shift+S"), ("CloseMenu", "Meta+W"),
                ("UndoMenu", "Meta+Z"), ("RedoMenu", "Meta+Shift+Z"),
                ("CutMenu", "Meta+X"), ("CopyMenu", "Meta+C"), ("PasteMenu", "Meta+V")
            })
                this.FindControl<MenuItem>(shortcut.Item1).InputGesture = KeyGesture.Parse(shortcut.Item2);
            foreach (Control button in this.FindControl<StackPanel>("ToolbarStrip").Children)
                if (ToolTip.GetTip(button) is string tip)
                    ToolTip.SetTip(button, tip.Replace("Ctrl+Y", "⌘⇧Z").Replace("Ctrl+", "⌘"));
        }

        public async Task OpenFilesAsync(IEnumerable<string> paths)
        {
            foreach (string path in paths)
                if (File.Exists(path)) await OpenDocumentAsync(path);
        }
    }
}
