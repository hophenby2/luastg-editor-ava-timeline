using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using LstgHeadless;
using LuaSTGEditorAva.Services;
using LuaSTGEditorSharp;
using LuaSTGEditorSharp.EditorData;
using LuaSTGEditorSharp.EditorData.Commands;
using LuaSTGEditorSharp.EditorData.Commands.Factory;
using LuaSTGEditorSharp.EditorData.Node.Advanced.AdvancedRepeat;
using LuaSTGEditorSharp.EditorData.Node.General;
using LuaSTGEditorSharp.Plugin;
using LuaSTGEditorSharp.Services;

namespace LuaSTGEditorAva
{
    internal static class MacSmokeTest
    {
        public static int Run(string[] args)
        {
            string temp = Path.Combine(Path.GetTempPath(), "lstg-ava-mac-测试 " + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            int checks = 0;
            void Check(bool condition, string description)
            {
                if (!condition) throw new InvalidOperationException(description);
                checks++;
            }
            try
            {
                DocumentSession.EnsureInitialized();
                EditorAppContext.Dialogs = new FailOnError();
                var directories = new List<string> { Path.Combine(AppContext.BaseDirectory, "Templates") };
                directories.AddRange(args.Skip(1));
                foreach (string directory in directories)
                {
                    foreach (string file in Directory.GetFiles(directory)
                        .Where(p => p.EndsWith(".lstges") || p.EndsWith(".lstgproj")))
                    {
                        var session = DocumentSession.OpenAsync(file).GetAwaiter().GetResult();
                        string snapshot = Snapshot(session.Document.TreeNodes[0]);
                        string lua = session.GenerateLua();
                        Check(lua.Length > 0, "No Lua generated: " + file);
                        string saved = Path.Combine(temp, Guid.NewGuid().ToString("N") + Path.GetExtension(file));
                        session.Document.DocPath = saved;
                        Check(session.Save(), "Save failed: " + file);
                        var reopened = DocumentSession.OpenAsync(saved).GetAwaiter().GetResult();
                        Check(Snapshot(reopened.Document.TreeNodes[0]) == snapshot, "Node data changed during round trip: " + file);
                        Check(reopened.GenerateLua() == lua, "Lua changed during round trip: " + file);
                        string exported = saved + ".lua";
                        reopened.SaveCode(exported);
                        Check(File.ReadAllText(exported) == lua, "Lua export differs: " + file);
                    }
                }
                var edit = DocumentSession.NewFromTemplateAsync(
                    Path.Combine(AppContext.BaseDirectory, "Templates", "Empty File.lstges"), "mac-test").GetAwaiter().GetResult();
                var code = new Code(edit.Document, "Print('native macOS')");
                edit.Document.AddAndExecuteCommand(new InsertAsChildCommand(edit.Document.TreeNodes[0], code));
                Check(edit.GenerateLua().Contains("Print('native macOS')"), "Inserted node did not generate Lua.");
                code.Attributes[0].AttrInput_InvokeCommand = "Print('edited')";
                Check(edit.GenerateLua().Contains("Print('edited')"), "Attribute edit did not generate Lua.");
                edit.Document.Undo(); Check(code.CodeContent == "Print('native macOS')", "Attribute undo failed.");
                edit.Document.Undo(); Check(!edit.Document.TreeNodes[0].Children.Contains(code), "Insert undo failed.");
                edit.Document.Redo(); edit.Document.Redo();
                Check(edit.GenerateLua().Contains("Print('edited')"), "Redo failed.");
                CheckRepeatInsertion(Check);
                CheckParameterProbes(Check);
                CheckNodeBan(temp, Check);
                CheckFolderPacking(temp, Check);
                CheckDebugPublication(temp, Check);
                foreach (VersionOption version in VersionPlugins.All)
                {
                    Check(PluginHandler.RegisterPlugin(version.Factory()), "Cannot register plugin: " + version.Id);
                    Check(PluginHandler.Plugin.NodeTypeCache.NodeTypeInfo.Count > 200, "Node catalog incomplete: " + version.Id);
                }
                Check(RelativePathConverter.IsRelativePath("a") == true, "Single-character relative path failed.");
                Check(RelativePathConverter.IsRelativePath("/tmp/a") == false, "macOS absolute path failed.");
                Check(RelativePathConverter.IsRelativePath("C:\\a") == false, "Windows absolute path failed.");
                Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "PresentationFramework"), "WPF loaded.");
                if (OperatingSystem.IsMacOS())
                {
                    Check(WineRunner.DetectBinaryKind(Environment.ProcessPath) == WineRunner.EngineBinaryKind.Native,
                        "Mach-O executable was not recognized as native.");
                    foreach (byte[] header in new[]
                    {
                        new byte[] { 0xCA, 0xFE, 0xBA, 0xBE }, new byte[] { 0xBF, 0xBA, 0xFE, 0xCA },
                        new byte[] { 0xFE, 0xED, 0xFA, 0xCF }, new byte[] { 0xCE, 0xFA, 0xED, 0xFE }
                    })
                    {
                        string binary = Path.Combine(temp, "test-engine"); File.WriteAllBytes(binary, header);
                        Check(WineRunner.DetectBinaryKind(binary) == WineRunner.EngineBinaryKind.Native,
                            "A supported Mach-O header was not recognized.");
                    }
                    Check(!Environment.CurrentDirectory.StartsWith(AppContext.BaseDirectory, StringComparison.Ordinal),
                        "Writable data directory is inside the app bundle.");
                    Check(File.Exists(CustomNodeStore.InitFile), "Default custom nodes were not installed.");
                }
                Console.WriteLine($"PASS: {checks} checks; {RuntimeInformation.OSDescription}; " +
                    $"{RuntimeInformation.ProcessArchitecture}; {PluginHandler.Plugin.NodeTypeCache.NodeTypeInfo.Count} node types.");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error); return 1;
            }
            finally { Directory.Delete(temp, true); }
        }

        private static void CheckParameterProbes(Action<bool,string> check)
        {
            const string source = """
                function test(self)
                  local msg = [=[for end if return]=] -- while for
                  for i=1,3 do
                    do local a,_d_a=1,2 for _=1,4 do
                      self.angle = a
                    --[[ava:step]] a=a+_d_a end end
                    if i==2 then break end
                  end
                  return msg
                end
                """;
            var options = new SpellCaptureOptions(5, 0, -176, 120);
            var code = SpellProbes.Insert(source, options);
            check(code.Contains("__ava_record(4,2,'for','angle'); --[[ava:step]]"),
                "Repeat was sampled after stepping its variables.");
            check(code.Contains("__ava_record(3,1,'for','angle'); break") &&
                  code.Contains("__ava_record(1,0,'local'); return msg"), "Early exit was not sampled.");
            check(code.Count(c => c == '\n') == source.Count(c => c == '\n') &&
                  code.Contains("[=[for end if return]=] -- while for"), "Probe changed Lua line numbers or string content.");
            check(!SpellProbes.Insert(source, options with { SampleParameters = false }).Contains("'local'") &&
                  !SpellProbes.Insert(source, options with { SampleLoopVariables = false }).Contains("'for'"),
                "Parameter capture options are not independent.");
            check(SpellProbes.Insert(source, options with { SampleParameters = false, SampleLoopVariables = false }) == source,
                "Disabled sampling changed project code.");
        }

        private static string Snapshot(TreeNode node)
            => EditorSerializer.SerializeTreeNode(node) + "\n" + string.Concat(node.Children.Select(Snapshot));

        private static void CheckNodeBan(string temp, Action<bool, string> check)
        {
            var session = DocumentSession.NewFromTemplateAsync(
                Path.Combine(AppContext.BaseDirectory, "Templates", "Empty File.lstges"), "ban-test.lstges").GetAwaiter().GetResult();
            var document = session.Document;
            var root = document.TreeNodes[0];
            var first = new Code(document, "Print('BAN_FIRST')");
            var loop = new Repeat(document, "3");
            var body = new Code(document, "Print('BAN_BODY')");
            root.AddChild(first);
            root.AddChild(loop);
            loop.AddChild(body);
            document.PushSavedCommand();
            string original = session.GenerateLua();

            first.IsBanned_InvokeCommand = true;
            check(first.IsBanned && document.IsUnsaved, "Ban did not update node state or mark the document unsaved.");
            check(!session.GenerateLua().Contains("BAN_FIRST") && session.GenerateLua().Contains("BAN_BODY"),
                "Banning one node changed the wrong Lua output.");
            document.Undo();
            check(!first.IsBanned && !document.IsUnsaved && session.GenerateLua() == original, "Ban undo failed.");
            document.Redo();
            check(first.IsBanned && !session.GenerateLua().Contains("BAN_FIRST"), "Ban redo failed.");
            first.IsBanned_InvokeCommand = false;
            check(session.GenerateLua() == original, "Switch Ban did not re-enable the node.");

            loop.IsBanned_InvokeCommand = true;
            check(!session.GenerateLua().Contains("BAN_BODY") && session.GenerateLua().Contains("BAN_FIRST"),
                "Banning a container did not exclude its children.");
            document.DocPath = Path.Combine(temp, "ban-round-trip.lstges");
            check(session.Save(), "Could not save banned node state.");
            var reopened = DocumentSession.OpenAsync(document.DocPath).GetAwaiter().GetResult();
            check(reopened.Document.TreeNodes[0].Children.OfType<Repeat>().Single().IsBanned &&
                !reopened.GenerateLua().Contains("BAN_BODY"), "Saved banned node state was lost on reopening.");
            document.Undo();
            check(!loop.IsBanned && session.GenerateLua() == original, "Container ban undo failed.");
            check(!root.CanLogicallyBeBanned(), "Root incorrectly allows banning.");
        }

        private static void CheckDebugPublication(string temp, Action<bool, string> check)
        {
            var session = DocumentSession.NewFromTemplateAsync(
                Path.Combine(AppContext.BaseDirectory, "Templates", "Spell Card.lstges"), "debug-publish.lstges").GetAwaiter().GetResult();
            var document = session.Document;
            var nodes = BossRushMacDebug.Walk(document.TreeNodes[0]).ToArray();
            var spell = nodes.First(n => PluginHandler.Plugin.MatchBossSCNodeTypes(n.GetType()));
            var stage = nodes.First(n => PluginHandler.Plugin.MatchStageNodeTypes(n.GetType()));
            foreach (var selection in new[] { (spell: (TreeNode)null, stage: (TreeNode)null), (spell, stage: (TreeNode)null), (spell: (TreeNode)null, stage) })
            {
                var plan = BossRushMacDebug.ExportAndPublish(document, selection.spell, selection.stage, false,
                    Path.Combine(temp, "debug-game", "mod"), _ => { });
                check(File.Exists(Path.Combine(plan.PublishedModDirectory, "root.lua")), "Debug did not publish a folder mod.");
                string published = File.ReadAllText(Path.Combine(plan.PublishedModDirectory, "_editor_output.lua"));
                check(!published.Contains("_boss_class_name="), "Selected spell debug replaced the complete published mod.");
                check(!published.Contains("__ava_record") && !published.Contains("ava:step"), "Parameter probes leaked into published mod.");
                check(published.Contains("stage.group.AddStage"), "Published debug mod lost its stage.");
                if (selection.spell != null)
                    check(File.ReadAllText(Path.Combine(plan.OutputDirectory, "_editor_output.lua")).Contains("_boss_class_name="),
                        "Spell selection was lost after publishing the full mod.");
            }
        }

        private static void CheckFolderPacking(string temp, Action<bool, string> check)
        {
            var session = DocumentSession.NewFromTemplateAsync(
                Path.Combine(AppContext.BaseDirectory, "Templates", "Empty File.lstges"), "pack-source.lstges").GetAwaiter().GetResult();
            var document = session.Document;
            string source = Path.Combine(temp, "工程 源码");
            Directory.CreateDirectory(Path.Combine(source, "resources"));
            document.DocPath = Path.Combine(source, "pack-source.lstges");
            var settings = document.TreeNodes[0].Children.OfType<LuaSTGEditorSharp.EditorData.Node.ProjSettings>().First();
            settings.OutputName = "测试模组";
            byte[] resource = { 1, 2, 3, 4 };
            File.WriteAllBytes(Path.Combine(source, "resources", "image.png"), resource);
            document.TreeNodes[0].AddChild(new LuaSTGEditorSharp.EditorData.Node.Graphics.LoadTexture(
                document, "resources/image.png", "test", "true"));
            document.TreeNodes[0].AddChild(new Code(document, "Print('folder mod')"));
            var plan = BossRushMacDebug.Export(document, null, null, false);
            string modRoot = Path.Combine(temp, "game", "mod");
            string output = FolderModPack.Publish(plan, document, modRoot, _ => { });
            check(output == Path.Combine(modRoot, "测试模组"), "Mod folder did not use Output Name.");
            check(File.ReadAllText(Path.Combine(output, "root.lua")) == "Include'THlib.lua'\nInclude'_editor_output.lua'\n",
                "Folder mod launcher entry differs from compiler root code.");
            check(File.ReadAllText(Path.Combine(output, "_editor_output.lua")).Contains("Print('folder mod')"), "Compiled Lua missing.");
            check(File.ReadAllBytes(Path.Combine(output, "image.png")).SequenceEqual(resource), "Mod resource changed during copy.");
            check(!Directory.EnumerateFiles(modRoot, "*.zip", SearchOption.AllDirectories).Any(), "Folder packing generated a zip.");
            string keep = Path.Combine(modRoot, "other-mod", "keep.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(keep)); File.WriteAllText(keep, "keep");
            File.WriteAllText(Path.Combine(output, "stale.txt"), "old");
            FolderModPack.Publish(plan, document, modRoot + Path.DirectorySeparatorChar, _ => { });
            check(!File.Exists(Path.Combine(output, "stale.txt")), "Removed resources remained in rebuilt mod.");
            check(File.ReadAllText(keep) == "keep", "Packing changed an unrelated mod.");
            string backups = Path.Combine(temp, "game", ".ava-mod-backups");
            check(Directory.EnumerateFiles(backups, "stale.txt", SearchOption.AllDirectories).Any(), "Previous mod was not backed up.");
            settings.OutputName = "";
            plan = BossRushMacDebug.Export(document, null, null, false);
            check(Path.GetFileName(FolderModPack.Publish(plan, document, modRoot, _ => { })) == "pack-source", "Blank Output Name fallback failed.");
            plan.SourceDocuments.Add(Path.Combine(modRoot, "pack-source", "source.lstges"));
            bool rejected = false;
            try { FolderModPack.Publish(plan, document, modRoot, _ => { }); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "Packing would replace project source files.");
            document.CompileProcess.projName = "../escape";
            rejected = false;
            try { FolderModPack.Publish(plan, document, modRoot, _ => { }); } catch (InvalidDataException) { rejected = true; }
            check(rejected && !Directory.Exists(Path.Combine(temp, "game", "escape")), "Invalid mod name escaped the output directory.");
        }

        private static void CheckRepeatInsertion(Action<bool, string> check)
        {
            foreach (bool advanced in new[] { false, true })
            foreach (bool nested in new[] { false, true })
            foreach (bool populated in new[] { false, true })
            {
                var session = DocumentSession.NewFromTemplateAsync(
                    Path.Combine(AppContext.BaseDirectory, "Templates", "Empty File.lstges"), "repeat-insertion").GetAwaiter().GetResult();
                var document = session.Document;
                TreeNode parent = nested ? new Repeat(document, "2") : new CodeBlock(document, "scope");
                TreeNode loop = advanced ? new AdvancedRepeat(document, "3") : new Repeat(document, "3");
                document.TreeNodes[0].AddChild(parent);
                parent.AddChild(loop);
                if (advanced) loop.AddChild(new VariableCollection(document));
                var body = new Code(document, "Print('body')");
                if (populated) loop.AddChild(body);
                var originalChildren = loop.Children.ToArray();
                var before = new Code(document, "Print('before')");
                var after = new Code(document, "Print('after')");
                var child = new Code(document, "Print('child')");
                string context = $"advanced={advanced}, nested={nested}, populated={populated}";
                void Insert(TreeNode node, CommandTypeFac mode)
                {
                    var command = SmartInsertHelper.CreateSmartInsert(loop, node, mode);
                    check(command != null && document.AddAndExecuteCommand(command), "Insert failed: " + context);
                }
                Insert(before, new BeforeFac());
                Insert(after, new AfterFac());
                Insert(child, new ChildFac());
                check(parent.Children.SequenceEqual(new[] { before, loop, after }), "Before/After entered Repeat: " + context);
                check(loop.Children.SequenceEqual(originalChildren.Concat(new[] { child })),
                    "Child insertion changed Repeat body: " + context);
                string lua = session.GenerateLua();
                document.Undo(); document.Undo(); document.Undo();
                check(parent.Children.SequenceEqual(new[] { loop }) && loop.Children.SequenceEqual(originalChildren),
                    "Repeat insertion undo failed: " + context);
                document.Redo(); document.Redo(); document.Redo();
                check(session.GenerateLua() == lua && before.Parent == parent && after.Parent == parent && child.Parent == loop,
                    "Repeat insertion redo changed scope: " + context);

                // 只有循环内部允许的节点，不能在 Before / After 失败时偷偷放进去。
                var invalid = new Break(document);
                if (!nested)
                {
                    check(SmartInsertHelper.CreateSmartInsert(loop, invalid, new BeforeFac()) == null &&
                        SmartInsertHelper.CreateSmartInsert(loop, invalid, new AfterFac()) == null,
                        "Invalid sibling insertion fell back into Repeat: " + context);
                }
            }
        }

        private sealed class FailOnError : IDialogService
        {
            public void ShowError(string message, string title = "LuaSTG Editor Ava")
                => throw new InvalidOperationException(title + ": " + message);
        }
    }
}
