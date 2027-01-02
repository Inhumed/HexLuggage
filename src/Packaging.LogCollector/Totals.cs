using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.LogCollector
{
    /// <summary>Numbers for other plugins, such as Metrics. They hold no name of a PC.</summary>
    internal static class Totals
    {
        private const int MostRows = 10000;

        public static JObject Supply(SharedFolder folder, JArray packages)
        {
            if (folder.Results.Count == 0)
            {
                return PluginPages.Finish("info", "There are no results to count", "No PC sent a result in these days.",
                    "Choose Plugins > Package results to see which PCs report.");
            }
            ILookup<string, string> keys = packages.Select(package => new
            {
                Name = (string)package["name"], Key = PluginPackages.GetKey(package)
            }).Distinct().ToLookup(package => package.Name, package => package.Key,
                StringComparer.OrdinalIgnoreCase);
            List<JObject> rows = folder.Results.GroupBy(result => new
            {
                result.Key, Day = result.Time.ToLocalTime().Date
            }).OrderByDescending(group => group.Key.Day).Take(MostRows).Select(group => MakeRow(group.ToList(),
                group.Key.Day, keys)).ToList();
            int pcs = folder.Results.Select(result => result.Pc).Distinct().Count();
            bool isCut = folder.Results.Count > rows.Sum(row => (int)row["runs"]);
            string gap = (folder.Unreadable > 0 ? " " + folder.Unreadable + " files could not be read. The log names "
                + "them." : "") + (isCut ? " Only the newest days fit." : "");
            JObject done = PluginPages.Finish(gap.Length > 0 ? "warning" : "success", "The results are counted",
                folder.Results.Count + " runs on " + pcs + " PCs. Other plugins get only the numbers, and no name of a "
                + "PC." + gap, "Choose Plugins > Metrics to see them with the other numbers.");
            if (gap.Length > 0) { done["partly"] = true; }
            done["data"] = new JObject
            {
                ["format"] = PluginRows.RunResult, ["place"] = "Package results",
                ["rows"] = new JArray(rows.Cast<object>().ToArray())
            };
            return done;
        }

        private static JObject MakeRow(IReadOnlyList<RunResult> runs, DateTime day, ILookup<string, string> keys)
        {
            RunResult first = runs[0];
            string[] own = keys[first.Package].ToArray();
            return new JObject
            {
                // With two packages of that name, nobody can tell which one it was.
                ["package"] = own.Length == 1 ? own[0] : "", ["name"] = first.Package, ["version"] = first.Version,
                ["action"] = first.Action, ["exitCode"] = first.ExitCode, ["step"] = first.Step,
                ["day"] = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["runs"] = runs.Count,
                ["pcs"] = runs.Select(run => run.Pc).Distinct().Count(),
                ["repeating"] = runs.GroupBy(run => run.Pc).Count(pc => pc.Count() > 1),
                ["isFailure"] = first.IsFailure
            };
        }
    }
}
