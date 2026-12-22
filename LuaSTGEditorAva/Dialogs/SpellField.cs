using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using LuaSTGEditorAva.Services;
using static LuaSTGEditorAva.Services.SpellTimeline;

namespace LuaSTGEditorAva.Dialogs;

public sealed class SpellField : Control
{
    private static readonly IBrush Stage = Brush.Parse("#101E31"), Edge = Brush.Parse("#6985A3");
    private static readonly IPen Grid = new Pen(Brush.Parse("#21354D")), Axis = new Pen(Brush.Parse("#435D79"));
    private static readonly IPen PathPen = new Pen(Brush.Parse("#FFC459"), 1.7), Halo = new Pen(Brushes.White, 1.5);
    private static readonly IBrush[] Palette = Array.ConvertAll(new[] {
        "#B5C1D5","#76F1B7","#FF84AC","#69DEFC","#BD9AFF","#FFBE69","#FF84AC","#FFDA83","#A1E9BB"
    }, Brush.Parse);
    private static readonly TypeFaceCache Labels = new();

    private sealed class TypeFaceCache : Dictionary<int, FormattedText>
    {
        public FormattedText Get(int value)
        {
            if (!TryGetValue(value, out var label))
                this[value] = label = new FormattedText(value.ToString(), CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, Typeface.Default, 10, Brush.Parse("#8FA4BE"));
            return label;
        }
    }

    internal Sample[] Items = Array.Empty<Sample>();
    internal LaserPoint[] Curves = Array.Empty<LaserPoint>();
    internal readonly List<Point> Trail = new();
    internal Point Start = new(0, -176);
    internal int Selected;
    internal bool Sizes, Placing, ShowOrigin = true;
    internal Action<int> Pick;
    internal Action<Point> SetStart, Moved;
    private double zoom = 1;
    private Vector pan;
    private Point? down;
    private Vector oldPan;
    private static double SegmentDistance(Point p, Point a, Point b)
    {
        Vector segment = b - a, offset = p - a;
        double length2 = segment.X * segment.X + segment.Y * segment.Y;
        if (length2 <= 0) return offset.Length;
        double t = Math.Clamp((offset.X * segment.X + offset.Y * segment.Y) / length2, 0, 1);
        return (offset - segment * t).Length;
    }
    private double Scale => Math.Max(.01, Math.Min((Bounds.Width - 60) / 384, (Bounds.Height - 30) / 448)) * zoom;
    private Point Center => new Point(Bounds.Width / 2, Bounds.Height / 2) + pan;
    private Point Screen(double x, double y) => new(Center.X + x * Scale, Center.Y - y * Scale);
    private Point World(Point p) => new((p.X - Center.X) / Scale, (Center.Y - p.Y) / Scale);

    public void ResetCamera() { pan = default; zoom = 1; InvalidateVisual(); }

