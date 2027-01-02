using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Packaging.AppDiscovery
{
    /// <summary>What somebody decided about an app.</summary>
    internal sealed class Decision
    {
        /// <summary>Type/Name of our package. Empty when it has none.</summary>
        public string Package { get; set; } = "";
        /// <summary>Why nobody has to look at it. Empty for an app that is worth a package.</summary>
        public string IgnoredBecause { get; set; } = "";
    }

    /// <summary>The decisions of everybody, as the tool keeps them in the Packages folder.</summary>
    internal sealed class Decisions
    {
        private const string AppPrefix = "app:";
        private const string PackagePrefix = "package:";
        private const string IgnorePrefix = "ignore:";
        private const string Wanted = "wanted";

        private readonly JObject choices;

        public Decisions(JObject choices, IReadOnlyList<OurPackage> packages)
        {
            this.choices = choices;
            Packages = packages;
        }

        public IReadOnlyList<OurPackage> Packages { get; }

        /// <summary>Null when nobody decided yet, or when the package is gone.</summary>
        public Decision Find(InstalledApp app)
        {
            string text = Get(AppPrefix + app.Key);
            if (text == Wanted) { return new Decision(); }
            if (text.StartsWith(IgnorePrefix, StringComparison.Ordinal))
            {
                return new Decision { IgnoredBecause = text.Substring(IgnorePrefix.Length) };
            }
            if (!text.StartsWith(PackagePrefix, StringComparison.Ordinal)) { return null; }
            string package = text.Substring(PackagePrefix.Length);
            return Packages.Any(ours => ours.Key == package) ? new Decision { Package = package } : null;
        }

        /// <summary>The text of any other choice, such as the column for the name.</summary>
        public string Get(string name) => (string)choices[name] ?? "";

        /// <summary>Adds what was decided to the answer's choices. Null forgets it.</summary>
        public void Keep(JObject changes, string appKey, Decision decision)
        {
            string text = decision == null ? "" : decision.Package.Length > 0 ? PackagePrefix + decision.Package
                : decision.IgnoredBecause.Length > 0 ? IgnorePrefix + decision.IgnoredBecause : Wanted;
            changes[AppPrefix + appKey] = text;
            // The rows that are supplied next must know it too.
            choices[AppPrefix + appKey] = text;
        }
    }
}
