using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Packages;

namespace Packaging.Plugins
{
    /// <summary>
    /// Numbers that one plugin supplies for others, in one of five formats. A format has no place for the name of a PC or
    /// a person, and a row with an entry that isn't in the format is refused.
    /// </summary>
    public sealed class PluginRows
    {
        /// <summary>What a system such as Intune has of each package, and on how many PCs.</summary>
        public const string Deployment = "deployment";
        /// <summary>Known security holes of each package.</summary>
        public const string Vulnerability = "vulnerability";

        /// <summary>The apps that are installed on the PCs, also those that we have no package for.</summary>
        public const string Inventory = "inventory";

        /// <summary>The newest version of each package that a public list such as winget knows.</summary>
        public const string AvailableVersion = "availableVersion";

        /// <summary>How often each package ended with which code, for each day.</summary>
        public const string RunResult = "runResult";

        internal const int MostRows = 10000;
        private const string Affected = "Affected";

        private static readonly string[] Counts = { "installed", "failed", "pending", "notInstalled" };
        private static readonly string[] Results = { Affected, "Check by hand", "None found", "Not linked" };
        private static readonly string[] Severities = { "Critical", "High", "Medium", "Low", "None", "Unknown" };

        private PluginRows() { }

        /// <summary>The names of the formats, as Plugin.json uses them.</summary>
        public static IReadOnlyList<string> Formats { get; } = new[]
        {
            Deployment, Vulnerability, Inventory, AvailableVersion, RunResult
        };

        public string Format { get; private set; }
        /// <summary>The system that the numbers are about, such as Intune.</summary>
        public string Place { get; private set; }
        internal JArray Rows { get; private set; }

        /// <summary>Every package that the rows name, as Type/Name.</summary>
        internal IEnumerable<string> Packages => Rows.Select(row => (string)row["package"]).Where(name =>
            name.Length > 0).Distinct();

        /// <summary>
        /// How old the numbers of one plugin are: the time of its source when it gave one, or else when it asked.
        /// </summary>
        /// <param name="supply">One entry of the data in a question to a plugin.</param>
        public static DateTimeOffset GetTime(JObject supply)
        {
            DateTimeOffset Parse(string time) => DateTimeOffset.Parse(time, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal);
            DateTimeOffset[] times = supply["rows"].Select(row => (string)row["sourceTime"])
                .Where(time => !string.IsNullOrEmpty(time)).Select(Parse).ToArray();
            return times.Length > 0 ? times.Min() : Parse((string)supply["takenAt"]);
        }

        internal static PluginRows Read(JObject data, string place)
        {
            string here = "The data in " + place;
            PluginJson json = PluginJson.Read(data, here, "format", "place", "rows");
            string format = json.GetText("format", 40, isRequired: true);
            if (!Formats.Contains(format))
            {
                throw PluginJson.Refuse(here + " has the unknown format " + format);
            }
            IReadOnlyList<JObject> rows = json.GetObjects("rows", row => ReadRow(row, format, here));
            if (rows.Count > MostRows) { throw PluginJson.Refuse(here + " has more than " + MostRows + " rows"); }
            return new PluginRows
            {
                Format = format, Place = json.GetText("place", 40, isRequired: true),
                Rows = new JArray(rows.Cast<object>().ToArray())
            };
        }

        private static JObject ReadRow(JObject data, string format, string place)
        {
            // Some languages write an empty entry for what isn't known. It stays not known, and never becomes 0.
            foreach (JProperty empty in data.Properties().Where(entry => entry.Value.Type == JTokenType.Null).ToList())
            {
                empty.Remove();
            }
            string here = "A row of " + place.Substring(0, 1).ToLowerInvariant() + place.Substring(1);
            return format == Deployment ? ReadDeployment(data, here) : format == Inventory ? ReadInventory(data, here)
                : format == AvailableVersion ? ReadAvailableVersion(data, here)
                : format == RunResult ? ReadRunResult(data, here) : ReadVulnerability(data, here);
        }

        private static JObject ReadDeployment(JObject data, string place)
        {
            string[] known = { "package", "externalId", "externalName", "version", "assigned", "sourceTime" };
            PluginJson json = PluginJson.Read(data, place, known.Concat(Counts).ToArray());
            CheckPackage(json, place, canBeEmpty: true);
            json.GetText("externalId", 200, isRequired: true);
            json.GetText("externalName", 300, isRequired: true);
            json.GetText("version", 100);
            json.GetFlag("assigned");
            foreach (string count in Counts) { json.GetCount(count); }
            CheckTime(json, place);
            return data;
        }

