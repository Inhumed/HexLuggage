using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.HexHerald
{
    /// <summary>
    /// Every published package beside its version in Intune, from what was read last. It signs in nowhere.
    /// </summary>
    internal static class ResultPage
    {
        private static readonly Dictionary<Verdict, string> Meanings = new Dictionary<Verdict, string>
        {
            [Verdict.Older] = "Intune has an older version than our live one",
            [Verdict.Missing] = "We published it, and no app in Intune belongs to it",
            [Verdict.Similar] = "An app has a similar name. Link it if it is ours",
            [Verdict.Unclear] = "A version is missing in Intune, or is no number",
            [Verdict.Newer] = "Intune has a newer version than our live one",
            [Verdict.Same] = "Intune has our live version"
        };

        public static JObject Show(IReadOnlyList<OurPackage> packages, JArray data)
        {
            IReadOnlyList<IntuneApp> apps = ReadPages.GetLast(data, out string readAt);
            if (apps == null) { return ReadPages.AskToReadFirst(); }
            if (packages.Count == 0)
            {
                return PluginPages.Finish("info", "There is no published package", "It compares what you published.",
                    "Publish a package first.");
            }
            List<Comparison> results = Comparison.Make(packages, apps).OrderBy(result =>
                Verdict.Order.ToList().IndexOf(result.Verdict)).ToList();
            JObject page = PluginPages.Show("Our packages in Intune", "Your live versions, compared with what Intune "
                + "had when you read it last. Nothing refreshes by itself. Choose a number to see only its "
                + "packages.", "", null,
                new[]
                {
                    PluginPages.Row("Read", DateTimeOffset.Parse(readAt, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal).ToLocalTime().ToString("g", CultureInfo.CurrentCulture)),
                    PluginPages.Row("Win32 apps that belong to no package",
                        Matches.GetFree(packages, apps).Count.ToString(CultureInfo.InvariantCulture))
                }, new JObject[0]);
            page.Remove("state");
            page["numbers"] = new JArray(Verdict.Order.Select(verdict => new JObject
            {
                ["title"] = verdict.Text, ["tag"] = verdict.Tag, ["text"] = Meanings[verdict],
                ["value"] = results.Count(result => result.Verdict == verdict).ToString(CultureInfo.InvariantCulture)
            }).Cast<object>().ToArray());
            page["table"] = new JObject
            {
                ["columns"] = new JArray(Column("app", "App"), Column("result", "Result"),
                    Column("ours", "Our version", "version"), Column("there", "In Intune", "version"),
                    Column("assigned", "Assigned"), Column("package", "Package")),
                ["rows"] = new JArray(results.Select(MakeRow).Cast<object>().ToArray())
            };
            return page;
        }

        private static JObject Column(string key, string title, string kind = "text")
        {
            return new JObject { ["key"] = key, ["title"] = title, ["kind"] = kind };
        }

        private static JObject MakeRow(Comparison result)
        {
            // The newest version, which is also the one that decides.
            IntuneApp newest = result.Apps.FirstOrDefault();
            return new JObject
            {
                ["cells"] = new JObject
                {
                    ["app"] = result.Package.App, ["result"] = result.Verdict.Text, ["ours"] = result.Package.Version,
                    ["there"] = newest == null ? "" : newest.Version.Length > 0 ? newest.Version : "Not known",
                    ["assigned"] = newest == null ? "" : newest.IsAssigned == null ? "Not known"
                        : newest.IsAssigned == true ? "Yes" : "No",
                    ["package"] = result.Package.Name
                },
                ["state"] = result.Verdict.State, ["tags"] = new JArray(result.Verdict.Tag),
                ["detail"] = result.Describe()
            };
        }
    }
}
