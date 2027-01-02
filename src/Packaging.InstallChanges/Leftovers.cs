using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Packaging.InstallChanges
{
    /// <summary>
    /// What an extra cleaning step may remove after the uninstall. Only what surely belongs to this app alone: on a
    /// real PC, other apps of the same maker can be in a folder that was new in the sandbox.
    /// </summary>
    internal sealed class Leftovers
    {
        // The places of apps, and how a script names them on any PC.
        private static readonly Dictionary<string, string> roots = new Dictionary<string, string>
        {
            [@"\Program Files\"] = "ProgramFiles", [@"\Program Files (x86)\"] = "ProgramFiles(x86)",
            [@"\ProgramData\"] = "ProgramData"
        };
        private static readonly string[] keyRoots = { @"HKLM\SOFTWARE\WOW6432Node\", @"HKLM\SOFTWARE\" };
        private static readonly string[] shared = { "Common Files", "Classes", "Policies", "Windows", "Package Cache" };
        private static readonly string[] usual =
        {
            "app", "apps", "application", "applications", "software", "program", "the", "for", "and", "inc", "llc",
            "ltd", "gmbh", "corporation", "company", "version", "edition", "setup", "installer", "microsoft", "windows",
            "common", "files", "data", "update", "updater", "x64", "x86", "bit", "user", "machine"
        };

        private Leftovers() { }

        /// <summary>A variable of Windows and a path below it, such as ProgramData and Sample\App.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Folders { get; private set; }
        /// <summary>Keys under HKLM.</summary>
        public IReadOnlyList<string> Keys { get; private set; }
        public IReadOnlyList<string> Services { get; private set; }
        public IReadOnlyList<string> Tasks { get; private set; }
        public bool IsEmpty => Folders.Count + Keys.Count + Services.Count + Tasks.Count == 0;

        public static Leftovers List(ChangeReport report, IReadOnlyList<Finding> findings, string packageName)
        {
            HashSet<string> words = GetOwnWords(InstalledEntry.List(report), packageName);
            List<Change> left = report.Changes.Where(change => change.IsLeft && change.How == Change.New
                && change.IsFolder).ToList();
            var fresh = new HashSet<string>(left.Select(change => change.Path), StringComparer.OrdinalIgnoreCase);
            var folders = new List<KeyValuePair<string, string>>();
            foreach (string path in left.Where(change => !change.IsRegistry).Select(change => change.Path))
            {
                // After the drive, such as C:
                string place = path.Length > 2 ? path.Substring(2) : "";
                string root = roots.Keys.FirstOrDefault(one => place.StartsWith(one,
                    StringComparison.OrdinalIgnoreCase));
                if (root == null) { continue; }
                string own = FindOwn(place.Substring(root.Length), words);
                // The folder itself has to be new. Otherwise somebody else made it.
                if (own.Length > 0 && fresh.Contains(path.Substring(0, 2 + root.Length) + own))
                {
                    folders.Add(new KeyValuePair<string, string>(roots[root], own));
                }
            }
            var keys = new List<string>();
            foreach (string path in left.Where(change => change.IsRegistry).Select(change => change.Path))
            {
                string root = keyRoots.FirstOrDefault(one => path.StartsWith(one,
                    StringComparison.OrdinalIgnoreCase));
                string own = root == null ? "" : FindOwn(path.Substring(root.Length), words);
                if (own.Length > 0 && fresh.Contains(root + own)) { keys.Add((root + own).Substring(5)); }
            }
            string[] ListNames(string kind) => findings.Where(one => one.Kind == kind && one.IsLeft
                && one.How == Change.New && HasOwnWord(one.Name, words)).Select(one => one.Name).ToArray();
            return new Leftovers
            {
                Folders = folders.Distinct().ToList(),
                Keys = keys.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Services = ListNames(Finding.Service), Tasks = ListNames(Finding.Task)
            };
        }

        /// <summary>The path down to the first name that has a word of the app. Empty without one.</summary>
        private static string FindOwn(string path, HashSet<string> words)
        {
            string[] names = path.Split('\\');
            if (names.Any(name => shared.Contains(name, StringComparer.OrdinalIgnoreCase))) { return ""; }
            int at = Array.FindIndex(names, name => HasOwnWord(name, words));
            return at < 0 ? "" : string.Join(@"\", names.Take(at + 1));
        }

        private static bool HasOwnWord(string name, HashSet<string> words) => GetWords(name).Any(words.Contains);

        /// <summary>Words of the app's name that are not its maker's.</summary>
        private static HashSet<string> GetOwnWords(IReadOnlyList<InstalledEntry> apps, string packageName)
        {
            // The package is named Maker.App.
            int dot = packageName.IndexOf('.');
            IEnumerable<string> own = apps.Select(app => app.Name)
                .Concat(new[] { packageName.Substring(dot + 1) }).SelectMany(GetWords);
            IEnumerable<string> makers = apps.Select(app => app.Publisher)
                .Concat(new[] { dot > 0 ? packageName.Substring(0, dot) : "" }).SelectMany(GetWords);
            return new HashSet<string>(own.Except(makers, StringComparer.OrdinalIgnoreCase)
                .Except(usual, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        }

        private static IEnumerable<string> GetWords(string text)
        {
            // Words of letters, also in SampleApp. Two letters can mean anything.
            return Regex.Matches(text, @"\p{Lu}?\p{Ll}+|\p{Lu}+").Cast<Match>().Select(match => match.Value)
                .Concat(Regex.Matches(text, @"\p{L}+").Cast<Match>().Select(match => match.Value))
                .Where(word => word.Length > 2);
        }
    }
}
