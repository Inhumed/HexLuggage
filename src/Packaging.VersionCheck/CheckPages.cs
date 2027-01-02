using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.VersionCheck
{
    /// <summary>Asks winget for the newest version of each linked package, and supplies the answers.</summary>
    internal sealed class CheckPages
    {
        public const string Place = "winget";

        /// <summary>Microsoft makes a new list several times a day, and winget gets it before it answers.</summary>
        private static readonly TimeSpan OldList = TimeSpan.FromDays(1);

        private readonly WingetSource source;
        private readonly Action<string> log;

        public CheckPages(WingetSource source, Action<string> log)
        {
            this.source = source;
            this.log = log;
        }

        public JObject Answer(IReadOnlyList<OurPackage> packages, JObject state, Action<string> progress)
        {
            List<OurPackage> linked = packages.Where(package => package.IsLinked).ToList();
            if (linked.Count == 0)
            {
                return PluginPages.Finish("info", "No package is linked to winget yet", "winget has its own name for "
                    + "each app, so somebody has to say once which one is meant.",
                    "Choose Plugins > Link packages to winget.");
            }
            return state == null ? Review(packages, linked) : Check(packages, linked, progress);
        }

        private static string[] GetIds(IEnumerable<OurPackage> linked)
        {
            return linked.Select(package => package.WingetId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        private static string Count(int packages) => packages + (packages == 1 ? " package" : " packages");

        private static JObject Review(IReadOnlyCollection<OurPackage> packages, IReadOnlyCollection<OurPackage> linked)
        {
            int unlisted = packages.Count(package => package.IsUnlisted);
            return PluginPages.Show("Check for newer versions", "winget is Microsoft's public list of apps. It is "
                + "asked for the names below, and nothing else. Your versions are compared on this PC and are not "
                + "sent. The list can still see your company's internet address. Nothing is downloaded or installed.",
                "_Check " + Count(linked.Count), new JObject { ["go"] = true },
                new[]
                {
                    PluginPages.Row("Asked for", string.Join(", ", GetIds(linked))),
                    PluginPages.Row("Not linked", Count(packages.Count - linked.Count - unlisted)),
                    PluginPages.Row("Not in winget", Count(unlisted))
                }, new JObject[0]);
        }

        private JObject Check(IReadOnlyList<OurPackage> packages, IReadOnlyCollection<OurPackage> linked,
            Action<string> progress)
        {
            string[] ids = GetIds(linked);
            IReadOnlyList<WingetAnswer> answers = source.GetVersions(ids, progress);
            var rows = new JArray();
            var failed = new List<string>();
            var problems = new List<string>();
            var gone = new List<string>();
            int newer = 0;
            foreach (OurPackage package in packages)
            {
                if (!package.IsLinked)
                {
                    rows.Add(MakeRow(package, AvailableVersion.NotLinked));
                    continue;
                }
                WingetAnswer answer = answers[Array.FindIndex(ids, id =>
                    id.Equals(package.WingetId, StringComparison.OrdinalIgnoreCase))];
                if (answer.Problem.Length > 0)
                {
                    failed.Add(package.App);
                    problems.Add(package.WingetId + ": " + answer.Problem);
                    continue;
                }
                WingetApp app = answer.Apps.FirstOrDefault(found =>
                    found.Id.Equals(package.WingetId, StringComparison.OrdinalIgnoreCase));
                if (app == null) { gone.Add(package.App); }
                JObject row = MakeRow(package, app == null ? AvailableVersion.NotFound : AvailableVersion.Found);
                row["externalId"] = package.WingetId;
                if (!string.IsNullOrWhiteSpace(app?.Version)) { row["version"] = app.Version; }
                rows.Add(row);
                if (Versions.Compare(app?.Version, package.VersionText) > 0) { newer++; }
                log(package.App + ": ours " + package.VersionText + ", winget " + (app?.Version ?? "doesn't have it"));
            }
            // Without its list, winget says the same for every app. Once is enough then.
            string[] reasons = answers.Select(answer => answer.Problem).Distinct().ToArray();
            if (failed.Count == linked.Count && reasons.Length == 1) { log("Error: " + reasons[0]); }
            else { problems.ForEach(problem => log("Error: " + problem)); }
            if (source.ListTime != null)
            {
                string time = source.ListTime.Value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ",
                    CultureInfo.InvariantCulture);
                foreach (JToken row in rows) { row["sourceTime"] = time; }
            }
            log("winget's list is from " + (source.ListTime?.ToString("u", CultureInfo.InvariantCulture)
                ?? "a time that is not known"));
            return failed.Count == linked.Count
                ? PluginPages.Finish("error", "winget gave no answer", answers[0].Problem + " The numbers of the last "
                    + "time stay, with their age.", "Check the internet connection, and that winget works in Terminal: "
                    + "winget search notepad. If the App Installer in the Microsoft Store has an update, get that "
                    + "too. Then start again.")
                : Finish(rows, linked.Count, newer, failed, gone);
        }

        /// <summary>Why the answers may be old. Empty when nothing speaks for that.</summary>
        private string DescribeOldList()
        {
            if (!source.HasNetwork)
            {
                return "This PC has no network, so winget answered from the list that it saved earlier. ";
            }
            if (source.ListTime == null)
            {
                return "winget may have answered from a list that it saved earlier, and how old that is can't be told. ";
            }
            return DateTimeOffset.UtcNow - source.ListTime.Value > OldList
                ? "winget did not get a newer list, so there may be newer versions. " : "";
        }

        private JObject Finish(JArray rows, int linked, int newer, IReadOnlyCollection<string> failed,
            IReadOnlyCollection<string> gone)
        {
            string old = DescribeOldList();
            string listTime = source.ListTime == null ? "" : "winget's list is from "
                + source.ListTime.Value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) + ". ";
            string text = old + listTime + "Checked: " + (linked - failed.Count) + " of " + linked + " packages. winget has a newer "
                + "version for: " + newer + ".";
            if (gone.Count > 0)
            {
                text += " Not in the list any more: " + string.Join(", ", gone.Take(10)) + ". Link them again.";
            }
            if (failed.Count > 0) { text += " Not checked: " + string.Join(", ", failed.Take(10)) + "."; }
            bool isComplete = failed.Count == 0;
            JObject done = PluginPages.Finish(isComplete && gone.Count == 0 && old.Length == 0 ? "success" : "warning", isComplete
                ? old.Length > 0 ? "The check is done, with an old list" : "The check is done" : "Part of the check was not done", text, "Choose Plugins > Newest versions to "
                + "see them." + (isComplete ? "" : " The log says why some have no answer. Start the check again for "
                + "them."));
            if (!isComplete) { done["partly"] = true; }
            done["data"] = new JObject
            {
                ["format"] = PluginRows.AvailableVersion, ["place"] = Place, ["rows"] = rows
            };
            return done;
        }

        private static JObject MakeRow(OurPackage package, string result)
        {
            return new JObject { ["package"] = package.Key, ["result"] = result };
        }
    }
}
