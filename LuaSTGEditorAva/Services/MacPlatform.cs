using System;
using System.IO;

namespace LuaSTGEditorAva.Services
{
    /// <summary>Keep writable editor data outside the signed application bundle.</summary>
    public static class MacPlatform
    {
        public static string BuildIdentifier { get; } = ReadBuildIdentifier();

        private static string ReadBuildIdentifier()
        {
            try
            {
                string path = Path.Combine(AppContext.BaseDirectory, "macos-build.txt");
                return OperatingSystem.IsMacOS() && File.Exists(path) ? File.ReadAllText(path).Trim() : "";
            }
            catch { return ""; }
        }

        public static void Initialize()
        {
            if (!OperatingSystem.IsMacOS())
            {
                Environment.CurrentDirectory = AppContext.BaseDirectory;
                return;
            }

            string dataDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "LuaSTG Editor Ava");
            Directory.CreateDirectory(dataDirectory);
            string defaults = Path.Combine(AppContext.BaseDirectory, "CustomNodes");
            if (Directory.Exists(defaults))
            {
                foreach (string source in Directory.EnumerateFiles(defaults, "*", SearchOption.AllDirectories))
                {
                    string destination = Path.Combine(dataDirectory, "CustomNodes", Path.GetRelativePath(defaults, source));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    if (!File.Exists(destination)) File.Copy(source, destination);
                }
            }
            // The legacy custom-node runtime resolves scripts relative to the working directory.
            Environment.CurrentDirectory = dataDirectory;
        }
    }
}