    public override void Render(DrawingContext dc)
    {
        base.Render(dc);
        dc.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var area = new Rect(Screen(-192, 224), Screen(192, -224));
        dc.DrawRectangle(Stage, new Pen(Edge), area);
        for (int i = -192; i <= 192; i += 32)
        {
            var pen = i == 0 ? Axis : Grid;
            if (Math.Abs(i) < 192) dc.DrawLine(pen, Screen(i, 224), Screen(i, -224));
            dc.DrawLine(pen, Screen(-192, i), Screen(192, i));
            if (i % 64 != 0) continue;
            var label = Labels.Get(i);
            dc.DrawText(label, new Point(area.Left - label.Width - 5, Screen(0, i).Y - 6));
            dc.DrawText(label, new Point(Screen(i, 0).X - label.Width / 2, area.Bottom + 2));
        }
        var scale = Scale;
        if (Curves.Length > 0)
        {
            var laserIds = new HashSet<int>();
            foreach (ref readonly var item in Items.AsSpan()) if (item.BentLaser) laserIds.Add(item.Id);
            for (int i = 1; i < Curves.Length; i++)
            {
                var p = Curves[i - 1]; var q = Curves[i];
                if (p.Id != q.Id || !laserIds.Contains((int)p.Id) || !float.IsFinite(p.X + p.Y + q.X + q.Y + q.Width)) continue;
                dc.DrawLine(new Pen(Palette[(int)Kind.Laser], Math.Clamp(q.Width * scale, 1, 100)),
                    Screen(p.X, p.Y), Screen(q.X, q.Y));
            }
        }
        if (Trail.Count > 1)
            for (int i = 1; i < Trail.Count; i++)
                dc.DrawLine(PathPen, Screen(Trail[i-1].X, Trail[i-1].Y), Screen(Trail[i].X, Trail[i].Y));

        Sample? selected = null;
        // 最后画自机、发射源和 Boss，防止被密集弹幕遮住。
        for (int pass = 0; pass < 2; pass++)
        foreach (ref readonly var item in Items.AsSpan())
        {
            if ((item.Type is Kind.Player or Kind.Boss or Kind.Object) != (pass == 1)) continue;
            Point p = Screen(item.X, item.Y);
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y)) continue;
            if (item.Id == Selected) selected = item;
            var brush = Palette[(int)item.Type];
            double radius = Math.Clamp(scale * 2.35, 1.8, 6);
            if (item.StraightLaser && float.IsFinite(item.A + item.B + item.Rotation))
            {
                double angle = item.Rotation * Math.PI / 180;
                var end = Screen(item.X + Math.Cos(angle) * item.A, item.Y + Math.Sin(angle) * item.A);
                dc.DrawLine(new Pen(brush, Math.Clamp(item.B * scale, 1, 100)), p, end);
            }
            if (Sizes && !item.StraightLaser && !item.BentLaser && item.A > 0 && item.B > 0 && float.IsFinite(item.A + item.B + item.Rotation))
            {
                double a = Math.Min(item.A * scale, 3000), b = Math.Min(item.B * scale, 3000);
                using var transform = dc.PushTransform(Matrix.CreateRotation(-item.Rotation * Math.PI / 180, p));
                using var alpha = dc.PushOpacity(item.Collides ? .83 : .38);
                if (item.IsRectangle) dc.DrawRectangle(brush, null, new Rect(p.X-a, p.Y-b, a*2, b*2));
                else dc.DrawEllipse(brush, null, p, a, b);
                if (pass == 0) continue;
            }
            if (item.Type == Kind.Player)
                Cross(dc, p);
            else if (item.Type == Kind.Object)
            {
                using var transform = dc.PushTransform(Matrix.CreateRotation(Math.PI/4, p));
                dc.DrawRectangle(brush, new Pen(Stage, 1.3), new Rect(p.X-4, p.Y-4, 8, 8));
            }
            else if (item.Type == Kind.Boss)
            {
                dc.DrawEllipse(Stage, new Pen(brush, 2), p, 8, 8);
                dc.DrawEllipse(brush, null, p, 3, 3);
            }
            else if (item.Type == Kind.Other) dc.DrawEllipse(null, new Pen(brush), p, 2.7, 2.7);
            else dc.DrawEllipse(brush, null, p, radius, radius);
        }
        if (ShowOrigin || Placing)
        {
            var initial = Screen(Start.X, Start.Y);
            Cross(dc, initial);
            if (Items.Length > 0) dc.DrawEllipse(null, PathPen, initial, 13, 13);
        }
        if (selected is Sample s)
        {
            Point here = Screen(s.X, s.Y);
            dc.DrawEllipse(null, Halo, here, 11, 11);
            if (float.IsFinite(s.Vx + s.Vy)) dc.DrawLine(Halo, here, Screen(s.X + 5*s.Vx, s.Y + 5*s.Vy));
        }
    }

    private static void Cross(DrawingContext dc, Point p)
    {
        var pen = new Pen(Palette[(int)Kind.Player], 1.6);
        dc.DrawEllipse(Stage, pen, p, 6.5, 6.5);
        dc.DrawLine(pen, p - new Vector(10,0), p + new Vector(10,0));
        dc.DrawLine(pen, p - new Vector(0,10), p + new Vector(0,10));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        var p = e.GetPosition(this);
        if (Placing || e.KeyModifiers.HasFlag(KeyModifiers.Shift) || Items.Length == 0 && ShowOrigin)
        {
            var w = World(p);
            SetStart?.Invoke(new Point(Math.Clamp(Math.Round(w.X, 1), -184, 184), Math.Clamp(Math.Round(w.Y, 1), -208, 192)));
            return;
        }
        down = p; oldPan = pan;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        if (down is Point start)
        {
            pan = oldPan + (p - start);
            InvalidateVisual();
        }
        Moved?.Invoke(World(p));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (down is not Point start) return;
        var p = e.GetPosition(this);
        down = null; e.Pointer.Capture(null);
        if (((Vector)(p - start)).Length > 4) return;
        int id = 0;
        double nearest = 12;
        foreach (ref readonly var o in Items.AsSpan())
        {
            double distance = ((Vector)(p - Screen(o.X, o.Y))).Length;
            if (o.StraightLaser)
            {
                double a = o.Rotation * Math.PI / 180;
                distance = SegmentDistance(p, Screen(o.X, o.Y), Screen(o.X + Math.Cos(a)*o.A, o.Y + Math.Sin(a)*o.A));
            }
            if (distance <= nearest) { nearest = distance; id = o.Id; }
        }
        if (Curves.Length > 0)
        {
            var visible = new HashSet<int>();
            foreach (ref readonly var o in Items.AsSpan()) if (o.BentLaser) visible.Add(o.Id);
            for (int i=1; i<Curves.Length; i++)
            {
                var a=Curves[i-1]; var b=Curves[i];
                if (a.Id != b.Id || !visible.Contains((int)a.Id)) continue;
                double distance = SegmentDistance(p, Screen(a.X, a.Y), Screen(b.X, b.Y));
                if (distance <= nearest) { nearest = distance; id = (int)a.Id; }
            }
        }
        Pick?.Invoke(id);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => down = null;

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        var p = e.GetPosition(this);
        var w = World(p);
        zoom = Math.Clamp(zoom * Math.Pow(1.15, e.Delta.Y), .45, 12);
        pan += p - Screen(w.X, w.Y);
        InvalidateVisual(); e.Handled = true;
    }
}

