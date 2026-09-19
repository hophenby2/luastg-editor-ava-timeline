using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LuaSTGEditorSharp.Execution;
using LuaSTGEditorSharp.Services;

namespace LuaSTGEditorSharp
{
    public class LSTGSubExecution : LSTGExecution
    {
        public override void BeforeRun(ExecutionConfig config)
        {
            IAppDebugSettings currentApp = EditorAppContext.CurrentDebugSettings;
            Parameter = "\""
                + "start_game=true is_debug=true setting.nosplash=true setting.windowed="
                + currentApp.DebugWindowed.ToString().ToLower() + " setting.resx=" + currentApp.DebugResolutionX
                + " setting.resy=" + currentApp.DebugResolutionY + " cheat=" + currentApp.DebugCheat.ToString().ToLower()
                + " updatelib=" + currentApp.DebugUpdateLib.ToString().ToLower() + " setting.mod=\'"
                + config.ModName + "\'\" "
                + (currentApp.SubLogWindow ? "--log-window" : "");
            UseShellExecute = false;
            CreateNoWindow = true;
            RedirectStandardError = !currentApp.SubLogWindow;
            RedirectStandardOutput = !currentApp.SubLogWindow;
        }

        public override string[] ExtraEngineArgs(IAppDebugSettings settings) =>
            settings != null && settings.SubLogWindow ? new[] { "--log-window" } : Array.Empty<string>();

        protected override string LogFileName => "engine.log";
    }
}
