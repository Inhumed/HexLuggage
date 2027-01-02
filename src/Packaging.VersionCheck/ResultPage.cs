using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Installers;
using Packaging.Plugins;

namespace Packaging.VersionCheck
{
    /// <summary>
    /// What is known about newer versions of each package, from winget, the list of security holes and the PCs.
    /// It never says "up to date", because winget can be behind.
    /// </summary>
    internal static class ResultPage
    {
        /// <summary>One thing that the page can say. The most urgent is the first.</summary>
        private sealed class Verdict
        {
            public Verdict(string text, string tag, string state)
            {
                Text = text;
                Tag = tag;
                State = state;
            }

            public string Text { get; }
            public string Tag { get; }
            public string State { get; }
        }

        /// <summary>One package, and every sign of a newer version.</summary>
        private sealed class Result
        {
            public Result(OurPackage package) => Package = package;

            public OurPackage Package { get; }
            public Verdict Verdict { get; set; } = Unknown;
            /// <summary>What each source knows, in sentences.</summary>
            public List<string> Signs { get; } = new List<string>();
            public List<string> Versions { get; } = new List<string>();

            public string Newest => PickNewest(Versions) ?? "";
            public string Detail => string.Join("\n", Signs);
        }

        private static readonly Verdict Needed = new Verdict("Update needed", "needed", "error");
        private static readonly Verdict InUse = new Verdict("Newer version exists", "newer", "warning");
        private static readonly Verdict Found = new Verdict("Newer version found", "newer", "warning");
        private static readonly Verdict Behind = new Verdict("winget is behind", "behind", "info");
        private static readonly Verdict None = new Verdict("No newer version known", "none", "success");
        private static readonly Verdict Unknown = new Verdict("Not known", "unknown", "info");
        private static readonly Verdict[] Order = { Needed, InUse, Found, Unknown, Behind, None };

        public static JObject Show(IReadOnlyList<OurPackage> packages, JArray data)
        {
            List<JObject> supplies = data.Cast<JObject>().ToList();
            if (packages.Count == 0)
            {
                return PluginPages.Finish("info", "There is no published package", "It compares what you published.",
                    "Publish a package first.");
            }
            List<Result> rows = packages.Select(package => Judge(package, supplies))
                .OrderBy(row => Array.IndexOf(Order, row.Verdict)).ThenByDescending(row => row.Package.DependsOnUs)
                .ThenBy(row => row.Package.App, StringComparer.CurrentCultureIgnoreCase).ToList();
            JObject Number(string title, string tag, string text) => new JObject
            {
                ["title"] = title, ["tag"] = tag, ["text"] = text,
                ["value"] = rows.Count(row => row.Verdict.Tag == tag).ToString(CultureInfo.InvariantCulture)
            };
            JObject page = PluginPages.Show("Newest versions", "What is known about newer versions of your packages. "
                + "winget can be behind, so \"No newer version known\" is no promise. Nothing refreshes by itself.", "",
                null,
                new[]
                {
                    DescribeAge(supplies, PluginRows.AvailableVersion, "winget", "Plugins > Check for newer versions"),
                    DescribeAge(supplies, PluginRows.Vulnerability, "Known security holes",
                        "the plugin CVE lookup"),
                    DescribeAge(supplies, PluginRows.Inventory, "Versions on your PCs", "the plugin App discovery")
                }, new JObject[0]);
            page.Remove("state");
            page["numbers"] = new JArray(
                Number("Update needed", Needed.Tag, "Our version has a known security hole, and a newer one fixes it"),
                Number("Newer version", InUse.Tag, "winget has a newer version, or a PC already does"),
                Number("Not known", Unknown.Tag, "Not linked, not checked, or the numbers can't be compared"),
                Number("No newer one known", None.Tag, "winget has the same version as we do"),
                Number("winget is behind", Behind.Tag, "We have a newer version than winget"));
            page["table"] = new JObject
            {
                ["columns"] = new JArray(Column("app", "App"), Column("result", "Result"),
                    Column("ours", "Ours", "version"), Column("newest", "Newest known", "version"),
                    Column("updates", "Updates itself"), Column("package", "Package")),
                ["rows"] = new JArray(rows.Select(row => new JObject
                {
                    ["cells"] = new JObject
                    {
                        ["app"] = row.Package.App, ["result"] = row.Verdict.Text,
                        ["ours"] = row.Package.VersionText, ["newest"] = row.Newest,
                        ["updates"] = row.Package.DependsOnUs ? "No" : "Maybe", ["package"] = row.Package.Name
                    },
                    ["state"] = row.Verdict.State, ["tags"] = new JArray(row.Verdict.Tag), ["detail"] = row.Detail
                }).Cast<object>().ToArray())
            };
            return page;
        }