public sealed class BulletDensity : Control
{
    internal SpellTimeline Data;
    internal int Frame;
    internal Action<int> Seek;
    private static readonly IPen Bars = new Pen(Brush.Parse("#467EA4"), 1.5);
    private static readonly IPen CursorLine = new Pen(Brush.Parse("#72E6FB"), 2);
    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(Brush.Parse("#162334"), new Rect(Bounds.Size));
        if (Data == null || Data.Count < 1) return;
        int peak = 1;
        for (int f = 0; f < Data.Count; f++) peak = Math.Max(peak, Data.Bullets(f));
        int width = Math.Max(1, (int)Bounds.Width);
        for (int x = 0; x < width; x++)
        {
            int start = x * Data.Count / width, end = (x + 1) * Data.Count / width;
            int count = Data.Bullets(start);
            for (int i = start + 1; i < end; i++) count = Math.Max(count, Data.Bullets(i));
            dc.DrawLine(Bars, new Point(x, Bounds.Height), new Point(x, Bounds.Height * (1 - (double)count / peak)));
        }
        double at = (Frame - 1) * Bounds.Width / Math.Max(1, Data.Count - 1);
        dc.DrawLine(CursorLine, new Point(at, 0), new Point(at, Bounds.Height));
    }

    private void Lookup(PointerEventArgs e)
    {
        if (Data?.Count > 0)
            Seek?.Invoke(1 + (int)Math.Round(Math.Clamp(e.GetPosition(this).X / Math.Max(1, Bounds.Width), 0, 1) * (Data.Count - 1)));
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { e.Pointer.Capture(this); Lookup(e); }
    protected override void OnPointerMoved(PointerEventArgs e) { if (e.Pointer.Captured == this) Lookup(e); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) => e.Pointer.Capture(null);
}
