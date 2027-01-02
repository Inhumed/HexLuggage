using System;
using System.Collections.Generic;
using System.Linq;
using Packaging.Installers;

namespace Packaging.CveLookup
{
    /// <summary>A hole that our version has, or may have.</summary>
    internal sealed class CveFinding
    {
        public CveEntry Entry { get; private set; }
        /// <summary>False when somebody has to read the entry.</summary>
        public bool IsCertain { get; private set; }
        public string FixedIn { get; private set; } = "";
        /// <summary>Who says so.</summary>
        public string Basis { get; private set; } = "";

        /// <summary>Compares one version with everything that the sources say about the linked names.</summary>
        /// <param name="entries">The entries of the list.</param>
        /// <param name="links">The names of the product there.</param>
        /// <param name="version">Our version.</param>
        /// <returns>The worst first.</returns>
        public static IReadOnlyList<CveFinding> Find(IEnumerable<CveEntry> entries, IReadOnlyList<string> links,
            Version version)
        {
            return entries.Where(entry => !entry.IsRejected).Select(entry => Judge(entry, links, version))
                .Where(finding => finding != null).OrderByDescending(finding => finding.IsCertain)
                .ThenByDescending(finding => finding.Entry.IsAttacked)
                .ThenByDescending(finding => finding.Entry.Score ?? 0)
                .ThenByDescending(finding => finding.Entry.Id, StringComparer.Ordinal).ToList();
        }

        private static CveFinding Judge(CveEntry entry, IReadOnlyList<string> links, Version version)
        {
            var sources = new List<string>();
            string fixedIn = "";
            var clear = new HashSet<string>();
            var unclear = new HashSet<string>();
            foreach (CveClaim claim in entry.Claims.Where(claim => links.Contains(claim.Key)))
            {
                bool? isAffected = claim.Judge(version, out string next);
                (isAffected == null ? unclear : clear).Add(claim.Source);
                if (isAffected != true) { continue; }
                sources.Add(claim.Source);
                // When the sources differ, the later version is the safe choice.
                if (next.Length > 0 && (fixedIn.Length == 0 || VersionText.Parse(next) > VersionText.Parse(fixedIn)))
                {
                    fixedIn = next;
                }
            }
            if (sources.Count > 0)
            {
                string[] names = sources.Distinct().Select(source => source == CveClaim.Nvd ? "NVD's data"
                    : "the maker's data").ToArray();
                return new CveFinding
                {
                    Entry = entry, IsCertain = true, FixedIn = fixedIn, Basis = string.Join(" and ", names)
                };
            }
            // One source that clearly leaves our version out counts more than another one that can't be read.
            return unclear.Count > 0 && !clear.Except(unclear).Any() ? new CveFinding { Entry = entry } : null;
        }
    }
}
