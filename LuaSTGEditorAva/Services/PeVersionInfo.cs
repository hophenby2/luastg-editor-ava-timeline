using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LuaSTGEditorAva.Services
{
    public sealed class PeVersionInfo
    {
        public string ProductName { get; private set; } = "";
        public string ProductVersion { get; private set; } = "";
        public string FileDescription { get; private set; } = "";

        public static PeVersionInfo Read(string path)
        {
            try
            {
                return ReadFromBytes(File.ReadAllBytes(path));
            }
            catch
            {
                return null;
            }
        }

        public static PeVersionInfo ReadFromBytes(byte[] data)
        {
            try
            {
                if (data == null || data.Length < 0x40
                    || data[0] != (byte)'M' || data[1] != (byte)'Z')
                    return null;
                int peOff = BitConverter.ToInt32(data, 0x3C);
                if (peOff <= 0 || peOff + 24 > data.Length
                    || BitConverter.ToUInt32(data, peOff) != 0x00004550)
                    return null;
                int coff = peOff + 4;
                int numSections = BitConverter.ToUInt16(data, coff + 2);
                int sizeOptional = BitConverter.ToUInt16(data, coff + 16);
                int optional = coff + 20;
                if (optional + 2 > data.Length) return null;
                ushort magic = BitConverter.ToUInt16(data, optional);
                if (magic != 0x10B && magic != 0x20B) return null;
                int dataDirs = optional + (magic == 0x20B ? 112 : 96);
                if (dataDirs + 24 > data.Length) return null;
                int resRva = BitConverter.ToInt32(data, dataDirs + 16);
                int resSize = BitConverter.ToInt32(data, dataDirs + 20);
                if (resRva == 0 || resSize == 0) return null;
                int sections = optional + sizeOptional;
                int resBase = RvaToOffset(data, sections, numSections, resRva);
                if (resBase < 0) return null;

                int versionType = FindResourceEntry(data, resBase, resBase, 16);
                if (versionType < 0) return null;
                int versionName = FindResourceEntry(data, resBase, versionType, 1);
                if (versionName < 0) return null;
                int langEntry = FirstEntry(versionName, data);
                if (langEntry < 0) return null;
                int dataEntry = ResolveEntryTarget(data, resBase, langEntry);
                if (dataEntry < 0 || dataEntry + 8 > data.Length) return null;
                int valueRva = BitConverter.ToInt32(data, dataEntry);
                int valueSize = BitConverter.ToInt32(data, dataEntry + 4);
                int valueOff = RvaToOffset(data, sections, numSections, valueRva);
                if (valueOff < 0 || valueSize <= 0 || valueOff + valueSize > data.Length)
                    return null;

                Dictionary<string, string> strings = new Dictionary<string, string>(
                    StringComparer.OrdinalIgnoreCase);
                WalkVersionChildren(data, valueOff, valueOff + valueSize, strings, 0);

                PeVersionInfo info = new PeVersionInfo();
                info.ProductName = strings.GetValueOrDefault("ProductName", "");
                info.ProductVersion = strings.GetValueOrDefault("ProductVersion", "");
                info.FileDescription = strings.GetValueOrDefault("FileDescription", "");
                return info;
            }
            catch
            {
                return null;
            }
        }

        private static int RvaToOffset(byte[] data, int sections, int numSections, int rva)
        {
            for (int i = 0; i < numSections; i++)
            {
                int sh = sections + i * 40;
                if (sh + 40 > data.Length) return -1;
                int virtualSize = BitConverter.ToInt32(data, sh + 8);
                int virtualAddress = BitConverter.ToInt32(data, sh + 12);
                int rawData = BitConverter.ToInt32(data, sh + 20);
                if (rva >= virtualAddress && rva < virtualAddress + Math.Max(virtualSize, 1))
                {
                    int off = rawData + (rva - virtualAddress);
                    return off >= 0 && off < data.Length ? off : -1;
                }
            }
            return -1;
        }

        private static int FindResourceEntry(byte[] data, int resBase, int dirOff, int id)
        {
            if (dirOff + 16 > data.Length) return -1;
            int named = BitConverter.ToUInt16(data, dirOff + 12);
            int ids = BitConverter.ToUInt16(data, dirOff + 14);
            for (int i = 0; i < named + ids; i++)
            {
                int entry = dirOff + 16 + i * 8;
                if (entry + 8 > data.Length) return -1;
                int nameOrId = BitConverter.ToInt32(data, entry);
                if ((nameOrId & unchecked((int)0x80000000)) != 0) continue;
                if ((ushort)nameOrId == id) return ResolveEntryTarget(data, resBase, entry);
            }
            return -1;
        }

        private static int FirstEntry(int dirOff, byte[] data)
        {
            if (dirOff + 16 > data.Length) return -1;
            int named = BitConverter.ToUInt16(data, dirOff + 12);
            int ids = BitConverter.ToUInt16(data, dirOff + 14);
            if (named + ids == 0) return -1;
            return dirOff + 16 + named * 8;
        }

        private static int ResolveEntryTarget(byte[] data, int resBase, int entryOff)
        {
            int offsetToData = BitConverter.ToInt32(data, entryOff + 4);
            return resBase + (offsetToData & 0x7FFFFFFF);
        }

        private static void WalkVersionChildren(byte[] data, int blockStart, int end,
            Dictionary<string, string> strings, int depth)
        {
            if (blockStart < 0 || blockStart + 6 > end) return;
            int length = BitConverter.ToUInt16(data, blockStart);
            if (length <= 0 || blockStart + length > end) length = end - blockStart;
            int blockEnd = Math.Min(blockStart + length, end);
            int valueLength = BitConverter.ToUInt16(data, blockStart + 2);
            int pos = (SkipUtf16Z(data, blockStart + 6, blockEnd) + 3) & ~3;
            pos += valueLength;
            pos = (pos + 3) & ~3;
            if (pos + 4 <= blockEnd && BitConverter.ToUInt32(data, pos) == 0xFEEF04BD)
                pos += 52;
            while (pos + 6 <= blockEnd)
            {
                int childLength = BitConverter.ToUInt16(data, pos);
                if (childLength <= 0 || pos + childLength > blockEnd) break;
                int childEnd = pos + childLength;
                int childValueLength = BitConverter.ToUInt16(data, pos + 2);
                int keyEnd = SkipUtf16Z(data, pos + 6, childEnd);
                string childKey = ReadUtf16Z(data, pos + 6);
                int valuePos = (keyEnd + 3) & ~3;
                if (depth >= 2)
                {
                    if (!string.IsNullOrEmpty(childKey) && !strings.ContainsKey(childKey))
                    {
                        strings[childKey] = ReadUtf16Value(data, valuePos,
                            Math.Min(valuePos + childValueLength * 2, childEnd));
                    }
                }
                else if (!string.Equals(childKey, "VarFileInfo", StringComparison.OrdinalIgnoreCase))
                {
                    int nextDepth = depth == 0
                        ? (string.Equals(childKey, "StringFileInfo", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                        : 2;
                    WalkVersionChildren(data, pos, childEnd, strings, nextDepth);
                }
                pos = (childEnd + 3) & ~3;
            }
        }

        private static int SkipUtf16Z(byte[] data, int pos, int end)
        {
            while (pos + 1 < end)
            {
                if (BitConverter.ToUInt16(data, pos) == 0) return pos + 2;
                pos += 2;
            }
            return end;
        }

        private static string ReadUtf16Z(byte[] data, int pos)
        {
            int start = pos;
            while (pos + 1 < data.Length && BitConverter.ToUInt16(data, pos) != 0) pos += 2;
            return Encoding.Unicode.GetString(data, start, pos - start);
        }

        private static string ReadUtf16Value(byte[] data, int pos, int limit)
        {
            int start = pos;
            limit = Math.Min(limit, data.Length);
            while (pos + 1 < limit && BitConverter.ToUInt16(data, pos) != 0) pos += 2;
            return Encoding.Unicode.GetString(data, start, pos - start);
        }
    }

    public static class EngineVersionDetector
    {
        private static readonly (string Marker, string Id)[] NativeMarkers =
            new[]
            {
                ("LuaSTG Ex Plus", "LuaSTG ExPlus"),
                ("LuaSTG Plus", "LuaSTG ExPlus"),
                ("LuaSTG Sub", "LuaSTG Sub"),
                ("LuaSTG -x", "LuaSTG -x"),
                ("LuaSTG Evo", "LuaSTG Evo"),
                ("LuaSTG Flux", "LuaSTG Flux"),
            };

        public static (string Id, string Product, string Version)? Detect(string exePath)
        {
            try
            {
                if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return null;
                WineRunner.EngineBinaryKind kind = WineRunner.DetectBinaryKind(exePath);
                if (kind == WineRunner.EngineBinaryKind.Unknown) return null;
                byte[] data = File.ReadAllBytes(exePath);
                string name;
                string version;
                if (kind == WineRunner.EngineBinaryKind.Windows)
                {
                    PeVersionInfo info = PeVersionInfo.ReadFromBytes(data);
                    name = info?.ProductName ?? "";
                    version = info?.ProductVersion ?? "";
                }
                else
                {
                    (name, version) = ScanNativeProduct(data);
                }
                if (string.IsNullOrEmpty(name)) return null;
                string id = null;
                if (name.Contains("Plus")) id = "LuaSTG ExPlus";
                else if (name.Contains("Sub")) id = "LuaSTG Sub";
                else if (name.Contains("-x")) id = "LuaSTG -x";
                else if (name.Contains("Evo")) id = "LuaSTG Evo";
                else if (name.Contains("Flux")) id = "LuaSTG Flux";
                if (id == null) return null;
                return (id, name, version);
            }
            catch
            {
                return null;
            }
        }

        private static (string Name, string Version) ScanNativeProduct(byte[] data)
        {
            foreach ((string marker, string _) in NativeMarkers)
            {
                byte[] needle = System.Text.Encoding.UTF8.GetBytes(marker);
                if (IndexOfUtf8(data, needle) >= 0) return (marker, "");
            }
            return ("", "");
        }

        private static int IndexOfUtf8(byte[] data, byte[] needle)
        {
            if (needle.Length == 0 || data.Length < needle.Length) return -1;
            var search = System.Buffers.SearchValues.Create(needle);
            int limit = data.Length - needle.Length;
            int pos = 0;
            while (pos <= limit)
            {
                int rel = data.AsSpan(pos, limit - pos + 1).IndexOfAny(search);
                if (rel < 0) return -1;
                int candidate = pos + rel;
                if (data.AsSpan(candidate, needle.Length).SequenceEqual(needle))
                    return candidate;
                pos = candidate + 1;
            }
            return -1;
        }
    }
}
