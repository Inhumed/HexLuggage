using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Packaging.Files;

namespace Packaging.Installers
{
    /// <summary>
    /// The setup.ini beside a setup.exe, as Adobe Acrobat uses it. It names the MSI, the patch and the transform.
    /// </summary>
    public sealed class SetupIni
    {
        public string Msi { get; private set; } = "";
        public string[] Patches { get; private set; } = new string[0];
        public string[] Transforms { get; private set; } = new string[0];

        /// <summary>True for a file with this name, in any folder.</summary>
        public static bool IsName(string file)
        {
            return Path.GetFileName(file).Equals("setup.ini", StringComparison.OrdinalIgnoreCase);
        }

        public static SetupIni Read(string path) => Parse(FileStore.ReadText(path));

        public static SetupIni Parse(string text)
        {
            return new SetupIni
            {
                Msi = GetValue(text, "msi"),
                Patches = Split(GetValue(text, "PATCH")),
                Transforms = Split(Regex.Match(GetValue(text, "CmdLine"), @"TRANSFORMS=(?:""([^""]*)""|(\S+))",
                    RegexOptions.IgnoreCase))
            };
        }

        private static string GetValue(string text, string name)
        {
            // The name at the start of a line, an equals sign, then the rest of that line.
            Match match = Regex.Match(text, @"^[ \t]*" + name + @"[ \t]*=[ \t]*([^\r\n]*)",
                RegexOptions.IgnoreCase | RegexOptions.Multiline);
            return match.Success ? match.Groups[1].Value.Trim() : "";
        }

        private static string[] Split(Match match) => Split(match.Groups[1].Value + match.Groups[2].Value);

        private static string[] Split(string list)
        {
            return list.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(name => name.Trim().Trim('"')).Where(name => name.Length > 0).ToArray();
        }
    }
}
