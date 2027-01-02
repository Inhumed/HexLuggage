using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Packaging.CveLookup
{
    /// <summary>One known security hole, with what each source says about its products.</summary>
    internal sealed class CveEntry
    {
        // What the plugin needs of an entry. The rest, such as long descriptions, is not kept.
        private static readonly string[] Needed = { "id", "vulnStatus", "cisaExploitAdd", "metrics", "configurations",
            "affected" };
        private static readonly string[] Severities = { "Critical", "High", "Medium", "Low", "None" };

        private CveEntry() { }

        public string Id { get; private set; }
        /// <summary>Critical, High, Medium, Low, None, or Unknown when nobody rated it.</summary>
        public string Severity { get; private set; } = "Unknown";
        /// <summary>0 to 10. Null when nobody rated it.</summary>
        public double? Score { get; private set; }
        /// <summary>On CISA's list of holes that are attacked in real life, as far as NVD knows.</summary>
        public bool IsAttacked { get; private set; }
        /// <summary>Somebody withdrew it.</summary>
        public bool IsRejected { get; private set; }
        public IReadOnlyList<CveClaim> Claims { get; private set; }

        /// <summary>Makes an entry of NVD small enough to keep.</summary>
        public static JObject Shorten(JObject cve)
        {
            return new JObject(cve.Properties().Where(entry => Needed.Contains(entry.Name)));
        }

        /// <exception cref="FormatException">It isn't an entry.</exception>
        public static CveEntry Read(JObject cve)
        {
            string id = (string)cve["id"] ?? "";
            if (!id.StartsWith("CVE-", StringComparison.Ordinal)) { throw new FormatException("It has no number."); }
            var entry = new CveEntry
            {
                Id = id, IsAttacked = cve["cisaExploitAdd"] != null,
                IsRejected = (string)cve["vulnStatus"] == "Rejected",
                Claims = CveClaim.ReadNvd(cve).Concat(CveClaim.ReadMaker(cve)).ToList()
            };
            entry.ReadRating(cve["metrics"] as JObject);
            return entry;
        }

        /// <summary>Takes the newest way of rating, and NVD's own rating before that of others.</summary>
        private void ReadRating(JObject metrics)
        {
            JObject rating = new[] { "cvssMetricV40", "cvssMetricV31", "cvssMetricV30", "cvssMetricV2" }
                .Select(name => metrics?[name] as JArray).Where(list => list != null && list.Count > 0)
                .Select(list => list.OfType<JObject>().OrderBy(item => (string)item["type"] == "Primary" ? 0 : 1)
                    .First()).FirstOrDefault();
            if (rating == null) { return; }
            Score = (double?)rating["cvssData"]?["baseScore"];
            string severity = (string)rating["cvssData"]?["baseSeverity"] ?? (string)rating["baseSeverity"] ?? "";
            severity = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(severity.ToLowerInvariant());
            if (Severities.Contains(severity)) { Severity = severity; }
        }
    }
}