        private static JObject ReadVulnerability(JObject data, string place)
        {
            PluginJson json = PluginJson.Read(data, place, "package", "version", "publishedId", "result", "cve",
                "severity", "score", "attacked", "fixedIn", "basis", "total");
            CheckPackage(json, place, canBeEmpty: false);
            json.GetText("version", 100, isRequired: true);
            json.GetText("publishedId", 200, isRequired: true);
            json.GetText("result", 40, isRequired: true);
            string result = json.GetChoice("result", Results);
            string cve = json.GetText("cve", 40, isRequired: result == Affected);
            if (cve.Length > 0 && !Regex.IsMatch(cve, @"^CVE-\d{4}-\d{4,}$"))
            {
                throw PluginJson.Refuse(place + ": cve must look like CVE-2020-1234. It is " + cve);
            }
            json.GetText("severity", 40, isRequired: result == Affected);
            json.GetChoice("severity", Severities);
            json.GetFlag("attacked");
            if (result == Affected && json["attacked"] == null) { throw PluginJson.Refuse(place + " needs attacked"); }
            json.GetText("fixedIn", 100);
            json.GetText("basis", 100, isRequired: result == Affected);
            json.GetCount("total");
            JToken score = json["score"];
            bool isNumber = score == null || score.Type == JTokenType.Integer || score.Type == JTokenType.Float;
            if (!isNumber || score != null && ((double)score < 0 || (double)score > 10))
            {
                throw PluginJson.Refuse(place + ": score must be a number from 0 to 10");
            }
            return data;
        }

        private static JObject ReadInventory(JObject data, string place)
        {
            PluginJson json = PluginJson.Read(data, place, "package", "name", "publisher", "version", "installed",
                "isFew", "sourceTime");
            CheckPackage(json, place, canBeEmpty: true);
            json.GetText("name", 300, isRequired: true);
            json.GetText("publisher", 200);
            json.GetText("version", 100);
            json.GetCount("installed");
            // A rare app can point to one person, so the number itself stays out.
            if (json.GetFlag("isFew") && json["installed"] != null)
            {
                throw PluginJson.Refuse(place + " can't have both isFew and installed");
            }
            CheckTime(json, place);
            return data;
        }

        private static JObject ReadAvailableVersion(JObject data, string place)
        {
            PluginJson json = PluginJson.Read(data, place, "package", "result", "externalId", "version", "sourceTime");
            CheckPackage(json, place, canBeEmpty: false);
            json.GetText("result", 40, isRequired: true);
            json.GetChoice("result", "Found", "Not found", "Not linked");
            json.GetText("externalId", 200);
            json.GetText("version", 100);
            CheckTime(json, place);
            return data;
        }

        private static JObject ReadRunResult(JObject data, string place)
        {
            PluginJson json = PluginJson.Read(data, place, "package", "name", "version", "action", "exitCode", "step",
                "day", "runs", "pcs", "repeating", "isFailure");
            CheckPackage(json, place, canBeEmpty: true);
            json.GetText("name", 200, isRequired: true);
            json.GetText("version", 100);
            json.GetText("action", 40, isRequired: true);
            json.GetText("step", 300);
            if (json["exitCode"]?.Type != JTokenType.Integer) { throw PluginJson.Refuse(place + " needs exitCode"); }
            if (json["isFailure"] == null) { throw PluginJson.Refuse(place + " needs isFailure"); }
            json.GetFlag("isFailure");
            string day = json.GetText("day", 10, isRequired: true);
            if (!DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                throw PluginJson.Refuse(place + ": day must look like 2020-01-02. It is " + day);
            }
            if (json["runs"] == null) { throw PluginJson.Refuse(place + " needs runs"); }
            foreach (string count in new[] { "runs", "pcs", "repeating" }) { json.GetCount(count); }
            return data;
        }

        private static void CheckPackage(PluginJson json, string place, bool canBeEmpty)
        {
            string package = json.GetText("package", 250, isRequired: !canBeEmpty);
            if (json["package"] == null) { throw PluginJson.Refuse(place + " needs package, which may be empty"); }
            if (package.Length > 0 && package.Split('/').Count(part => part.Length > 0) != 2)
            {
                throw PluginJson.Refuse(place + ": package must look like Applications/Maker.Name. It is " + package);
            }
        }

        private static void CheckTime(PluginJson json, string place)
        {
            string time = json.GetText("sourceTime", 40);
            if (time.Length > 0 && !DateTimeOffset.TryParse(time, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out _))
            {
                throw PluginJson.Refuse(place + ": sourceTime must look like 2020-01-02T03:04:05Z");
            }
        }
    }
}
