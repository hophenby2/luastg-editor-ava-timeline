using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LstgHeadless;
using LuaSTGEditorSharp.EditorData;
using LuaSTGEditorSharp.Services;

namespace LuaSTGEditorAva.Services
{
    public static class FolderModPack
    {
        public static string Publish(BossRushMacDebug.Plan plan, DocumentData document, string modDirectory, Action<string> log)
        {
            string name = document.CompileProcess.projName?.Trim();
            if (string.IsNullOrWhiteSpace(name) || name == "." || name == ".." || name.Equals("launcher", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                || name.Any(c => char.IsControl(c) || "/\\:*?\"<>|".Contains(c)))
                throw new InvalidDataException("工程 Output Name 必须是有效的 mod 文件夹名称，不能包含路径或 .zip 后缀。");
            if (string.IsNullOrWhiteSpace(modDirectory)) throw new InvalidDataException("请先设置文件夹 mod 输出目录。");
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modDirectory));
            string target = Path.Combine(root, name);
            foreach (string source in plan.SourceDocuments)
                if (Path.GetFullPath(source).StartsWith(target + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("工程源文件位于待替换的 mod 文件夹内，请先将工程移到输出目录之外：" + source);

            Directory.CreateDirectory(root);
            string parent = Directory.GetParent(root)?.FullName ?? throw new InvalidDataException("mod 输出目录不能是文件系统根目录。");
            string staging = Path.Combine(parent, ".ava-mod-staging", Guid.NewGuid().ToString("N"));
            string backup = null;
            try
            {
                Directory.CreateDirectory(staging);
                foreach (string file in Directory.EnumerateFiles(plan.OutputDirectory, "*", SearchOption.AllDirectories))
                {
                    string destination = Path.Combine(staging, Path.GetRelativePath(plan.OutputDirectory, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    File.Copy(file, destination);
                }
                // AEX 启动器通过顶层 root.lua 识别文件夹 mod。
                File.WriteAllText(Path.Combine(staging, "root.lua"), document.CompileProcess.rootCode + "\n", new UTF8Encoding(false));
                if (Directory.Exists(target))
                {
                    backup = Path.Combine(parent, ".ava-mod-backups", name + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")
                        + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    Directory.CreateDirectory(Path.GetDirectoryName(backup));
                    Directory.Move(target, backup);
                }
                try { Directory.Move(staging, target); }
                catch
                {
                    if (backup != null && !Directory.Exists(target)) Directory.Move(backup, target);
                    throw;
                }
                if (backup != null) log("旧 mod 已备份：" + backup);
                log("mod 文件夹已打包：" + target);
                return target;
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
        }

        public static async Task<int> RunAsync(string[] args)
        {
            try
            {
                EditorAppContext.Dialogs = new FailOnError();
                var session = await DocumentSession.OpenAsync(args[1]);
                var plan = BossRushMacDebug.ExportAndPublish(session.Document, null, null, false,
                    args.Length > 2 ? args[2] : LinuxSettings.Instance.FolderModOutputDirectory, Console.WriteLine, prepareDebug: false);
                Console.WriteLine("MOD_PACK_OUTPUT=" + plan.PublishedModDirectory);
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }

        private sealed class FailOnError : IDialogService
        {
            public void ShowError(string message, string title = "LuaSTG Editor Ava") => throw new InvalidDataException(message);
        }
    }
}
