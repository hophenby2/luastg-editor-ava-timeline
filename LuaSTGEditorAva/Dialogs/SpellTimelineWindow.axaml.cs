using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LuaSTGEditorAva.Services;
using LuaSTGEditorSharp.EditorData;
using static LuaSTGEditorAva.Services.SpellTimeline;

namespace LuaSTGEditorAva.Dialogs;

public partial class SpellTimelineWindow : Window
{
    private static readonly string[] Kinds = { "其他", "自机", "Boss", "弹幕", "激光", "Object", "敌人", "道具", "自机弹" };
    private static readonly double[] Rates = { .25, .5, 1, 2 };
    private readonly Catalog catalog;
    private readonly TreeNode[] spells;
    private readonly Action<string> log;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch clock = new();
    private readonly CheckBox[] toggles;
    private readonly string[] labels;
    private int anchor, frame, selected, capturedCard;
    private bool syncing, closed, dirty, navigated;
    private SpellTimeline data;
    private CancellationTokenSource cancel;
    private Sample[] samples = Array.Empty<Sample>();
    private string message = "";
    private SpellCaptureOptions capturedOptions;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private sealed record Row(Sample Item, string Title)
    {
        public string Label => $"#{Item.Id}  {Title}";
        public string X => Item.X.ToString("0.0", Inv);
        public string Y => Item.Y.ToString("0.0", Inv);
    }

