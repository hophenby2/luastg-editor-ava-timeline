using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using LuaSTGEditorAva.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static LuaSTGEditorAva.Services.SpellTimeline;

namespace LuaSTGEditorAva.Dialogs;

public partial class SpellTimelineWindow
{
    private static readonly IBrush HeadingInk = Brush.Parse("#A7C8FF"), HeadingFill = Brush.Parse("#203048");
    private static readonly IBrush FieldInk = Brush.Parse("#DFE7F4");
    private readonly Dictionary<string, bool> expanded = new();
    private int inspected;
    private bool folded;

    private sealed record ParameterRow(string Key, string Name, string Value, int Level, bool? Open)
    {
        public string Label => (Open == null ? "" : Open.Value ? "▾  " : "▸  ") + Name;
        public string Description => Value.Length == 0 ? Name : Name + " = " + Value;
        public Thickness Indent => new(Math.Min(90, Level * 11), 0, 0, 0);
        public IBrush Color => Open == null ? FieldInk : HeadingInk;
        public IBrush Background => Open != null && Level == 0 ? HeadingFill : Brushes.Transparent;
    }

    private void SetupInspector()
    {
        ParameterList.Tapped += (_, e) =>
        {
            if (e.Source is not Control c || (c as ListBoxItem ?? c.FindAncestorOfType<ListBoxItem>())?.DataContext
                is not ParameterRow { Open: bool open } row) return;
            expanded[row.Key] = !open;
            RefreshInspector(Field.Items.Any(o => o.Id == selected));
        };
        ParameterFilter.TextChanged += (_, _) => RefreshInspector(Field.Items.Any(o => o.Id == selected));
        FoldParameters.Click += (_, _) =>
        {
            folded = !folded;
            expanded.Clear();
            FoldParameters.Content = folded ? "恢复" : "收起";
            RefreshInspector(Field.Items.Any(o => o.Id == selected));
        };
    }

    private void ResetInspector()
    {
        inspected = 0;
        expanded.Clear();
        folded = false;
        FoldParameters.Content = "收起";
        ParameterList.ItemsSource = null;
    }

    private void RefreshInspector(bool visible)
    {
        if (closed || !Inspector.IsVisible) return;
        ParameterFrame.Text = selected > 0 ? $"#{selected}   ·   第 {frame} 帧" : "";
        if (inspected != selected)
        {
            inspected = selected;
            expanded.Clear();
            ParameterList.SelectedIndex = -1;
            ParameterList.FindDescendantOfType<ScrollViewer>()?.ScrollToHome();
        }
        void Hint(string text)
        {
            ParameterList.ItemsSource = null;
            ParameterHint.Text = text;
            ParameterHint.IsVisible = true;
        }
        if (!visible || selected == 0 || frame == 0 || data == null)
        {
            Hint(selected > 0 ? "当前帧未显示此对象" : "点选画布或列表中的对象查看参数");
            return;
        }
        try
        {
            var snapshot = data.Parameters(frame - 1);
            if (snapshot == null) { Hint("本次未采样参数"); return; }
            var rows = BuildParameterRows(snapshot, samples, selected, Label, ParameterFilter.Text?.Trim() ?? "", expanded, folded);
            if (rows.Count == 0)
            {
                Hint(string.IsNullOrWhiteSpace(ParameterFilter.Text) ? "此对象在本帧没有完成的循环" : "没有匹配的参数");
                return;
            }
            var last = (ParameterList.SelectedItem as ParameterRow)?.Key;
            ParameterHint.IsVisible = false;
            ParameterList.ItemsSource = rows;
            if (last != null) ParameterList.SelectedIndex = rows.FindIndex(r => r.Key == last);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException)
        {
            Hint("无法读取本帧参数  " + ex.Message);
        }
    }

