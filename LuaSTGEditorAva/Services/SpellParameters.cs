using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LuaSTGEditorAva.Services;

// 每帧独立压缩。只解码选中帧的索引，展开某个对象时才解析它的 Lua 属性。
internal sealed class SpellParameters
{
    private readonly byte[] buffer;
    private readonly Dictionary<int, (int Start, int Size)> records = new();
    private readonly Dictionary<int, List<int>> children = new();
    public int Count => records.Count;
    public IReadOnlyList<int> Children(int id) => children.TryGetValue(id, out var list) ? list : Array.Empty<int>();

    public SpellParameters(Stream input, int packed, int raw)
    {
        var bytes = new byte[packed];
        input.ReadExactly(bytes);
        using var zip = new ZLibStream(new MemoryStream(bytes), CompressionMode.Decompress);
        buffer = new byte[raw];
        zip.ReadExactly(buffer);
        int pos = 0;
        int Number()
        {
            if (!Utf8Parser.TryParse(buffer.AsSpan(pos), out int value, out int length)
                || pos + length >= raw || buffer[pos+length] != ' ')
                throw new InvalidDataException("对象参数索引无效。");
            pos += length + 1;
            return value;
        }
        while (pos < raw)
        {
            int id = Number(), parent = Number();
            int length = buffer.AsSpan(pos).IndexOf((byte)'\n');
            if (length <= 0 || !records.TryAdd(id, (pos, length)))
                throw new InvalidDataException("对象参数记录无效。");
            if (parent > 0 && parent != id)
            {
                if (!children.TryGetValue(parent, out var list)) children[parent] = list = new();
                list.Add(id);
            }
            pos += length + 1;
        }
    }

    public JObject Read(int id)
    {
        if (!records.TryGetValue(id, out var entry)) return null;
        using var reader = new JsonTextReader(new StringReader(Encoding.UTF8.GetString(buffer, entry.Start, entry.Size)))
            { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }
}
