using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace LuaSTGEditorAva.Services;

// 只改写采样副本。按 Lua 块边界插入探针，不引入新行，不重复计算循环或参数表达式。
internal static class SpellProbes
{
    private sealed class Block(string kind, int line, int depth)
    {
        public string Kind = kind;
        public int Line = line, Depth = depth;
        public bool HasLocal, Terminal, RepeatScope;
        public int Step = -1;
        public bool Loop => Kind is "for" or "while" or "repeat";
        public HashSet<string> SelfFields = new(StringComparer.Ordinal);
    }

    // 跳过引号、长字符串和两种注释。保留原文偏移，兼容节点内手写的多行 Lua。
    private static readonly Regex Tokens = new(
        """(?:--)?\[(=*)\[[\s\S]*?\]\1\]|--[^\r\n]*|"(?:\\[\s\S]|[^"\\])*"|'(?:\\[\s\S]|[^'\\])*'|[\p{L}_][\p{L}\p{N}_]*|\S""",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(3));

    public static string Insert(string code, SpellCaptureOptions options)
    {
        var output = new StringBuilder(code.Length);
        var blocks = new Stack<Block>();
        int line = 1, previous = 0, copied = 0;
        string prior = "", beforePrior = "";
        void Probe(Block block, int at)
        {
            if (block.Terminal || block.RepeatScope) return;
            bool loop = block.Loop;
            if (loop && !options.SampleLoopVariables) return;
            if (!loop && (!options.SampleParameters || (block.Depth > 0 && !options.SampleLoopVariables)
                || (!block.HasLocal && block.Kind != "function"))) return;
            if (block.Step >= 0) at = block.Step;
            if (at < copied) return;
            output.Append(code, copied, at - copied);
            output.Append(" __ava_record(").Append(block.Line).Append(',').Append(block.Depth)
                .Append(",'").Append(loop ? block.Kind : "local").Append('\'');
            if (loop && block.SelfFields.Count > 0)
                output.Append(",'").AppendJoin(' ', block.SelfFields).Append('\'');
            output.Append("); ");
            copied = at;
        }

        foreach (Match match in Tokens.Matches(code))
        {
            line += code.AsSpan(previous, match.Index - previous).Count('\n');
            previous = match.Index;
            string word = match.Value;
            if (word == "--[[ava:step]]" && blocks.TryPeek(out var repeat) && repeat.Kind == "for")
            {
                repeat.Step = match.Index;
                continue;
            }
            if (word.StartsWith("--", StringComparison.Ordinal)) continue;
            int depth = blocks.TryPeek(out var current) ? current.Depth : 0;
            if (depth > 0 && beforePrior == "self" && prior == "." && (char.IsLetter(word[0]) || word[0] == '_'))
            {
                foreach (Block outer in blocks)
                {
                    if (outer.Kind == "function") break;
                    if (outer.Loop) outer.SelfFields.Add(word);
                }
            }
            beforePrior = prior;
            prior = word;
            switch (word)
            {
                case "function":
                    blocks.Push(new Block(word, line, 0));
                    break;
                case "for": case "while":
                    blocks.Push(new Block("pending-" + word, line, depth));
                    break;
                case "do":
                    if (current?.Kind.StartsWith("pending-", StringComparison.Ordinal) == true)
                    {
                        current.Kind = current.Kind[8..];
                        current.Depth++;
                    }
                    else blocks.Push(new Block(word, line, depth));
                    break;
                case "repeat":
                    blocks.Push(new Block(word, line, depth + 1));
                    break;
                case "if":
                    blocks.Push(new Block(word, line, depth));
                    break;
                case "local":
                    if (current != null) current.HasLocal = true;
                    break;
                case "return": case "break":
                    // Lua 的 return 和 break 必须是当前块的最后一条语句。
                    if (current != null)
                    {
                        // if ... then break end 也完成了最内层循环的本轮。
                        if (!current.Loop && depth > 0)
                        {
                            foreach (Block outer in blocks)
                            {
                                if (!outer.Loop) continue;
                                Probe(outer, match.Index);
                                if (word == "break") break;
                            }
                        }
                        else Probe(current, match.Index);
                        current.Terminal = true;
                    }
                    break;
                case "else": case "elseif":
                    if (current?.Kind == "if")
                    {
                        Probe(current, match.Index);
                        current.Line = line;
                        current.HasLocal = current.Terminal = false;
                    }
                    break;
                case "end": case "until":
                    if (blocks.TryPop(out var finished))
                    {
                        if (finished.Step >= 0 && blocks.TryPeek(out var wrapper) && wrapper.Kind == "do")
                            wrapper.RepeatScope = true;
                        Probe(finished, match.Index);
                    }
                    break;
            }
        }
        return output.Append(code, copied, code.Length - copied).ToString();
    }
}
