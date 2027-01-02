using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.Notifications
{
    /// <summary>The kinds of news. The names are in the memory of what was sent, so they never change.</summary>
    internal enum NewsKind { Holes, Newer, Published, Failures }

    /// <summary>One line of the message.</summary>
    internal sealed class NewsItem
    {
        private NewsItem(NewsKind kind, string text, params string[] keys)
        {
            Kind = kind;
            Text = text;
            Keys = keys.Select(key => kind + "|" + key).ToList();
        }

        public NewsKind Kind { get; }
        public string Text { get; }
        /// <summary>What it is about. It is news again when one of them was never sent.</summary>
        public IReadOnlyList<string> Keys { get; }

        public static IEnumerable<NewsItem> ListHoles(IEnumerable<PackageSigns> packages)
        {
            return packages.Where(package => package.Holes.Count > 0)
                .OrderByDescending(package => package.Holes[0].IsAttacked)
                .ThenByDescending(package => package.Holes[0].Score).Select(package =>
                {
                    SecurityHole worst = package.Holes[0];
                    int all = package.HoleCount;
                    int withFix = package.Holes.Count(hole => hole.FixedIn.Length > 0);
                    string fix = package.FixedIn.Length == 0 ? "No version is known that fixes "
                        + (all == 1 ? "it." : "them.") : "Version " + package.FixedIn + " fixes "
                        + (all == 1 ? "it." : withFix == all ? "them." : withFix + " of them.");
                    return new NewsItem(NewsKind.Holes, package.App + " " + package.Version + ": "
                        + Count(all, "known security hole") + ", "
                        + (all > 1 ? "the worst is " : "") + worst.Cve + " (" + worst.Severity
                        + (worst.IsAttacked ? ", used in real attacks" : "") + "). " + fix,
                        // Once a fix exists, there is something to do, so it is news again.
                        package.Holes.Select(hole => package.Key + "|" + package.Id + "|" + hole.Cve
                            + (hole.FixedIn.Length > 0 ? "|fixed" : "")
                            + (hole.IsAttacked ? "|attacked" : "")).ToArray());
                });
        }

        public static IEnumerable<NewsItem> ListNewer(IEnumerable<PackageSigns> packages)
        {
            return packages.Where(package => package.Newer.Length > 0).Select(package => new NewsItem(NewsKind.Newer,
                package.App + ": " + package.Newer + " is out, and we have " + package.Version + ".",
                package.Key + "|" + package.Newer));
        }

        /// <summary>The same failure, on at least so many PCs on one day.</summary>
        public static IEnumerable<NewsItem> ListFailures(IEnumerable<JObject> rows, int fewestPcs)
        {
            string[] same = { "name", "version", "action", "exitCode", "step" };
            return rows.Where(row => (bool?)row["isFailure"] == true)
                .GroupBy(row => string.Join("|", same.Select(key => (string)row[key]))).Select(group =>
                {
                    JObject first = group.First();
                    // Days can't be added up, because the same PC may be in each of them.
                    int pcs = group.Max(row => (int?)row["pcs"] ?? 0);
                    string step = (string)first["step"] ?? "";
                    return new
                    {
                        Pcs = pcs,
                        Item = new NewsItem(NewsKind.Failures, (first["name"] + " " + first["version"]).Trim() + ": "
                            + first["action"] + " ended with code " + first["exitCode"]
                            + (step.Length > 0 ? " in " + step : "") + " on " + Count(pcs, "PC") + " in one day.",
                            group.Key)
                    };
                }).Where(failure => failure.Pcs >= fewestPcs).OrderByDescending(failure => failure.Pcs)
                .Select(failure => failure.Item);
        }

        /// <summary>Packages whose live version is another one than last time.</summary>
        /// <param name="packages">The packages that are live now.</param>
        /// <param name="last">For each package the live version of last time. Null when nobody looked before.</param>
        public static IEnumerable<NewsItem> ListPublished(IEnumerable<PackageSigns> packages,
            IReadOnlyDictionary<string, LiveVersion> last)
        {
            // Without a last time, every package would look new.
            if (last == null) { yield break; }
            foreach (PackageSigns package in packages)
            {
                bool isKnown = last.TryGetValue(package.Key, out LiveVersion before);
                if (isKnown && before.Id == package.Id) { continue; }
                bool isOlder = isKnown && string.CompareOrdinal((string)package.Live["madeAt"], before.MadeAt) < 0;
                yield return new NewsItem(NewsKind.Published, package.App + " " + package.Version
                    + (isOlder ? ": rolled back to this version" : ": published")
                    + (isKnown ? ", it was " + before.Version + "." : ". The package is new."),
                    package.Key + "|" + package.Id);
            }
        }

        public static string Count(int number, string what)
        {
            return number.ToString(CultureInfo.InvariantCulture) + " " + what + (number == 1 ? "" : "s");
        }
    }

    /// <summary>The version of a package that was live at some time.</summary>
    internal sealed class LiveVersion
    {
        public LiveVersion(string id, string version, string madeAt)
        {
            Id = id;
            Version = version;
            MadeAt = madeAt;
        }

        public string Id { get; }
        public string Version { get; }
        public string MadeAt { get; }
    }
}
