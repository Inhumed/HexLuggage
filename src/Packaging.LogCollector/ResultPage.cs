using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.LogCollector
{
    /// <summary>What fails, on how many PCs, whether it repeats and whether it gets worse.</summary>
    internal static class ResultPage
    {
        private const int MostRows = 1000;
        // The tool takes 2 MB for a page, so only these rows come with lines of a log.
        private const int MostWithLines = 200;
        private const int MostBars = 10;
        private const int MostDays = 14;
        private const int LongWait = 7;
        private const int QuietAfter = 7;
        private const int LongestDetail = 4000;

        public static JObject Show(SharedFolder folder, int days, DateTime now)
        {
            if (folder.LastSeen.Count == 0)
            {
                return PluginPages.Finish("info", "No PC has sent a result yet", "The shared folder is there, but it "
                    + "holds no results.", "Choose Plugins > Get the script for the PCs, and send it out.");
            }
            IReadOnlyList<Failure> all = Failure.Find(folder.Results, now);
            List<Failure> failures = all.Where(failure => !failure.First.IsWaiting).ToList();
            int recent = folder.LastSeen.Values.Count(time => (now - time).TotalDays < QuietAfter);
            string more = all.Count > MostRows ? " Only the " + MostRows + " on most PCs are shown." : "";
            string gap = folder.Unreadable == 0 ? "" : " " + folder.Unreadable + " files could not be read, so the "
                + "numbers are too low. The log names them.";
            JObject page = PluginPages.Show("Package results", "What the packages returned on your PCs in the last "
                + days + " days. A package that never ran on a PC is not in here." + more + gap, "", null, new[]
                {
                    PluginPages.Row("Heard from", folder.LastSeen.Count + " PCs so far. " + (folder.LastSeen.Count
                        - recent) + " of them have been quiet for " + QuietAfter + " days or more"),
                    PluginPages.Row("Runs", folder.Results.Count + " in all, " + folder.Results.Count(result =>
                        result.IsGood) + " of them worked"),
                    PluginPages.Row("Newest result", folder.Results.Count == 0 ? "None in these days"
                        : ShowTime(folder.Results[folder.Results.Count - 1].Time))
                }, new JObject[0]);
            page.Remove("state");
            page["numbers"] = new JArray(
                Number("Failed runs", failures.Sum(failure => failure.Runs.Count), "failed",
                    "Installs, uninstalls and repairs that did not work"),
                Number("PCs that still fail", CountPcs(folder.Results, result => result.IsFailure), "still",
                    "On these, the last run of a package failed"),
                Number("Repeating", failures.Count(failure => failure.Repeating > 0), "repeats",
                    "The same failure on the same PC three times, or on two days"),
                Number("Getting worse", failures.Count(failure => failure.Trend == Failure.Worse), "worse",
                    "A larger share of runs fails than in the 7 days before"),
                Number("New with a version", failures.Count(failure => failure.CameWithVersion), "new",
                    "Earlier versions of the package did not fail like this"),
                Number("Waiting long", all.Count(failure => failure.WaitingDays >= LongWait), "waits",
                    "The app was open, for example, and a PC has tried for " + LongWait + " days or more"));
            if (failures.Count > 0)
            {
                page["charts"] = new JArray(DrawMost(failures),
                    DrawDays(folder.Results, Math.Min(days, MostDays), now));
            }
            page["table"] = new JObject
            {
                ["columns"] = new JArray(Column("package", "Package"), Column("version", "Version", "version"),
                    Column("action", "Action"), Column("code", "Code", "number"), Column("step", "Step"),
                    Column("runs", "Runs", "number"), Column("pcs", "PCs", "number"),
                    Column("still", "Still failing", "number"), Column("repeating", "Repeating", "number"),
                    Column("trend", "Trend"), Column("since", "First seen")),
                ["rows"] = new JArray(all.Take(MostRows).Select((failure, index) => MakeRow(failure,
                    index < MostWithLines)).Cast<object>().ToArray())
            };
            return page;
        }

        /// <summary>PCs where the last run of any package fits.</summary>
        private static int CountPcs(IEnumerable<RunResult> results, Func<RunResult, bool> fits)
        {
            return results.GroupBy(result => result.Pc + "|" + result.Package + "|" + result.Action)
                .Select(group => group.Last()).Where(fits).Select(result => result.Pc).Distinct().Count();
        }

        private static JObject Number(string title, int value, string tag, string text)
        {
            return new JObject
            {
                ["title"] = title, ["value"] = value.ToString(CultureInfo.InvariantCulture), ["tag"] = tag,
                ["text"] = text
            };
        }

        private static JObject Column(string key, string title, string kind = "text")
        {
            return new JObject { ["key"] = key, ["title"] = title, ["kind"] = kind };
        }

        private static JObject DrawMost(IEnumerable<Failure> failures)
        {
            return new JObject
            {
                ["title"] = "On most PCs", ["text"] = "How many PCs had each failure. Choose one to see it below.",
                ["kind"] = PluginChart.Bars,
                ["bars"] = new JArray(failures.Take(MostBars).Select((failure, index) => new JObject
                {
                    ["title"] = Cut(failure.First.PackageAndVersion + ", code "
                        + failure.First.ExitCode, 100),
                    ["value"] = failure.Pcs.Count, ["tag"] = GetTag(failure)
                }).Cast<object>().ToArray())
            };
        }

        private static JObject DrawDays(IReadOnlyList<RunResult> results, int count, DateTime now)
        {
            DateTime today = now.ToLocalTime().Date;
            ILookup<DateTime, RunResult> byDay = results.Where(result => result.IsFailure).ToLookup(result =>
                result.Time.ToLocalTime().Date);
            return new JObject
            {
                ["title"] = "Failed runs for each day", ["text"] = "The last " + count + " days, by day of the month.",
                ["kind"] = PluginChart.Days,
                ["bars"] = new JArray(Enumerable.Range(0, count).Select(index => today.AddDays(index + 1 - count))
                    .Select(day => new JObject
                    {
                        ["title"] = day.Day.ToString(CultureInfo.InvariantCulture), ["value"] = byDay[day].Count()
                    }).Cast<object>().ToArray())
            };
        }

        // A tag holds at most 40 signs, and a key can be longer.
        private static string GetTag(Failure failure) => "only" + (uint)failure.First.Key.GetHashCode();

        private static JObject MakeRow(Failure failure, bool withLines)
        {
            RunResult first = failure.First;
            bool isWaiting = first.IsWaiting;
            var tags = new JArray(GetTag(failure), isWaiting ? "waiting" : "failed");
            if (failure.Still > 0 && !isWaiting) { tags.Add("still"); }
            if (failure.Repeating > 0 && !isWaiting) { tags.Add("repeats"); }
            if (failure.Trend == Failure.Worse && !isWaiting) { tags.Add("worse"); }
            if (failure.CameWithVersion && !isWaiting) { tags.Add("new"); }
            if (failure.WaitingDays >= LongWait) { tags.Add("waits"); }
            string Write(int number) => number.ToString(CultureInfo.InvariantCulture);
            return new JObject
            {
                ["cells"] = new JObject
                {
                    ["package"] = first.Package, ["version"] = first.Version, ["action"] = first.Action,
                    ["code"] = Write(first.ExitCode), ["step"] = first.Step, ["runs"] = Write(failure.Runs.Count),
                    ["pcs"] = Write(failure.Pcs.Count), ["still"] = Write(failure.Still),
                    ["repeating"] = Write(failure.Repeating),
                    ["trend"] = isWaiting ? "Tries again" : failure.Trend, ["since"] = ShowTime(first.Time)
                },
                ["state"] = isWaiting ? failure.WaitingDays >= LongWait ? "warning" : "info"
                    : failure.Still > 0 ? "error" : "warning",
                ["tags"] = tags, ["detail"] = Describe(failure, withLines)
            };
        }

        private static string Describe(Failure failure, bool withLines)
        {
            const int mostPcs = 30;
            RunResult newest = failure.Newest;
            var lines = new List<string>
            {
                newest.ExitCode + ": " + ExitCodes.GetMeaning(newest.ExitCode) + ".",
                "What to do: " + ExitCodes.GetAdvice(newest.ExitCode) + "."
            };
            if (failure.CameWithVersion) { lines.Add("It started with version " + newest.Version + "."); }
            if (failure.WaitingDays > 0) { lines.Add("The longest wait is " + failure.WaitingDays + " days."); }
            string installer = string.Join(", ", new[]
            {
                newest.InstallerError.Length > 0 ? "error " + newest.InstallerError : "",
                newest.InstallerAction.Length > 0 ? "action " + newest.InstallerAction : ""
            }.Where(text => text.Length > 0));
            if (installer.Length > 0) { lines.Add("Windows Installer: " + installer + "."); }
            lines.Add("Windows versions: " + string.Join(", ", failure.Runs.GroupBy(run => run.Windows)
                .OrderByDescending(group => group.Count()).Take(5).Select(group => group.Key + " (" + group.Count()
                    + ")")) + ".");
            lines.Add("PCs: " + string.Join(", ", failure.Pcs.Take(mostPcs)) + (failure.Pcs.Count > mostPcs
                ? " and " + (failure.Pcs.Count - mostPcs) + " more" : "") + ".");
            if (withLines && newest.Lines.Count > 0)
            {
                lines.Add("The last one, " + ShowTime(newest.Time) + ":");
                lines.AddRange(newest.Lines);
            }
            return Cut(string.Join("\n", lines), LongestDetail);
        }

        private static string Cut(string text, int longest)
        {
            return text.Length <= longest ? text : text.Substring(0, longest - 3) + "...";
        }

        private static string ShowTime(DateTime time) => time.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    }
}
