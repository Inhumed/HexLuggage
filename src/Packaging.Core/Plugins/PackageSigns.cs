using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Installers;

namespace Packaging.Plugins
{
    /// <summary>For a plugin that is a C# program: compares versions that come from different sources.</summary>
    public static class Versions
    {
        /// <summary>More than 0 when the first one is newer. Null when that can't be said.</summary>
        public static int? Compare(string one, string other)
        {
            Version first = VersionText.Parse(one), second = VersionText.Parse(other);
            // A name such as 2024 and a version such as 17.9 are two ways to count, so neither is newer.
            return first == null || second == null || IsYear(first) != IsYear(second) ? (int?)null
                : first.CompareTo(second);
        }

        private static bool IsYear(Version version) => version.Major >= 1990 && version.Major < 2100;
    }

    /// <summary>One known security hole of a published version.</summary>
    public sealed class SecurityHole
    {
        internal SecurityHole(JObject row)
        {
            Cve = (string)row["cve"];
            Severity = (string)row["severity"];
            Score = (double?)row["score"] ?? 0;
            IsAttacked = (bool?)row["attacked"] == true;
            FixedIn = (string)row["fixedIn"] ?? "";
        }

        public string Cve { get; }
        public string Severity { get; }
        public double Score { get; }
        /// <summary>It is known to be used in real attacks.</summary>
        public bool IsAttacked { get; }
        /// <summary>The version that fixes it. Empty when none is known.</summary>
        public string FixedIn { get; }
    }

    /// <summary>
    /// For a plugin that is a C# program: the live version of one package, and what other plugins found out about newer
    /// ones. Nothing known is never "up to date".
    /// </summary>
    public sealed class PackageSigns
    {
        private PackageSigns() { }

        /// <summary>Type/Name, as the tool and other plugins use it.</summary>
        public string Key { get; private set; }
        /// <summary>The live version, as the tool describes it in a question.</summary>
        public JObject Live { get; private set; }
        /// <summary>The live version first, and then the newest. Values that a plugin saved are in them.</summary>
        public IReadOnlyList<JObject> All { get; private set; }
        public string App => (string)Live["app"];
        public string Version => (string)Live["version"];
        /// <summary>The published version, by the name of its folder.</summary>
        public string Id => (string)Live["id"];
        /// <summary>The newest version that winget has, if it is newer than ours. Otherwise empty.</summary>
        public string Newer { get; private set; } = "";
        /// <summary>The same for what is already on a PC.</summary>
        public string NewerOnPcs { get; private set; } = "";
        /// <summary>The worst known holes of our version, and the worst of all is the first.</summary>
        public IReadOnlyList<SecurityHole> Holes { get; private set; }
        /// <summary>How many there are. CVE lookup only supplies the worst ones in full.</summary>
        public int HoleCount { get; private set; }
        /// <summary>The newest version that fixes a hole, if it is newer than ours. Otherwise empty.</summary>
        public string FixedIn { get; private set; } = "";
        /// <summary>On how many PCs the app is, in any version. Null when that isn't known.</summary>
        public int? Pcs { get; private set; }

        /// <param name="packages">The packages in a question.</param>
        /// <param name="data">The numbers of other plugins in a question.</param>
        public static IReadOnlyList<PackageSigns> List(JArray packages, JArray data)
        {
            ILookup<string, JObject> Read(string format) => ListRows(data, format)
                .ToLookup(row => (string)row["package"]);
            ILookup<string, JObject> found = Read(PluginRows.AvailableVersion);
            ILookup<string, JObject> installed = Read(PluginRows.Inventory);
            ILookup<string, JObject> holes = Read(PluginRows.Vulnerability);
            return PluginPackages.ListLive(packages).Select(versions =>
            {
                JObject live = versions[0];
                string key = PluginPackages.GetKey(live);
                var ours = (string)live["version"];
                string PickNewer(IEnumerable<string> candidates) => candidates.Where(version =>
                    Versions.Compare(version, ours) > 0).OrderByDescending(VersionText.Parse).FirstOrDefault() ?? "";
                // An answer about another version says nothing about this one.
                List<JObject> affected = holes[key].Where(row => (string)row["publishedId"] == (string)live["id"]
                    && (string)row["result"] == "Affected").ToList();
                List<SecurityHole> own = affected.Select(row => new SecurityHole(row))
                    .OrderByDescending(hole => hole.IsAttacked).ThenByDescending(hole => hole.Score)
                    .ThenBy(hole => hole.Cve, StringComparer.Ordinal).ToList();
                List<JObject> counts = installed[key].ToList();
                return new PackageSigns
                {
                    Key = key, Live = live, All = versions, Holes = own,
                    HoleCount = affected.Select(row => (int?)row["total"] ?? 0).Concat(new[] { own.Count }).Max(),
                    Newer = PickNewer(found[key].Where(row => (string)row["result"] == "Found")
                        .Select(row => (string)row["version"])),
                    NewerOnPcs = PickNewer(counts.Select(row => (string)row["version"])),
                    FixedIn = PickNewer(own.Select(hole => hole.FixedIn)),
                    // A row without a number is about a few PCs, so a sum would be too low.
                    Pcs = counts.Count == 0 || counts.Any(row => row["installed"] == null) ? (int?)null
                        : counts.Sum(row => (int)row["installed"])
                };
            }).ToList();
        }

        /// <summary>Every row in one of the formats of PluginRows, from all the plugins that supply it.</summary>
        public static IEnumerable<JObject> ListRows(JArray data, string format)
        {
            return data.Where(supply => (string)supply["format"] == format).SelectMany(supply => supply["rows"])
                .Cast<JObject>();
        }
    }
}
