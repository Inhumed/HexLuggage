using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.AppDiscovery
{
    /// <summary>Every app with its group, and how its versions compare with ours.</summary>
    internal static class ResultPage
    {
        // What the tool takes in one table.
        private const int MostRows = 5000;
        private const string Open = "Not sorted";
        private const string Worth = "Worth a package";
        private const string Has = "Has a package";
        private const string Ignored = "Ignored";

        public static JObject Show(Inventory inventory, Decisions decisions, int fewest)
        {
            if (inventory.Apps.Count == 0)
            {
                return PluginPages.Finish("info", "There is no list of installed apps yet", "This page needs a report "
                    + "first.", "Choose Plugins > Read a report of installed apps.");
            }
            List<JObject> rows = inventory.Apps.Take(MostRows).Select(app => MakeRow(app, decisions, fewest)).ToList();
            int Count(string tag) => rows.Count(row => row["tags"].Any(own => (string)own == tag));
            JObject Number(string title, string tag, string text) => new JObject
            {
                ["title"] = title, ["value"] = Count(tag).ToString(CultureInfo.InvariantCulture), ["text"] = text,
                ["tag"] = tag
            };
            string more = inventory.Apps.Count > MostRows ? " Only the " + MostRows + " most common apps are shown."
                : "";
            JObject page = PluginPages.Show("Installed apps", "From a report of " + ShowTime(inventory.MadeAt) + ". It "
                + "only shows PCs that were in that report." + more, "", null, new JObject[0], new JObject[0]);
            page.Remove("state");
            page["numbers"] = new JArray(
                Number(Worth, "worth", "Apps that somebody wants to package"),
                Number(Open, "open", "Apps that nobody looked at yet"),
                Number("Older than ours", "older", "Apps with a package, where some PCs have an older version"),
                Number("Newer than ours", "newer", "Apps with a package, where some PCs have a newer version"),
                Number(Has, "has", "Apps that are linked to one of your packages"),
                Number(Ignored, "ignored", "Apps that need no package"));
            page["table"] = new JObject
            {
                ["columns"] = new JArray(Column("app", "App"), Column("publisher", "Publisher"),
                    Column("pcs", "PCs", "number"), Column("group", "Group"),
                    Column("newest", "Newest seen", "version"), Column("ours", "Ours", "version"),
                    Column("older", "Older", "number"), Column("same", "Same", "number"),
                    Column("newer", "Newer", "number")),
                ["rows"] = new JArray(rows.Cast<object>().ToArray())
            };
            return page;
        }

        private static JObject Column(string key, string title, string kind = "text")
        {
            return new JObject { ["key"] = key, ["title"] = title, ["kind"] = kind };
        }

        private static string ShowTime(string time)
        {
            return DateTimeOffset.Parse(time, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal)
                .ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        }

        private static JObject MakeRow(InstalledApp app, Decisions decisions, int fewest)
        {
            const int mostVersions = 30;
            Decision decision = decisions.Find(app);
            OurPackage package = decisions.Packages.FirstOrDefault(ours => ours.Key == decision?.Package);
            bool isFew = app.IsFew || app.Pcs < fewest;
            string group = decision == null ? Open : package != null ? Has
                : decision.IgnoredBecause.Length > 0 ? Ignored : Worth;
            var cells = new JObject
            {
                ["app"] = app.Name, ["publisher"] = app.Publisher, ["group"] = group,
                ["newest"] = app.Versions[0].Version,
                ["pcs"] = isFew ? "Fewer than " + Math.Max(fewest, 2) : app.Pcs.ToString(CultureInfo.InvariantCulture)
            };
            var tags = new JArray(decision == null ? "open" : group.Split(' ')[0].ToLowerInvariant());
            var state = "info";
            if (package != null)
            {
                cells["ours"] = package.VersionText;
                CountVersions(app, package, isFew, cells, tags);
                state = tags.Any(tag => (string)tag != "has") ? "warning" : "success";
            }
            string versions = string.Join("\n", app.Versions.Take(mostVersions).Select(version =>
                (version.Version.Length > 0 ? version.Version : "No version")
                + (isFew ? "" : ": " + version.Pcs + " PCs")));
            string why = decision?.IgnoredBecause.Length > 0 ? "Ignored: " + decision.IgnoredBecause + ".\n"
                : package != null ? "Linked to " + package.Key + ".\n" : "";
            string next = tags.Any(tag => (string)tag == "newer") ? "A newer version than ours is in use. Check the "
                + "maker's page.\n" : group == Worth ? "Choose File > Add to Intake to start a package from its "
                + "installer.\n" : "";
            return new JObject
            {
                ["cells"] = cells, ["state"] = state, ["tags"] = tags, ["detail"] = why + next + versions
            };
        }

        private static void CountVersions(InstalledApp app, OurPackage package, bool isFew, JObject cells, JArray tags)
        {
            int Count(Func<int, bool> fits) => app.Versions.Where(version => version.Number != null
                && package.Version != null && fits(version.Number.CompareTo(package.Version))).Sum(version =>
                    Math.Max(1, version.Pcs));
            var counts = new Dictionary<string, int>
            {
                ["older"] = Count(order => order < 0), ["same"] = Count(order => order == 0),
                ["newer"] = Count(order => order > 0)
            };
            foreach (KeyValuePair<string, int> count in counts)
            {
                // Without a number on either side, nothing is known, and that is not 0.
                if (package.Version == null || app.Versions.All(version => version.Number == null)) { continue; }
                if (count.Value > 0 && count.Key != "same") { tags.Add(count.Key); }
                cells[count.Key] = isFew && count.Value > 0 ? "Few"
                    : count.Value.ToString(CultureInfo.InvariantCulture);
            }
        }
    }
}
