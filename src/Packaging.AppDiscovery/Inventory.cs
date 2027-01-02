using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.AppDiscovery
{
    /// <summary>The installed apps, from the report or from what this plugin supplied the last time.</summary>
    internal sealed class Inventory
    {
        public const string PluginId = "Packager.AppDiscovery";
        public const string Place = "Report";
        private const string Format = "inventory";
        // The tool takes 2 MB for an answer, and 10,000 rows.
        private const int MostRows = 8000;
        private const int MostLetters = 1500000;

        private Inventory() { }

        /// <summary>The most common first.</summary>
        public IReadOnlyList<InstalledApp> Apps { get; private set; }
        /// <summary>When the report was made. Empty when nobody read one yet.</summary>
        public string MadeAt { get; private set; } = "";
        /// <summary>Apps that didn't fit in the answer, the rarest ones.</summary>
        public int LeftOut { get; private set; }

        /// <summary>What this plugin supplied. Without any, there are no apps and no time.</summary>
        public static Inventory Read(JObject question)
        {
            JToken own = question["data"].FirstOrDefault(entry => (string)entry["supplier"] == PluginId
                && (string)entry["place"] == Place);
            if (own == null) { return new Inventory { Apps = new InstalledApp[0] }; }
            var rows = (JArray)own["rows"];
            return new Inventory
            {
                MadeAt = (string)rows.FirstOrDefault()?["sourceTime"] ?? (string)own["takenAt"],
                Apps = Sort(rows.GroupBy(row => InstalledApp.GetKey((string)row["name"], GetText(row, "publisher")))
                    .Select(group => new InstalledApp((string)group.First()["name"],
                        GetText(group.First(), "publisher"), group.Select(row =>
                            new InstalledVersion(GetText(row, "version"), (int?)row["installed"] ?? 0)),
                        group.Any(row => (bool?)row["isFew"] == true))))
            };
        }

        private static string GetText(JToken row, string name) => (string)row[name] ?? "";

        private static IReadOnlyList<InstalledApp> Sort(IEnumerable<InstalledApp> apps)
        {
            return apps.OrderByDescending(app => app.Pcs)
                .ThenBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Counts the rows of a report.</summary>
        /// <param name="rows">Name, publisher, version and number of PCs. Without a number, a row is one PC.</param>
        /// <param name="countsRows">True when each row is one PC.</param>
        /// <param name="madeAt">The time of the report.</param>
        /// <param name="skipped">How many rows had no name or no usable number.</param>
        public static Inventory Count(IEnumerable<string[]> rows, bool countsRows, DateTime madeAt, out int skipped)
        {
            skipped = 0;
            var found = new Dictionary<string, Dictionary<string, int>>();
            var names = new Dictionary<string, string[]>();
            foreach (string[] row in rows)
            {
                string name = Clean(row[0], 300), publisher = Clean(row[1], 200), version = Clean(row[2], 100);
                int pcs = 1;
                if (name.Length == 0 || !countsRows && !TryReadNumber(row[3], out pcs))
                {
                    skipped++;
                    continue;
                }
                string key = InstalledApp.GetKey(name, publisher);
                if (!found.TryGetValue(key, out Dictionary<string, int> versions))
                {
                    found[key] = versions = new Dictionary<string, int>();
                    names[key] = new[] { name, publisher };
                }
                versions.TryGetValue(version, out int before);
                versions[version] = (int)Math.Min(int.MaxValue, (long)before + pcs);
            }
            return new Inventory
            {
                MadeAt = madeAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                Apps = Sort(found.Select(pair => new InstalledApp(names[pair.Key][0], names[pair.Key][1],
                    pair.Value.Select(version => new InstalledVersion(version.Key, version.Value)), false)))
            };
        }

        /// <summary>Report programs write 1,234 or 1.234 or 1 234 for one number.</summary>
        private static bool TryReadNumber(string text, out int number)
        {
            number = 0;
            return Regex.IsMatch(text.Trim(), @"^(\d+|\d{1,3}([,.\u00a0\u202f ']\d{3})+)$")
                && int.TryParse(Regex.Replace(text, @"\D", ""), out number) && number > 0;
        }

        private static string Clean(string text, int longest)
        {
            string line = Regex.Replace(text, @"[\s\p{Cc}]+", " ").Trim();
            return line.Length <= longest ? line : line.Substring(0, longest);
        }

        /// <summary>
        /// The rows for the tool. An app on few PCs gets one row without the number, because a rare app can point to
        /// one person.
        /// </summary>
        public JObject Describe(Decisions decisions, int fewest)
        {
            var rows = new JArray();
            int letters = 0;
            LeftOut = 0;
            foreach (InstalledApp app in Apps)
            {
                bool isFew = app.IsFew || app.Pcs < fewest;
                string package = decisions.Find(app)?.Package ?? "";
                List<JObject> own = (isFew ? app.Versions.Take(1) : app.Versions).Select(version =>
                    MakeRow(app, version, package, isFew)).ToList();
                letters += own.Sum(row => row.ToString(Newtonsoft.Json.Formatting.None).Length);
                if (LeftOut > 0 || rows.Count + own.Count > MostRows || letters > MostLetters)
                {
                    LeftOut++;
                    continue;
                }
                foreach (JObject row in own) { rows.Add(row); }
            }
            return new JObject { ["format"] = Format, ["place"] = Place, ["rows"] = rows };
        }

        private JObject MakeRow(InstalledApp app, InstalledVersion version, string package, bool isFew)
        {
            var row = new JObject { ["package"] = package, ["name"] = app.Name };
            if (app.Publisher.Length > 0) { row["publisher"] = app.Publisher; }
            if (version.Version.Length > 0) { row["version"] = version.Version; }
            if (isFew) { row["isFew"] = true; }
            else { row["installed"] = version.Pcs; }
            row["sourceTime"] = MadeAt;
            return row;
        }
    }
}