    // 仅展开所选分支。对象列表的显示筛选不影响下属对象或隐藏的 tasker。
    private static List<ParameterRow> BuildParameterRows(SpellParameters snapshot, Sample[] samples,
        int selected, Func<Sample,string> label, string search, Dictionary<string,bool> expanded, bool folded)
    {
        var rows = new List<ParameterRow>();
        var objects = samples.ToDictionary(s => s.Id);
        var ancestors = new HashSet<int>();
        bool Matches(string s) => s.Contains(search, StringComparison.OrdinalIgnoreCase);
        bool filter = search.Length > 0;
        void Leaf(string key, string name, string value, int level)
        {
            if (!filter || Matches(name) || Matches(value)) rows.Add(new(key, name, value, level, null));
        }
        void Group(string key, string name, int level, bool initial, Action content, bool lazy = false)
        {
            bool match = filter && Matches(name);
            bool open = expanded.GetValueOrDefault(key, !folded && initial);
            bool scan = filter && !lazy;
            int index = rows.Count;
            if (scan && expanded.TryGetValue(key, out bool chosen) && !chosen) scan = false;
            rows.Add(new(key, name, "", level, scan || open));
            if (!scan && !open) return;
            bool prior = filter;
            if (match) filter = false;
            content();
            filter = prior;
            if (scan && rows.Count == index + 1 && !match) rows.RemoveAt(index);
        }

        void Fields(JObject vars, string key, int level, string prefix = "")
        {
            if (vars == null) return;
            foreach (var p in vars.Properties().OrderBy(p => p.Name.StartsWith('_')).ThenBy(p => p.Name, StringComparer.Ordinal))
            {
                string path = key + "/" + p.Name;
                string name = prefix + p.Name;
                if (p.Value is JObject table && table.HasValues)
                    Group(path, name + "   ·   " + table.Count, level, false, () => Fields(table, path, level + 1));
                else
                    Leaf(path, name, p.Value.ToString(Formatting.None), level);
            }
        }

        static string Location(JToken scope) => ((string)scope["at"] ?? "").Replace("_editor_output.lua:", "L");
        void Scope(JToken scope, string key, int level)
        {
            Fields(scope["vars"] as JObject, key + "/local", level, "local ");
            Fields(scope["up"] as JObject, key + "/up", level, "外层 ");
            Fields(scope["fields"] as JObject, key + "/fields", level, "self.");
        }
        void ShowObject(int id, int level, string key)
        {
            if (!objects.TryGetValue(id, out var o) || !ancestors.Add(id)) return;
            var d = snapshot.Read(id);
            if (d == null) { ancestors.Remove(id); return; }
            if (d["tasks"] is JArray tasks)
            {
                foreach (var task in tasks.OrderBy(t => t["field"] != null).ThenBy(t => (int)t["slot"]))
                {
                    string path = key + "/task/" + task["path"];
                    Group(path, $"任务 {task["path"]}   ·   self.{task["field"]}task[{task["slot"]}]", level, task["field"] == null, () =>
                    {
                        if (task["stack"] is not JArray frames || frames.Count == 0)
                            Leaf(path + "/new", "状态", "等待首次执行", level + 1);
                        else
                        {
                            int i = 0;
                            foreach (var scope in frames.Reverse())
                            {
                                var part = path + "/" + i++;
                                var at = Location(scope);
                                bool wait = at.StartsWith("editor_support.lua:") || at.StartsWith("Ltask.lua:");
                                Group(part, (wait ? "等待 / 移动   " : "帧末   ") + at, level + 1, !wait,
                                    () => Scope(scope, part, level + 2));
                            }
                        }
                    });
                }
            }
            if (d["events"] is JArray events)
            {
                foreach (var group in events.GroupBy(e => (At: Location(e), Path: (string)e["path"], Kind: (string)e["kind"], Depth: (int)e["depth"])))
                {
                    bool loop = group.Key.Kind != "local";
                    string path = $"{key}/{group.Key.Path}/{group.Key.Kind}/{group.Key.At}/{group.Key.Depth}";
                    string title = loop ? $"帧内循环   ·   {group.Key.At}   × {group.Count()}" : "本帧 local   ·   " + group.Key.At;
                    if (group.Key.Path != null) title += "   任务 " + group.Key.Path;
                    Group(path, title, level, true, () =>
                    {
                        int n = 0;
                        foreach (var item in group)
                        {
                            string part = path + "/" + ++n;
                            if (!loop && n == 1) Scope(item, part, level + 1);
                            else Group(part, loop ? $"第 {n} 次    {item["kind"]}  ·  第 {item["depth"]} 层" : $"第 {n} 次",
                                level + 1, n == 1, () => Scope(item, part, level + 2));
                        }
                    });
                }
            }
            if (d["init"] is JObject init)
                Group(key + "/init", "创建参数   ·   init", level, false, () => Fields(init, key + "/init", level + 1));
            var kids = snapshot.Children(id);
            if (kids.Count > 0)
                Group(key + "/kids", $"下属对象   ·   {kids.Count}", level, false, () =>
                {
                    foreach (int child in kids)
                    {
                        if (!objects.TryGetValue(child, out var sub) || ancestors.Contains(child)) continue;
                        string path = key + "/#" + child;
                        Group(path, $"#{child}   {label(sub)}", level + 1, false, () => ShowObject(child, level + 2, path), true);
                    }
                }, true);
            if (d["fields"] is JObject fields)
            {
                Group(key + "/self", "self   ·   帧末属性", level, true, () =>
                {
                    void Native(string k, object value) => Leaf(key + "/native/" + k, "self." + k,
                        Convert.ToString(value, CultureInfo.InvariantCulture), level + 1);
                    Native("x", o.X); Native("y", o.Y); Native("vx", o.Vx); Native("vy", o.Vy);
                    Native("timer", o.Timer); Native("rot", o.Rotation); Native("group", o.Group);
                    Native("hide", !o.Visible); Native("colli", o.Collides); Native("rect", o.IsRectangle);
                    if (!o.StraightLaser && !o.BentLaser) { Native("a", o.A); Native("b", o.B); }
                    Fields(fields, key + "/self", level + 1, "self.");
                });
            }
            ancestors.Remove(id);
        }

        ShowObject(selected, 0, "#" + selected);
        return rows;
    }
}
