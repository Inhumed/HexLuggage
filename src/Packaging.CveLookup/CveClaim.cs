using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Packaging.CveLookup
{
    /// <summary>What one source says about one product: the versions with the hole, and those without.</summary>
    internal sealed class CveClaim
    {
        public const string Nvd = "NVD";
        public const string Maker = "maker";

        // The tool packages for Windows only.
        private static readonly string[] OtherSystems = { "android", "iphone_os", "ios", "ipados", "ipad_os", "mac_os",
            "macos", "mac_os_x", "linux", "linux_kernel", "chrome_os", "unix" };
        private const string Windows = "windows";

        private readonly List<VersionRange> affected = new List<VersionRange>();
        private readonly List<VersionRange> safe = new List<VersionRange>();
        private bool isRestAffected;

        private CveClaim() { }

        /// <summary>NVD or the maker.</summary>
        public string Source { get; private set; }
        public string Vendor { get; private set; }
        public string Product { get; private set; }

        /// <summary>The name of the product in a link. The sources use different names for one product.</summary>
        public string Key => GetKey(Source, Vendor, Product);

        public static string GetKey(string source, string vendor, string product)
        {
            return (source + ": " + vendor + " / " + product).ToLowerInvariant();
        }

        // ----- NVD's own product data -----

        public static IEnumerable<CveClaim> ReadNvd(JObject cve)
        {
            foreach (JObject configuration in List(cve["configurations"]))
            {
                List<JObject> nodes = List(configuration["nodes"]).ToList();
                if (NeedsOtherSystem(configuration, nodes)) { continue; }
                foreach (JObject match in nodes.SelectMany(node => List(node["cpeMatch"])))
                {
                    string[] parts = Split((string)match["criteria"]);
                    if ((bool?)match["vulnerable"] != true || parts.Length < 11 || parts[2] != "a"
                        || OtherSystems.Contains(parts[10])) { continue; }
                    // Adobe's yearly and continuous Reader have the same name, and differ only here.
                    string edition = new[] { parts[7], parts[9] }.FirstOrDefault(IsSet) ?? "";
                    var claim = new CveClaim
                    {
                        Source = Nvd, Vendor = parts[3], Product = parts[4] + (edition.Length > 0 ? " " + edition : "")
                            + GetOtherProgram(parts[10])
                    };
                    claim.affected.Add(ReadNvdRange(match, parts));
                    yield return claim;
                }
            }
        }

        /// <summary>
        /// A part for another program, such as the plugin "git" for Jenkins, is another product than the app with that
        /// name. So its name says for which one it is.
        /// </summary>
        private static string GetOtherProgram(string system)
        {
            return !IsSet(system) || system.StartsWith(Windows, StringComparison.Ordinal) ? "" : " for " + system;
        }

        private static VersionRange ReadNvdRange(JObject match, string[] parts)
        {
            if (parts[5] != "*")
            {
                // A test version such as 8.0 beta says nothing for certain about 8.0.
                return IsSet(parts[6]) || parts[5] == "-" ? VersionRange.Unclear : VersionRange.Only(parts[5]);
            }
            string start = (string)match["versionStartIncluding"], after = (string)match["versionStartExcluding"];
            string end = (string)match["versionEndIncluding"], before = (string)match["versionEndExcluding"];
            bool hasRange = (start ?? after ?? end ?? before) != null;
            return !hasRange ? VersionRange.Unclear
                : VersionRange.Between(start ?? after, start != null || after == null, before ?? end, before == null);
        }

        /// <summary>True for a hole that is only there on Android, for example.</summary>
        private static bool NeedsOtherSystem(JObject configuration, IEnumerable<JObject> nodes)
        {
            if ((string)configuration["operator"] != "AND") { return false; }
            return nodes.Select(node => List(node["cpeMatch"]).ToList()).Any(matches => matches.Count > 0
                && matches.All(match => (bool?)match["vulnerable"] == false)
                && matches.Select(match => Split((string)match["criteria"])).All(parts => parts[2] == "o"
                    && parts[3] != "microsoft"));
        }

        private static bool IsSet(string part) => part != "*" && part != "-";

        /// <summary>cpe:2.3:a:maker:name\+\+:1.0:... has a \ before each sign that isn't a letter.</summary>
        private static string[] Split(string criteria)
        {
            return Regex.Split(criteria ?? "", @"(?<!\\):").Select(part => Regex.Replace(part, @"\\(.)", "$1"))
                .ToArray();
        }

        // ----- The data of the maker, or of whoever reported the hole -----

        public static IEnumerable<CveClaim> ReadMaker(JObject cve)
        {
            foreach (JObject product in List(cve["affected"]).SelectMany(source => List(source["affectedData"])))
            {
                string[] systems = (product["platforms"] as JArray)?.Select(system =>
                    ((string)system).ToLowerInvariant()).ToArray() ?? new string[0];
                bool isForOthers = systems.Any(system => OtherSystems.Any(system.Replace(' ', '_').Contains))
                    && !systems.Any(system => system.Contains(Windows));
                string name = (string)product["product"] ?? (string)product["packageName"] ?? "n/a";
                if (isForOthers || name == "n/a") { continue; }
                var claim = new CveClaim
                {
                    Source = Maker, Vendor = (string)product["vendor"] ?? "n/a", Product = name,
                    isRestAffected = (string)product["defaultStatus"] == "affected"
                };
                foreach (JObject version in List(product["versions"])) { claim.Add(version); }
                if (claim.affected.Count == 0 && claim.safe.Count == 0) { claim.affected.Add(VersionRange.Unclear); }
                yield return claim;
            }
        }

        private void Add(JObject version)
        {
            string first = (string)version["version"], status = (string)version["status"];
            string before = (string)version["lessThan"], last = (string)version["lessThanOrEqual"];
            // The name of a change in the source code can't be compared. A change inside the range is too rare to read.
            bool isUnclear = (string)version["versionType"] == "git" || version["changes"] != null;
            IReadOnlyList<VersionRange> ranges = isUnclear ? new[] { VersionRange.Unclear }
                : (before ?? last) == null ? VersionRange.ReadText(first)
                : new[] { VersionRange.Between(first, true, before ?? last, before == null) };
            if (status == "affected") { affected.AddRange(ranges); }
            else if (status == "unaffected") { safe.AddRange(ranges); }
            else { affected.Add(VersionRange.Unclear); }
        }

        // ----- The answer for one version -----

        /// <summary>True when the version has the hole, false when not, null when that is not clear.</summary>
        /// <param name="version">Ours.</param>
        /// <param name="fixedIn">The version without the hole, or an empty text.</param>
        public bool? Judge(Version version, out string fixedIn)
        {
            fixedIn = "";
            VersionRange found = affected.FirstOrDefault(range => range.Holds(version) == true);
            if (found != null)
            {
                fixedIn = found.FixedIn;
                return true;
            }
            if (safe.Any(range => range.Holds(version) == true)) { return false; }
            bool? rest = affected.Any(range => range.Holds(version) == null) ? null : (bool?)false;
            if (!isRestAffected) { return rest; }
            // Everything else has the hole. Makers then often name only the first version without it.
            VersionRange next = safe.FirstOrDefault(range => range.StartsAfter(version));
            if (next == null) { return null; }
            fixedIn = next.Start;
            return true;
        }

        private static IEnumerable<JObject> List(JToken list)
        {
            return (list as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>();
        }
    }
}
