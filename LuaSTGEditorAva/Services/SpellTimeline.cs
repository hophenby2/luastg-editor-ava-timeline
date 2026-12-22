using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using LuaSTGEditorSharp.EditorData;
using LuaSTGEditorSharp.EditorData.Node.Boss;
using LuaSTGEditorSharp.EditorData.Node.Project;
using LstgHeadless;

namespace LuaSTGEditorAva.Services;

public sealed record SpellCaptureOptions(int Seed, double X, double Y, int Frames,
    bool SampleParameters = true, bool SampleLoopVariables = true)
{
    public void Validate()
    {
        if (Seed < 0 || !double.IsFinite(X) || !double.IsFinite(Y) || X < -184 || X > 184 || Y < -208 || Y > 192
            || Frames < 1 || Frames > 36000)
            throw new ArgumentException("种子应为非负整数，X 范围为 −184 到 184，Y 范围为 −208 到 192，帧数范围为 1 到 36000。");
    }
}

internal sealed class SpellTimeline : IDisposable
{
    internal enum Kind : byte { Other, Player, Boss, Bullet, Laser, Object, Enemy, Item, Shot }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal readonly struct Sample
    {
        public readonly int Id;
        public readonly float X, Y, Vx, Vy, A, B, Rotation;
        public readonly int Timer;
        public readonly ushort NameId;
        public readonly byte Group;
        public readonly Kind Type;
        public readonly byte Color, Flags;
        private readonly ushort reserved;
        public bool StraightLaser => (Flags & 8) != 0;
        public bool BentLaser => (Flags & 16) != 0;
        public bool Visible => (Flags & 4) == 0;
        public bool Collides => (Flags & 1) != 0;
        public bool IsRectangle => (Flags & 2) != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    public readonly struct LaserPoint
    {
        public readonly float Id, X, Y, Width;
    }
    private readonly List<(long Offset, int Count, int Bullets, int Points, int Packed, int Raw)> index = new();
    private readonly Dictionary<ushort, string> names = new();
    private FileStream stream;
    private long next;
    private const int RowBytes = 44;
    private const int HeaderBytes = 24;
    private SpellParameters parameters;
    private int parameterFrame = -1;
    public SpellParameters Parameters(int frame)
    {
        if (frame == parameterFrame) return parameters;
        var entry = index[frame];
        if (entry.Packed == 0) return null;
        stream.Position = entry.Offset + entry.Count * RowBytes + entry.Points * 16L;
        parameters = new SpellParameters(stream, entry.Packed, entry.Raw);
        parameterFrame = frame;
        return parameters;
    }
    public int Count => index.Count;
    public int Bullets(int frame) => index[frame].Bullets;
    public string ClassName(Sample item) => names.GetValueOrDefault(item.NameId, "");
    public string EndReason { get; private set; }
    public void Dispose() => stream?.Dispose();

    // 仅保留偏移表和当前画面。长时间轴拖动时直接定位整帧，无需从开头重算。
    public Sample[] Read(int frame)
    {
        var entry = index[frame];
        var result = new Sample[entry.Count];
        stream.Position = entry.Offset;
        stream.ReadExactly(MemoryMarshal.AsBytes(result.AsSpan()));
        return result;
    }

    public LaserPoint[] ReadLasers(int frame)
    {
        var entry = index[frame];
        if (entry.Points == 0) return Array.Empty<LaserPoint>();
        var points = new LaserPoint[entry.Points];
        stream.Position = entry.Offset + entry.Count * RowBytes;
        stream.ReadExactly(MemoryMarshal.AsBytes(points.AsSpan()));
        return points;
    }

    private Sample[] scratch = Array.Empty<Sample>();
    public Sample? Find(int frame, int id)
    {
        var entry = index[frame];
        if (scratch.Length < entry.Count) Array.Resize(ref scratch, Math.Max(entry.Count, scratch.Length * 2));
        var rows = scratch.AsSpan(0, entry.Count);
        stream.Position = entry.Offset;
        stream.ReadExactly(MemoryMarshal.AsBytes(rows));
        foreach (ref readonly var item in rows)
            if (item.Id == id) return item;
        return null;
    }

    private void Update(string path, string nameFile, int limit)
    {
        if (stream == null)
        {
            if (!File.Exists(path) || !File.Exists(nameFile) || new FileInfo(path).Length < HeaderBytes) return;
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            foreach (var line in File.ReadLines(nameFile))
            {
                string[] parts = line.Split('\t', 2);
                if (parts.Length == 2 && ushort.TryParse(parts[0], out var id)) names[id] = parts[1];
            }
        }
        Span<int> header = stackalloc int[6];
        long length = stream.Length;
        while (next + HeaderBytes <= length)
        {
            stream.Position = next;
            stream.ReadExactly(MemoryMarshal.AsBytes(header));
            if (header[0] != Count + 1 || Count >= limit || header[1] is < 0 or > 1000000
                || header[2] < 0 || header[2] > header[1] || header[3] is < 0 or > 4000000
                || header[4] is < 0 or > 65*1024*1024 || header[5] is < 0 or > 64*1024*1024)
                throw new InvalidDataException("帧数据损坏，请重新采样。");
            long end = next + HeaderBytes + (long)header[1] * RowBytes + (long)header[3] * 16 + header[4];
            if (end > length) break;
            index.Add((next + HeaderBytes, header[1], header[2], header[3], header[4], header[5]));
            next = end;
        }
    }

