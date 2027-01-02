using System;
using System.Linq;
using Packaging.Files;

namespace Packaging.Plugins
{
    /// <summary>CHANGELOG.md of a plugin: a heading for each version, the newest first, and its changes below.</summary>
    public static class ChangeNotes
    {
        public const string FileName = "CHANGELOG.md";
        private const int MostLines = 40;
        private const int LongestLine = 300;

        /// <summary>The lines about the plugin's version. Empty when it has none.</summary>
        public static string[] Read(Plugin plugin)
        {
            string file = FileStore.Combine(plugin.Folder, FileName);
            if (!FileStore.FileExists(file)) { return new string[0]; }
            return FileStore.ReadText(file).Split('\n')
                .SkipWhile(line => !IsHeading(line, plugin.Manifest.Version)).Skip(1)
                .TakeWhile(line => !line.StartsWith("## ", StringComparison.Ordinal))
                .Select(Clean).Where(line => line.Length > 0).Take(MostLines).ToArray();
        }

        /// <summary>Such as "## 1.1.0, 2020-01-02".</summary>
        private static bool IsHeading(string line, string version)
        {
            return line.StartsWith("## ", StringComparison.Ordinal)
                && line.Substring(3).Trim().Split(' ', ',')[0] == version;
        }

        /// <summary>Nobody approved this text yet, and signs such as Escape could change what a console shows.</summary>
        private static string Clean(string line)
        {
            string text = new string(line.Where(letter => !char.IsControl(letter)).ToArray()).Trim();
            return text.Length > LongestLine ? text.Substring(0, LongestLine) + "..." : text;
        }
    }
}
