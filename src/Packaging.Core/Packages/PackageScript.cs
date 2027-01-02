using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Files;

namespace Packaging.Packages
{
    /// <summary>
    /// One of the packager's own scripts as a line of text, which is how a packager enters it. For example:
    /// Before install &lt;folder&gt;\Stop-Sample.ps1, or After install, uninstall &lt;folder&gt;\Clear-Sample.ps1.
    /// </summary>
    public sealed class PackageScript
    {
        /// <summary>The folder in the package that holds the scripts.</summary>
        internal const string FolderName = "Scripts";

        private const string Action = "(?:install|uninstall|repair)";
        private const string Shape = "^(before|after)\\s+(" + Action + "(?:\\s*,\\s*" + Action + ")*)\\s+(.+)$";

        private PackageScript() { }

        /// <summary>Before or After the install, uninstall or repair itself.</summary>
        internal string When { get; private set; }
        internal IReadOnlyList<string> Actions { get; private set; }
        /// <summary>Where the script is now. Only a file name when the script itself is not there.</summary>
        internal string Path { get; private set; }
        internal string FileName => Path.Split('\\', '/').Last();

        /// <summary>Says how to fix the first wrong line, or returns an empty text.</summary>
        /// <param name="lines">The scripts, one on each line.</param>
        /// <param name="actions">What the package can do.</param>
        public static string GetProblem(IEnumerable<string> lines, IEnumerable<string> actions)
        {
            var places = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in lines)
            {
                PackageScript script = Read(line);
                string problem = script == null ? "Use Before or After, then install, uninstall or both, and then the "
                    + "script, such as Before install <folder>\\Stop-Sample.ps1." : script.GetProblem(actions);
                if (problem.Length > 0) { return line + ": " + problem; }
                // The package keeps all of them in one folder.
                bool isTaken = places.TryGetValue(script.FileName, out string other)
                    && !other.Equals(script.Path, StringComparison.OrdinalIgnoreCase);
                if (isTaken) { return line + ": Another script has the same file name. Rename one of them."; }
                places[script.FileName] = script.Path;
            }
            return "";
        }

        /// <summary>The line for a script, without a check.</summary>
        public static string Write(string when, IEnumerable<string> actions, string path)
        {
            return when + " " + string.Join(", ", actions.Select(action => action.ToLowerInvariant())) + " " + path;
        }

        internal static IReadOnlyList<PackageScript> Parse(IReadOnlyList<string> lines, IEnumerable<string> actions)
        {
            string problem = GetProblem(lines, actions);
            if (problem.Length > 0) { throw new PackageException("Script " + problem); }
            return lines.Select(Read).ToList();
        }

        /// <summary>The line that gives this step again.</summary>
        /// <param name="step">The step from Package.json.</param>
        /// <param name="folder">The package's folder, or null when there are only choices.</param>
        internal static string Write(JToken step, string folder)
        {
            string[] known = { "kind", "when", "actions", "timeoutMinutes", "file" };
            if (!step.Children<JProperty>().All(property => known.Contains(property.Name)))
            {
                throw new PackageException("This package has a script step that only Package.json can hold: "
                    + step.ToString(Newtonsoft.Json.Formatting.None));
            }
            var file = (string)step["file"];
            string path = folder == null ? file : FileStore.Combine(FileStore.Combine(folder, FolderName), file);
            return Write((string)step["when"], step["actions"].Values<string>(), path);
        }

        /// <summary>
        /// Lists the lines that no other line replaces. A line replaces another one when its script has the same name.
        /// </summary>
        public static IReadOnlyList<string> FindNotReplaced(IEnumerable<string> lines, IEnumerable<string> others)
        {
            var names = new HashSet<string>(others.Select(line => Read(line)?.FileName ?? ""),
                StringComparer.OrdinalIgnoreCase);
            return lines.Where(line => !names.Contains(Read(line)?.FileName ?? line)).ToList();
        }

        /// <summary>Lists the lines whose script is not there, such as after an import.</summary>
        internal static IReadOnlyList<string> FindMissing(IEnumerable<string> lines)
        {
            return lines.Where(line => !IsThere(Read(line)?.Path ?? "")).ToList();
        }

        /// <summary>The same for two lines that run the same script at the same moment, wherever it is.</summary>
        internal static string GetIdentity(string line)
        {
            PackageScript script = Read(line);
            if (script == null) { return line; }
            return Write(script.When, script.Actions, script.FileName)
                + (IsThere(script.Path) ? " " + FileStore.GetHash(script.Path) : "");
        }

        /// <summary>The line with only the script's file name. A line that can't be read stays as it is.</summary>
        internal static string RemoveFolder(string line)
        {
            PackageScript script = Read(line);
            return script == null ? line : Write(script.When, script.Actions, script.FileName);
        }

        internal static IReadOnlyList<string> ListFiles(IEnumerable<string> lines)
        {
            return lines.Select(line => Read(line)?.FileName).Where(name => name != null)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The same lines with their scripts in another folder.</summary>
        /// <param name="folder">That folder.</param>
        /// <param name="lines">The lines.</param>
        /// <param name="canRepair">False leaves out the repair, and a script that is only for that.</param>
        internal static IReadOnlyList<string> MoveTo(string folder, IEnumerable<string> lines, bool canRepair)
        {
            var moved = new List<string>();
            foreach (PackageScript script in lines.Select(Read))
            {
                string[] actions = script.Actions.Where(action => canRepair || action != "Repair").ToArray();
                if (actions.Length == 0) { continue; }
                moved.Add(Write(script.When, actions, FileStore.Combine(folder, script.FileName)));
            }
            return moved;
        }

        private string GetProblem(IEnumerable<string> actions)
        {
            string action = Actions.FirstOrDefault(name => !actions.Contains(name));
            if (action != null) { return "This package can't " + action.ToLowerInvariant() + " the app."; }
            if (!Path.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
            {
                return "Only PowerShell scripts (.ps1) can be used. Such a script can start another program.";
            }
            return IsThere(Path) ? "" : "There is no such file. Enter its full path.";
        }

        private static bool IsThere(string path)
        {
            return path.IndexOfAny(System.IO.Path.GetInvalidPathChars()) < 0 && System.IO.Path.IsPathRooted(path)
                && FileStore.FileExists(path);
        }

        internal static PackageScript Read(string line)
        {
            Match match = Regex.Match(line.Trim(), Shape, RegexOptions.IgnoreCase);
            if (!match.Success) { return null; }
            return new PackageScript
            {
                When = Capitalize(match.Groups[1].Value),
                Actions = match.Groups[2].Value.Split(',').Select(name => Capitalize(name.Trim())).Distinct().ToList(),
                Path = match.Groups[3].Value.Trim().Trim('"')
            };
        }

        private static string Capitalize(string word)
        {
            return char.ToUpperInvariant(word[0]) + word.Substring(1).ToLowerInvariant();
        }
    }
}