    // 选择和导出必须使用同一份节点实例，否则编译器无法识别引用文件内的选中符卡。
    internal sealed class Catalog
    {
        public readonly DocumentData Root;
        public readonly List<TreeNode> Spells = new();
        public readonly Dictionary<string, DocumentData> Sources = new(StringComparer.OrdinalIgnoreCase);

        private Catalog(DocumentData root) { Root = root; }
        public static async Task<Catalog> LoadAsync(DocumentData root, IEnumerable<DocumentData> open)
        {
            var catalog = new Catalog(root);
            var opened = open.ToArray();
            if (!string.IsNullOrEmpty(root.DocPath)) catalog.Sources.Add(Path.GetFullPath(root.DocPath), root);
            async Task Visit(TreeNode node)
            {
                if (node.IsBanned) return;
                if (node is BossSpellCard && node.GetLogicalParent() is BossDefine)
                {
                    catalog.Spells.Add(node);
                    return;
                }
                if (node is ProjectFile include)
                {
                    var path = BossRushMacDebug.IncludePath(node.parentWorkSpace, include);
                    if (catalog.Sources.ContainsKey(path)) return;
                    var child = opened.FirstOrDefault(d => string.Equals(d.DocPath, path, StringComparison.OrdinalIgnoreCase))
                        ?? (await DocumentSession.OpenAsync(path)).Document;
                    catalog.Sources.Add(path, child);
                    await Visit(child.TreeNodes[0]);
                }
                foreach (var child in node.Children) await Visit(child);
            }
            await Visit(root.TreeNodes[0]);
            return catalog;
        }
    }

    public async Task CaptureAsync(Catalog catalog, TreeNode spell, SpellCaptureOptions options,
        Action<string> log, Action progress, CancellationToken cancel)
    {
        options.Validate();
        using var previewLock = BossRushMacDebug.LockPreview();
        await BossRushMacDebug.StopCachedPreviewAsync();
        cancel.ThrowIfCancellationRequested();
        var plan = BossRushMacDebug.ExportTimeline(catalog, spell, options);
        string root = Path.GetDirectoryName(plan.ReportPath);
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, "ava-frames.bin"), nameFile = Path.Combine(root, "ava-classes.tsv");
        File.Delete(path);
        File.Delete(nameFile);
        await BossRushMacDebug.PrepareAsync(plan, LinuxSettings.Instance.BossRushMacDirectory, log);
        cancel.ThrowIfCancellationRequested();
        var info = plan.StartInfo();
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        using var process = Process.Start(info) ?? throw new InvalidOperationException("无法启动符卡采样。");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(TimeSpan.FromMinutes(3));
        string failure = null;
        void ReadSubStatus()
        {
            if (!OperatingSystem.IsWindows()) return;
            string status = WindowsSub.ReadStatus();
            if (string.IsNullOrEmpty(status)) return;
            if (status.StartsWith("ERROR ", StringComparison.Ordinal))
                throw new InvalidDataException(status.Substring(6));
            if (status.StartsWith("DONE ", StringComparison.Ordinal)) EndReason = status.Substring(5);
        }
        async Task Pump(StreamReader reader)
        {
            string line;
            while ((line = await reader.ReadLineAsync()) != null)
            {
                if (line.Contains("BOSSRUSH_ERROR:") || line.Contains("BOSSRUSH_BOOT_ERROR:"))
                {
                    failure = line;
                    deadline.Cancel();
                }
                if (line.Contains("AVA_TIMELINE_DONE:")) EndReason = line.Split(' ').Last();
                if (line.Contains("AVA_TIMELINE_") || line.Contains("ERROR:")) log(line);
            }
        }
        var pipes = Task.WhenAll(Pump(process.StandardOutput), Pump(process.StandardError));
        try
        {
            while (!process.HasExited)
            {
                await Task.Delay(100, deadline.Token);
                ReadSubStatus();
                int prior = Count;
                Update(path, nameFile, options.Frames);
                if (Count != prior)
                {
                    deadline.CancelAfter(TimeSpan.FromMinutes(3));
                    progress();
                }
            }
            await pipes;
            ReadSubStatus();
            Update(path, nameFile, options.Frames);
            if (Count == 0 && EndReason == "parameters")
                throw new InvalidDataException("首帧参数过多，请关闭帧内循环采样后重试。");
            if (failure != null || process.ExitCode != 0 || Count == 0 || EndReason == null || next != stream.Length)
                throw new InvalidDataException(failure ?? $"采样未正常完成（退出码 {process.ExitCode}），请查看 Debug Log。");
            progress();
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new InvalidOperationException(failure ?? "采样超时，请缩短帧数或检查符卡脚本。");
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(true); } catch (InvalidOperationException) { }
                await process.WaitForExitAsync();
            }
            await pipes;
            // 读句柄允许共享删除。窗口关闭或重新采样时释放旧记录。
            File.Delete(path);
            File.Delete(nameFile);
        }
    }
}
