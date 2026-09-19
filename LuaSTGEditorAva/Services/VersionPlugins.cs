extern alias fluxlib;
extern alias pluslib;
extern alias sublib;
extern alias evolib;
extern alias xlib;
using System;
using System.Collections.Generic;
using System.Linq;
using LuaSTGEditorSharp.Plugin;

namespace LuaSTGEditorAva.Services
{
    public sealed class VersionOption
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public Func<AbstractPluginEntry> Factory { get; set; }
        public override string ToString() => Label ?? Id;
    }

    public static class VersionPlugins
    {
        public static readonly IReadOnlyList<VersionOption> All = new List<VersionOption>
        {
            new VersionOption
            {
                Id = "LuaSTG Flux",
                Label = "LuaSTG Flux",
                Factory = () => new fluxlib::LuaSTGEditorSharp.PluginEntry()
            },
            new VersionOption
            {
                Id = "LuaSTG ExPlus",
                Label = "LuaSTG ExPlus",
                Factory = () => new pluslib::LuaSTGEditorSharp.PluginEntry()
            },
            new VersionOption
            {
                Id = "LuaSTG Sub",
                Label = "LuaSTG Sub",
                Factory = () => new sublib::LuaSTGEditorSharp.PluginEntry()
            },
            new VersionOption
            {
                Id = "LuaSTG Evo",
                Label = "LuaSTG Evo",
                Factory = () => new evolib::LuaSTGEditorSharp.PluginEntry()
            },
            new VersionOption
            {
                Id = "LuaSTG -x",
                Label = "LuaSTG -x",
                Factory = () => new xlib::LuaSTGEditorSharp.PluginEntry()
            },
        };

        public static AbstractPluginEntry Create(string id)
        {
            VersionOption option = All.FirstOrDefault(o =>
                string.Equals(o.Id, id, StringComparison.OrdinalIgnoreCase));
            return option?.Factory();
        }
    }
}