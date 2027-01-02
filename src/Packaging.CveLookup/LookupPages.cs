using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.CveLookup
{
    /// <summary>Looks up the live version of each linked package, and supplies the result to other plugins.</summary>
    internal sealed class LookupPages
    {
        // The page Metrics shows the worst one, and how many there are. Chrome can have thousands.
        private const int MostRows = 5;

        private readonly CveLibrary library;
        private readonly Action<string> log;

        public LookupPages(CveLibrary library, Action<string> log)
        {
            this.library = library;
            this.log = log;
        }

        public JObject Answer(JArray all, JObject state, Action<string> progress)
        {
            IReadOnlyList<LinkedPackage> packages = LinkedPackage.List(all);
            List<LinkedPackage> linked = packages.Where(package => package.IsLinked).ToList();
            if (linked.Count == 0)
            {
                return PluginPages.Finish("info", "No package is linked to the CVE list yet", "The list has its own names "
                    + "for products, so somebody has to say once which one is meant.",
                    "Choose Plugins > Link packages to the CVE list.");
            }
            return state == null ? Review(packages, linked) : LookUp(packages, linked, progress);
        }

        private static JObject Review(IReadOnlyCollection<LinkedPackage> packages, IReadOnlyList<LinkedPackage> linked)
        {
            string[] words = GetWords(linked);
            int unlisted = packages.Count(package => package.IsUnlisted);
            return PluginPages.Show("Look up known security holes", "The words below are sent to a public list of the US "
                + "government. Your versions are compared on this PC and are not sent. The list can still see your "
                + "company's internet address. It allows one question every six seconds, so this can take "
                + Math.Max(1, (int)Math.Ceiling(words.Length * 8 / 60.0)) + " minutes or more.",
                "_Look up " + Count(linked.Count),
                new JObject { ["go"] = true },
                new[]
                {
                    PluginPages.Row("Sent to services.nvd.nist.gov", string.Join(", ", words)),
                    PluginPages.Row("Sent to www.cisa.gov", "Nothing. It gives the list of holes that are attacked"),
                    PluginPages.Row("Not linked", Count(packages.Count - linked.Count - unlisted)),
                    PluginPages.Row("On no public list", Count(unlisted))
                }, new JObject[0]);
        }

        private static string Count(int packages) => packages + (packages == 1 ? " package" : " packages");

        private static string[] GetWords(IEnumerable<LinkedPackage> linked)
        {
            return linked.Select(package => package.Words).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        private JObject LookUp(IReadOnlyList<LinkedPackage> packages, IReadOnlyList<LinkedPackage> linked,
            Action<string> progress)
        {
            var problems = new List<string>();
            HashSet<string> attacked = GetAttacked(problems, progress);
            var rows = new JArray();
            var failed = new List<string>();
            int affected = 0, unclear = 0, attackedCount = 0, unreachable = 0;
            for (int number = 0; number < linked.Count; number++)
            {
                LinkedPackage package = linked[number];
                IReadOnlyList<CveFinding> found;
                string start = (number + 1) + " of " + linked.Count + ": ";
                try { found = Check(package, line => progress(start + line)); }
                catch (Exception error) when (error is IOException || error is InvalidDataException)
                {
                    log("Error: " + package.App + ": " + error);
                    failed.Add(package.App);
                    problems.Add(error.Message);
                    // Without internet, each question would only wait for nothing.
                    if (error is IOException) { unreachable++; }
                    if (unreachable == 3 && unreachable == number + 1)
                    {
                        failed = linked.Select(item => item.App).ToList();
                        break;
                    }
                    continue;
                }
                if (found == null)
                {
                    unclear++;
                    rows.Add(MakeRow(package, "Check by hand"));
                    continue;
                }
                List<CveFinding> certain = found.Where(finding => finding.IsCertain).ToList();
                if (certain.Count > 0) { affected++; }
                else if (found.Count > 0) { unclear++; }
                if (certain.Any(finding => IsAttacked(finding, attacked))) { attackedCount++; }
                foreach (JObject row in MakeRows(package, found, attacked)) { rows.Add(row); }
            }
            string why = string.Join(" ", problems.Distinct());
            if (failed.Count == linked.Count)
            {
                return PluginPages.Finish("error", "Nothing could be looked up", why + " The numbers of the last time stay, "
                    + "with their age.", "Check the internet connection, and whether your company lets this PC reach "
                    + "services.nvd.nist.gov. Then start again.");
            }
            foreach (LinkedPackage package in packages.Where(package => !package.IsLinked))
            {
                rows.Add(MakeRow(package, "Not linked"));
            }
            string text = "Looked up: " + (linked.Count - failed.Count) + " of " + linked.Count + " packages. With "
                + "known holes: " + affected + ", and " + attackedCount + " of them with one that is attacked in real "
                + "life. To check by hand: " + unclear + ".";
            if (failed.Count > 0) { text += " Not looked up: " + string.Join(", ", failed.Take(10)) + "."; }
            bool isGood = problems.Count == 0;
            JObject done = PluginPages.Finish(isGood ? "success" : "warning", isGood ? "The lookup is done"
                : "Part of the lookup was not done", (text + " " + why).Trim(), "Choose Plugins > Metrics to see them."
                + (failed.Count > 0 ? " Start the lookup again later for the rest. What was found is kept for 12 hours."
                    : ""));
            if (!isGood) { done["partly"] = true; }
            done["data"] = new JObject { ["format"] = "vulnerability", ["place"] = "NVD", ["rows"] = rows };
            return done;
        }

        /// <summary>CISA's own list is a little newer than NVD's copy of it. Without it, the copy has to do.</summary>
        private HashSet<string> GetAttacked(ICollection<string> problems, Action<string> progress)
        {
            progress("Getting the list of holes that are attacked");
            try { return library.ListAttacked(); }
            catch (IOException error)
            {
                log("Warning: " + error);
                problems.Add("CISA's list of attacked holes could not be read, so the newest ones may not be marked. "
                    + error.Message);
                return new HashSet<string>();
            }
        }

        /// <summary>Null when our version can't be compared with others, such as "2020 spring".</summary>
        private IReadOnlyList<CveFinding> Check(LinkedPackage package, Action<string> progress)
        {
            IReadOnlyList<CveEntry> entries = library.Get(package.Words, progress);
            Version version = VersionRange.ReadVersion(package.Version);
            // The link was made because there were entries. None at all means that the list changed.
            if (!entries.Any(entry => entry.Claims.Any(claim => package.Names.Contains(claim.Key))))
            {
                throw new InvalidDataException("The list doesn't have the linked names of " + package.App + " any "
                    + "more. Link it again.");
            }
            if (version == null)
            {
                log("Warning: " + package.App + " " + package.Version + " can't be compared with other versions");
                return null;
            }
            IReadOnlyList<CveFinding> found = CveFinding.Find(entries, package.Names, version);
            log(package.App + " " + package.Version + ": " + found.Count(finding => finding.IsCertain) + " affected, "
                + found.Count(finding => !finding.IsCertain) + " to check by hand");
            return found;
        }

        private static bool IsAttacked(CveFinding finding, ICollection<string> attacked)
        {
            return finding.Entry.IsAttacked || attacked.Contains(finding.Entry.Id);
        }

        private static IEnumerable<JObject> MakeRows(LinkedPackage package, IReadOnlyList<CveFinding> found,
            ICollection<string> attacked)
        {
            if (found.Count == 0) { return new[] { MakeRow(package, "None found") }; }
            List<CveFinding> certain = found.Where(finding => finding.IsCertain)
                .OrderByDescending(finding => IsAttacked(finding, attacked)).ToList();
            if (certain.Count == 0)
            {
                JObject unclear = MakeRow(package, "Check by hand");
                unclear["cve"] = found[0].Entry.Id;
                unclear["total"] = found.Count;
                return new[] { unclear };
            }
            return certain.Take(MostRows).Select(finding =>
            {
                JObject row = MakeRow(package, "Affected");
                row["cve"] = finding.Entry.Id;
                row["severity"] = finding.Entry.Severity;
                if (finding.Entry.Score != null) { row["score"] = finding.Entry.Score; }
                row["attacked"] = IsAttacked(finding, attacked);
                if (finding.FixedIn.Length > 0) { row["fixedIn"] = finding.FixedIn; }
                row["basis"] = finding.Basis;
                row["total"] = certain.Count;
                return row;
            });
        }

        private static JObject MakeRow(LinkedPackage package, string result)
        {
            return new JObject
            {
                ["package"] = package.Key, ["version"] = package.Version, ["publishedId"] = package.Id,
                ["result"] = result
            };
        }
    }
}