    internal SpellTimelineWindow(Catalog catalog, TreeNode selectedNode, Action<string> log)
    {
        InitializeComponent();
        this.catalog = catalog; spells = catalog.Spells.ToArray(); this.log = log;
        Title = "符卡控制器  ·  " + catalog.Root.RawDocName;
        labels = spells.Select((s, i) => {
            var boss = s.GetLogicalParent();
            string name = s.NonMacrolize(0);
            string difficulty = boss.NonMacrolize(1);
            return $"{i+1:00}    {(string.IsNullOrWhiteSpace(name) ? "非符" : name)}    ·    {boss.NonMacrolize(0)}" +
                (difficulty == "All" ? "" : $" / {difficulty}") +
                (s.parentWorkSpace == catalog.Root ? "" : $"    ·    {s.parentWorkSpace.RawDocName}");
        }).ToArray();
        CardPicker.ItemsSource = labels;
        CardPicker.SelectedIndex = Math.Max(0, Array.IndexOf(spells, selectedNode));
        CardPicker.SelectionChanged += (_, _) => { SuggestDuration(); ParametersChanged(); };
        SuggestDuration();
        toggles = new[] { ShowBullets, ShowObjects, ShowBoss, ShowPlayer, ShowLasers, ShowOther };
        foreach (var box in toggles.Append(SizesBox).Append(TraceBox))
            box.IsCheckedChanged += (_, _) => RefreshField();
        foreach (var box in new[] { SeedBox, PlayerX, PlayerY, FrameLimit })
            box.TextChanged += (_, _) => ParametersChanged();
        foreach (var box in new[] { CaptureParameters, CaptureLoops })
            box.IsCheckedChanged += (_, _) => ParametersChanged();
        SetupInspector();
        if (OperatingSystem.IsWindows()) CopyHint.Text = "点击展开层级   ·   Ctrl+C 复制选中行";
        CaptureButton.Click += async (_, _) => await StartOrStop();
        Play.Click += (_, _) => TogglePlay();
        Previous.Click += (_, _) => Seek(frame - 1);
        Next.Click += (_, _) => Seek(frame + 1);
        Rewind.Click += (_, _) => Seek(1);
        Jump.Click += (_, _) => JumpToFrame();
        JumpBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { JumpToFrame(); e.Handled = true; } };
        Speed.SelectionChanged += (_, _) => { if (timer.IsEnabled) { anchor = frame; clock.Restart(); } };
        Scrubber.ValueChanged += (_, _) => { if (!syncing) Seek((int)Math.Round(Scrubber.Value)); };
        Scrubber.AddHandler(PointerPressedEvent, (_, _) => Pause(), RoutingStrategies.Tunnel);
        Density.Seek = Seek;
        timer.Tick += (_, _) =>
        {
            int next = anchor + (int)(clock.Elapsed.TotalSeconds * 60 * Rates[Math.Max(0, Speed.SelectedIndex)]);
            if (next >= data.Count) { if (cancel == null) Pause(); else { anchor = data.Count; clock.Restart(); } }
            ShowFrame(next);
        };
        AddHandler(KeyDownEvent, HandleKeys, RoutingStrategies.Tunnel);
        Field.Pick = id => { navigated = true; Pause(); selected = id; RefreshSelection(true); };
        Field.Moved = p => PointerText.Text = $"X {p.X:0.0}    Y {p.Y:0.0}";
        Field.SetStart = p =>
        {
            if (cancel != null) return;
            PlayerX.Text = p.X.ToString("0.#", Inv);
            PlayerY.Text = p.Y.ToString("0.#", Inv);
            SetPlacing(false); ParametersChanged();
        };
        PlaceButton.Click += (_, _) => { Pause(); SetPlacing(!Field.Placing); };
        ResetView.Click += (_, _) => Field.ResetCamera();
        ObjectFilter.TextChanged += (_, _) => RefreshField();
        ObjectList.SelectionChanged += (_, _) =>
        {
            if (syncing || ObjectList.SelectedItem is not Row item) return;
            navigated = true; Pause(); selected = item.Item.Id; RefreshSelection(false);
        };
        Closed += (_, _) =>
        {
            closed = true; timer.Stop();
            if (cancel != null) cancel.Cancel();
            else data?.Dispose();
        };
        ParametersChanged();
    }

    private void SuggestDuration()
    {
        if (CardPicker.SelectedIndex < 0) return;
        var card = spells[CardPicker.SelectedIndex];
        FrameLimit.Text = double.TryParse(card.NonMacrolize(3), NumberStyles.Float, Inv, out var seconds) &&
            double.IsFinite(seconds) && seconds > 0 ? Math.Clamp(Math.Ceiling(seconds * 60), 1, 36000).ToString(Inv) : "1800";
    }

    private SpellCaptureOptions Options()
    {
        if (!int.TryParse(SeedBox.Text, NumberStyles.Integer, Inv, out int seed) ||
            !int.TryParse(FrameLimit.Text, NumberStyles.Integer, Inv, out int frames) ||
            !double.TryParse(PlayerX.Text, NumberStyles.Float, Inv, out double x) ||
            !double.TryParse(PlayerY.Text, NumberStyles.Float, Inv, out double y))
            throw new ArgumentException("请输入整数种子和帧数，以及有效的自机坐标。");
        var result = new SpellCaptureOptions(seed, x, y, frames, CaptureParameters.IsChecked == true, CaptureLoops.IsChecked == true);
        result.Validate();
        return result;
    }

    private void SetPlacing(bool value)
    {
        Field.Placing = value;
        PlaceButton.Content = value ? "取消选点" : "设置起点";
        UpdateMessage(); Field.InvalidateVisual();
    }

    private void ParametersChanged()
    {
        if (cancel != null) return;
        SpellCaptureOptions options = null;
        try { options = Options(); Field.Start = new Point(options.X, options.Y); }
        catch (ArgumentException) { }
        dirty = data != null && (capturedOptions != options || capturedCard != CardPicker.SelectedIndex);
        if (data == null) Inspector.IsVisible = CaptureParameters.IsChecked == true || CaptureLoops.IsChecked == true;
        Field.ShowOrigin = data == null || dirty;
        Field.InvalidateVisual(); UpdateMessage();
    }

    private void UpdateMessage()
    {
        StateText.Text = Field.Placing ? "点击画布设置自机起点，然后重新采样。" :
            dirty ? "参数已改动。画面仍为上次采样，点击重新采样应用更改。" :
            message.Length == 0 ? "设定种子和起点后开始采样。自机不射击，受保护。采样会关闭当前调试预览。" : message;
    }

    private async Task StartOrStop()
    {
        if (cancel != null) { cancel.Cancel(); return; }
        SpellCaptureOptions options;
        try { options = Options(); }
        catch (ArgumentException ex) { StateText.Text = ex.Message; return; }
        if (CardPicker.SelectedIndex < 0) return;
        Pause(); SetPlacing(false);
        cancel = new CancellationTokenSource();
        foreach (var control in new Control[] { CardPicker, SeedBox, PlayerX, PlayerY, FrameLimit, PlaceButton, CaptureParameters, CaptureLoops }) control.IsEnabled = false;
        CaptureButton.Content = "停止采样";
        capturedCard = CardPicker.SelectedIndex;
        capturedOptions = options;
        Inspector.IsVisible = options.SampleParameters || options.SampleLoopVariables;
        ResetInspector();
        data?.Dispose(); data = new SpellTimeline();
        Density.Data = data; Density.Frame = 1; Density.InvalidateVisual();
        dirty = false; navigated = false; selected = 0; frame = 0;
        Field.ShowOrigin = true; samples = Array.Empty<Sample>();
        Field.Curves = Array.Empty<LaserPoint>();
        ViewTitle.Text = labels[capturedCard];
        TimeText.Text = "0 / 0 帧   ·   0.00 s";
        SetTransport(false); RefreshField();
        message = "正在准备原生引擎…"; UpdateMessage();
        try
        {
            await data.CaptureAsync(catalog, spells[capturedCard], options, log, () =>
            {
                if (closed) return;
                message = $"采样中   {data.Count:N0} / {options.Frames:N0} 帧    ·    可拖动查看已完成的帧";
                Field.ShowOrigin = false;
                SetTransport(true);
                if (frame == 0) ShowFrame(1);
                else UpdateTime();
                Density.InvalidateVisual(); UpdateMessage();
            }, cancel.Token);
            message = data.EndReason switch
            {
                "limit" => "已达 384 MiB 采样上限，可查看已记录的帧。",
                "parameters" => "单帧参数过多，已保留之前的帧。可关闭帧内循环采样后重试。",
                "end" => "符卡已结束",
                _ => "采样完成"
            };
            if (frame == 1 && !navigated && !timer.IsEnabled)
            {
                int first = 0;
                while (first < data.Count && data.Bullets(first) == 0) first++;
                if (first < data.Count) ShowFrame(Math.Min(data.Count, first + 61));
            }
        }
        catch (OperationCanceledException) { message = "采样已停止"; }
        catch (Exception ex) { message = "采样失败  " + ex.Message; log(ex.ToString()); }
        finally
        {
            cancel.Dispose(); cancel = null;
            if (closed) data?.Dispose();
            else
            {
                foreach (var control in new Control[] { CardPicker, SeedBox, PlayerX, PlayerY, FrameLimit, PlaceButton, CaptureParameters, CaptureLoops }) control.IsEnabled = true;
                CaptureButton.Content = "重新采样";
                if (data.Count == 0) { data.Dispose(); data = null; Density.Data = null; }
                else
                {
                    message += $"    ·    种子 {options.Seed}    ·    起点 ({options.X}, {options.Y})";
                    SetTransport(true);
                    if (frame == 0) ShowFrame(1);
                }
                UpdateMessage();
            }
        }
    }

    private void SetTransport(bool enabled)
    {
        Transport.IsEnabled = JumpPanel.IsEnabled = Scrubber.IsEnabled = enabled;
        syncing = true;
        Scrubber.Maximum = Math.Max(1, data.Count);
        if (!enabled) Scrubber.Value = 1;
        syncing = false;
    }

    private void HandleKeys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.C && e.KeyModifiers.HasFlag(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control) && ParameterList.IsKeyboardFocusWithin
            && ParameterList.SelectedItem is ParameterRow row && Clipboard != null)
        {
            _ = Clipboard.SetTextAsync(row.Description);
            e.Handled = true;
            return;
        }
        if (e.Source is TextBox || e.Source is ComboBox || CardPicker.IsDropDownOpen || Speed.IsDropDownOpen || data?.Count is not > 0) return;
        switch (e.Key)
        {
            case Key.Space: TogglePlay(); break;
            case Key.Left: Seek(frame - 1); break;
            case Key.Right: Seek(frame + 1); break;
            case Key.Home: Seek(1); break;
            case Key.End: Seek(data.Count); break;
            default: return;
        }
        e.Handled = true;
    }

    private void JumpToFrame()
    {
        if (int.TryParse(JumpBox.Text, out int f)) { Seek(f); Field.Focus(); }
        else StateText.Text = "请输入要跳转到的整数帧号。";
    }

    private void Pause()
    {
        timer.Stop(); clock.Reset(); Play.Content = "播放";
    }

    private void TogglePlay()
    {
        navigated = true;
        if (timer.IsEnabled) { Pause(); return; }
        if (data?.Count is not > 0) return;
        if (frame == data.Count) ShowFrame(1);
        anchor = frame; clock.Restart(); timer.Start(); Play.Content = "暂停";
    }

    private void Seek(int value) { navigated = true; Pause(); ShowFrame(value); }
    private void UpdateTime() => TimeText.Text = $"{frame:N0} / {data.Count:N0} 帧    ·    {(frame-1)/60.0:0.00} s";
    private void ShowFrame(int value)
    {
        if (data?.Count is not > 0) return;
        int f = Math.Clamp(value, 1, data.Count);
        if (frame == f) return;
        frame = f;
        syncing = true; Scrubber.Value = frame; syncing = false;
        Density.Frame = frame; Density.InvalidateVisual();
        samples = data.Read(frame-1);
        Field.Curves = data.ReadLasers(frame-1);
        UpdateTime(); RefreshField();
    }

    private static int Layer(Kind type) => type switch
    {
        Kind.Bullet => 0, Kind.Object => 1, Kind.Boss or Kind.Enemy => 2,
        Kind.Player => 3, Kind.Laser => 4, _ => 5
    };
    private static readonly string[] LayerNames = { "弹幕", "Object", "Boss / 敌人", "自机", "激光", "其他" };
    private string Label(Sample item)
    {
        string name = data.ClassName(item);
        return name.Length == 0 ? Kinds[(int)item.Type] : name;
    }

    private void RefreshField()
    {
        int[] counts = new int[6];
        var enabled = toggles.Select(b => b.IsChecked == true).ToArray();
        string search = ObjectFilter.Text?.Trim() ?? "";
        var shown = new List<Sample>(samples.Length);
        foreach (ref readonly var item in samples.AsSpan())
        {
            int layer = Layer(item.Type);
            counts[layer]++;
            if (!enabled[layer]) continue;
            if (search.Length > 0 && !(search[0] == '#' ? search == "#" + item.Id :
                Label(item).Contains(search, StringComparison.OrdinalIgnoreCase) ||
                Kinds[(int)item.Type].Contains(search, StringComparison.OrdinalIgnoreCase))) continue;
            shown.Add(item);
        }
        for (int i=0; i<6; i++) toggles[i].Content = $"{LayerNames[i]}  {counts[i]}";
        CountText.Text = $"{samples.Length:N0} 个对象";
        Field.Items = shown.ToArray();
        Field.Sizes = SizesBox.IsChecked == true;
        ListHint.Text = $"显示 {shown.Count:N0} / {samples.Length:N0}";
        syncing = true;
        ObjectList.ItemsSource = new ObjectRows(Field.Items, this);
        syncing = false;
        RefreshSelection(false);
    }

    // 虚拟列表只为可见行构造显示文本，密集弹幕播放时不会逐帧分配几千个行对象。
    private sealed class ObjectRows : System.Collections.IList
    {
        private readonly Sample[] items;
        private readonly SpellTimelineWindow owner;
        private readonly Dictionary<int, Row> visible = new();
        public ObjectRows(Sample[] items, SpellTimelineWindow owner) { this.items = items; this.owner = owner; }
        public int Count => items.Length;
        public object this[int i]
        {
            get
            {
                if (!visible.TryGetValue(i, out var row)) visible[i] = row = new Row(items[i], owner.Label(items[i]));
                return row;
            }
            set => throw new NotSupportedException();
        }
        public int IndexOf(object value) => value is Row row ? Array.FindIndex(items, o => o.Id == row.Item.Id) : -1;
        public bool Contains(object value) => IndexOf(value) >= 0;
        public System.Collections.IEnumerator GetEnumerator() { for (int i = 0; i < Count; i++) yield return this[i]; }
        public void CopyTo(Array array, int index) { for (int i=0; i<Count; i++) array.SetValue(this[i], index+i); }
        public bool IsFixedSize => true;
        public bool IsReadOnly => true;
        public bool IsSynchronized => false;
        public object SyncRoot => this;
        public int Add(object value) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public void Insert(int index, object value) => throw new NotSupportedException();
        public void Remove(object value) => throw new NotSupportedException();
        public void RemoveAt(int index) => throw new NotSupportedException();
    }

    private void RefreshSelection(bool scroll)
    {
        Field.Selected = selected;
        Field.Trail.Clear();
        int index = Array.FindIndex(Field.Items, o => o.Id == selected);
        syncing = true;
        ObjectList.SelectedIndex = index;
        if (scroll && index >= 0) ObjectList.ScrollIntoView(index);
        syncing = false;
        if (index < 0)
        {
            PickedName.Text = selected == 0 ? "对象检查" : $"#{selected}  当前帧未显示";
            PickedPosition.Text = selected == 0 ? "在画布或列表中选择对象" : "可拖动时间轴或调整筛选条件";
            PickedMotion.Text = ""; PickedInfo.Text = "";
        }
        else
        {
            var item = Field.Items[index];
            PickedName.Text = $"#{item.Id}   {Label(item)}";
            PickedPosition.Text = $"X  {item.X:0.00}       Y  {item.Y:0.00}";
            PickedMotion.Text = $"Vx {item.Vx:0.00}    Vy {item.Vy:0.00}    角度 {item.Rotation:0.#}°";
            PickedInfo.Text = $"{Kinds[(int)item.Type]}  ·  组 {item.Group}  ·  timer {item.Timer}  ·  " +
                (item.StraightLaser ? $"长 {item.A:0.#} 宽 {item.B:0.#}" :
                 item.BentLaser ? $"{item.A:0} 点 宽 {item.B:0.#}" : $"a {item.A:0.#}  b {item.B:0.#}");
            if (TraceBox.IsChecked == true)
            {
                for (int i = frame - 1; i >= Math.Max(0, frame - 61); i--)
                {
                    var prior = i == frame - 1 ? item : data.Find(i, item.Id);
                    if (prior == null) break;
                    Field.Trail.Add(new Point(prior.Value.X, prior.Value.Y));
                }
            }
        }
        RefreshInspector(index >= 0);
        Field.InvalidateVisual();
    }
}