        private static JObject Column(string key, string title, string kind = "text")
        {
            return new JObject { ["key"] = key, ["title"] = title, ["kind"] = kind };
        }

        private static IEnumerable<JObject> GetRows(IEnumerable<JObject> supplies, string format, string package)
        {
            return supplies.Where(supply => (string)supply["format"] == format).SelectMany(supply => supply["rows"])
                .Cast<JObject>().Where(row => (string)row["package"] == package);
        }

        private static JObject DescribeAge(IEnumerable<JObject> supplies, string format, string title, string source)
        {
            List<JObject> found = supplies.Where(supply => (string)supply["format"] == format).ToList();
            string[] times = found.Select(PluginRows.GetTime).OrderBy(time => time).Select(time =>
                time.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)).ToArray();
            // winget can answer from a list that it saved earlier, so the time of the question says nothing about it.
            bool isOpen = format == PluginRows.AvailableVersion
                && found.Any(supply => supply["rows"].All(row => row["sourceTime"] == null));
            return PluginPages.Row(title, times.Length == 0 ? "Not known. It comes from " + source
                : (isOpen ? "Age of the list not known. Asked " : "From ") + string.Join(" and ", times));
        }

        private static string PickNewest(IEnumerable<string> versions)
        {
            return versions.OrderByDescending(VersionText.Parse).FirstOrDefault();
        }

        /// <summary>Collects every sign, and lets the strongest one decide.</summary>
        private static Result Judge(OurPackage package, IReadOnlyCollection<JObject> supplies)
        {
            var result = new Result(package);
            AddWinget(result, GetRows(supplies, PluginRows.AvailableVersion, package.Key).FirstOrDefault());
            AddPcs(result, GetRows(supplies, PluginRows.Inventory, package.Key));
            // An answer about another version says nothing about this one.
            AddHoles(result, GetRows(supplies, PluginRows.Vulnerability, package.Key).Where(row =>
                (string)row["publishedId"] == package.Id && (string)row["result"] == "Affected").ToList());
            if (package.DependsOnUs) { result.Signs.Add("Only a new package updates this app."); }
            if (result.Verdict == Needed || result.Verdict == InUse || result.Verdict == Found)
            {
                string where = package.Address.Length > 0 ? ": " + package.Address : "";
                result.Signs.Add("Look at the maker's page" + where + ". After the download, choose Find newer "
                    + "installers.");
            }
            return result;
        }

        private static bool IsNewer(string version, OurPackage package)
        {
            return Versions.Compare(version, package.VersionText) > 0;
        }

        private static void AddWinget(Result result, JObject row)
        {
            OurPackage package = result.Package;
            var answer = (string)row?["result"];
            if (!package.IsLinked || answer != AvailableVersion.Found)
            {
                result.Signs.Add(package.IsUnlisted ? "Somebody said that winget doesn't have it."
                    : !package.IsLinked ? "It is not linked to winget."
                    : answer == AvailableVersion.NotFound ? "winget doesn't have " + package.WingetId + " any more. "
                        + "Link it again." : "winget was not asked about it yet.");
                return;
            }
            string version = (string)row["version"] ?? "";
            int? order = Versions.Compare(version, package.VersionText);
            result.Signs.Add("winget has " + (version.Length > 0 ? "version " + version : "no version") + " of "
                + row["externalId"] + "." + (order == null ? " It can't be compared with ours." : ""));
            if (order == null) { return; }
            result.Verdict = order > 0 ? Found : order < 0 ? Behind : None;
            result.Versions.Add(version);
        }

        private static void AddPcs(Result result, IEnumerable<JObject> rows)
        {
            string newest = PickNewest(rows.Select(row => (string)row["version"]).Where(version =>
                IsNewer(version, result.Package)));
            if (newest == null) { return; }
            result.Verdict = InUse;
            result.Versions.Add(newest);
            result.Signs.Add("Version " + newest + " is on a PC already.");
        }

        private static void AddHoles(Result result, IReadOnlyList<JObject> holes)
        {
            if (holes.Count == 0) { return; }
            JObject worst = holes[0];
            string start = "Our version has the security hole " + worst["cve"] + " (" + worst["severity"]
                + ((bool)worst["attacked"] ? ", attacked in real life" : "") + ").";
            string newest = PickNewest(holes.Select(row => (string)row["fixedIn"]).Where(version =>
                IsNewer(version, result.Package)));
            if (newest == null)
            {
                result.Signs.Insert(0, start + " No version is known that fixes it.");
                return;
            }
            result.Verdict = Needed;
            result.Versions.Add(newest);
            result.Signs.Insert(0, start + " The list names version " + newest + " as fixed"
                + (holes.Count > 1 ? " for the worst holes" : "") + ".");
        }
    }
}
