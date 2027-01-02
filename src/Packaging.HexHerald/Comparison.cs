using System.Collections.Generic;
using System.Linq;
using Packaging.Plugins;

namespace Packaging.HexHerald
{
    /// <summary>One thing that can be said about a package in Intune. The most urgent is the first.</summary>
    internal sealed class Verdict
    {
        public static readonly Verdict Older = new Verdict("Older in Intune", "older", "warning");
        public static readonly Verdict Missing = new Verdict("Not in Intune", "missing", "warning");
        public static readonly Verdict Similar = new Verdict("Maybe there, not linked", "similar", "info");
        public static readonly Verdict Unclear = new Verdict("Can't be compared", "unclear", "info");
        public static readonly Verdict Newer = new Verdict("Newer in Intune", "newer", "info");
        public static readonly Verdict Same = new Verdict("Same version", "same", "success");

        private Verdict(string text, string tag, string state)
        {
            Text = text;
            Tag = tag;
            State = state;
        }

        public static IReadOnlyList<Verdict> Order { get; } = new[] { Older, Missing, Similar, Unclear, Newer, Same };

        public string Text { get; }
        public string Tag { get; }
        public string State { get; }
    }

    /// <summary>Compares the live version of one package with its apps in Intune.</summary>
    internal sealed class Comparison
    {
        private Comparison(OurPackage package) => Package = package;

        public OurPackage Package { get; }
        public Verdict Verdict { get; private set; }
        /// <summary>The apps that a person linked, as far as Intune has them. The newest is the first.</summary>
        public IReadOnlyList<IntuneApp> Apps { get; private set; }
        /// <summary>Apps with a similar name that belong to no package.</summary>
        public IReadOnlyList<IntuneApp> Similar { get; private set; }
        /// <summary>Other packages that are linked to one of the same apps. That is a mistake.</summary>
        private IReadOnlyList<string> Rivals { get; set; }

        public static IReadOnlyList<Comparison> Make(IReadOnlyList<OurPackage> packages,
            IReadOnlyList<IntuneApp> apps)
        {
            IReadOnlyList<IntuneApp> free = Matches.GetFree(packages, apps);
            return packages.Select(package =>
            {
                var comparison = new Comparison(package)
                {
                    Apps = apps.Where(app => package.Linked.Contains(app.Id)).OrderByDescending(app =>
                        Installers.VersionText.Parse(app.Version)).ToList(),
                    Similar = Matches.Find(package, ProductName.Shorten(package.App), free),
                    Rivals = packages.Where(other => other != package && other.Linked.Intersect(package.Linked).Any())
                        .Select(other => other.Name).ToList()
                };
                comparison.Verdict = comparison.Judge();
                return comparison;
            }).ToList();
        }

        /// <summary>As in Metrics, one app with our version is enough, because an older one can stay.</summary>
        private Verdict Judge()
        {
            if (Apps.Count == 0) { return Similar.Count > 0 ? Verdict.Similar : Verdict.Missing; }
            List<int?> orders = Apps.Select(app => Versions.Compare(app.Version, Package.Version)).ToList();
            return orders.Contains(0) ? Verdict.Same : orders.Any(order => order > 0) ? Verdict.Newer
                : orders.Contains(null) ? Verdict.Unclear : Verdict.Older;
        }

        /// <summary>What is behind the verdict, in sentences.</summary>
        public string Describe()
        {
            var lines = new List<string>(Apps.Select(app => "In Intune: " + app.Describe() + "."));
            int gone = Package.Linked.Count - Apps.Count;
            if (gone > 0)
            {
                lines.Add((gone == 1 ? "1 linked app was" : gone + " linked apps were") + " not found. Somebody "
                    + "deleted it, its upload isn't finished, or your account may not see it.");
            }
            if (Apps.Count > 1 && Verdict == Verdict.Same && IsOnlyOlderAssigned())
            {
                lines.Add("The app with our version is not assigned, but an older one is. PCs still get the older "
                    + "one.");
            }
            if (Rivals.Count > 0)
            {
                lines.Add("The same app is linked to " + string.Join(", ", Rivals) + " too. Remove the wrong link: "
                    + "select the package and choose Link to Intune.");
            }
            if (Similar.Count > 0)
            {
                lines.Add("Similar name, not linked: " + string.Join("; ", Similar.Take(5).Select(app =>
                    app.Describe()))
                    + (Similar.Count > 5 ? "; and " + (Similar.Count - 5) + " more" : "") + ". Choose Link packages to "
                    + "Intune to say whether it is this package.");
            }
            if (Verdict == Verdict.Missing && gone == 0)
            {
                lines.Add("No app in Intune has a similar name. If it has another name there, select the package and "
                    + "choose Link to Intune.");
            }
            return string.Join("\n", lines);
        }

        private bool IsOnlyOlderAssigned()
        {
            List<IntuneApp> ours = Apps.Where(app => Versions.Compare(app.Version, Package.Version) == 0).ToList();
            return ours.All(app => app.IsAssigned == false) && Apps.Except(ours).Any(app => app.IsAssigned == true);
        }
    }
}
