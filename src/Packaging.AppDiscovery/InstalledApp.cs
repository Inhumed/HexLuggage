using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Packaging.Installers;
using Packaging.Plugins;

namespace Packaging.AppDiscovery
{
    /// <summary>One version of an app, and how many PCs have it.</summary>
    internal sealed class InstalledVersion
    {
        public InstalledVersion(string version, int pcs)
        {
            Version = version;
            Pcs = pcs;
        }

        public string Version { get; }
        public int Pcs { get; }
        /// <summary>Null when it can't be compared.</summary>
        public Version Number => VersionText.Parse(Version);
    }

    /// <summary>An app with all of its versions. Names that only differ in their version are the same app.</summary>
    internal sealed class InstalledApp
    {
        // A company writes its own name in several ways.
        private static readonly Regex CompanyKind = new Regex(@"(?<!\S)(the|inc|llc|ltd|limited|gmbh|ag|s\.?a|b\.?v|"
            + @"corp|corporation|co|company|incorporated)\.?(?=\s|,|$)", RegexOptions.IgnoreCase);

        public InstalledApp(string name, string publisher, IEnumerable<InstalledVersion> versions, bool isFew)
        {
            Name = ProductName.Shorten(name);
            Publisher = publisher;
            Versions = versions.OrderByDescending(version => version.Number).ToList();
            IsFew = isFew;
        }

        public string Name { get; }
        public string Publisher { get; }
        /// <summary>The newest first.</summary>
        public IReadOnlyList<InstalledVersion> Versions { get; }
        /// <summary>Too few PCs to say how many.</summary>
        public bool IsFew { get; }
        public int Pcs => Versions.Sum(version => version.Pcs);
        public string Key => GetKey(Name, Publisher);

        /// <summary>The same for 'Sample App 1.0' of Sample Inc. and 'Sample App 2.0' of Sample, Inc.</summary>
        public static string GetKey(string name, string publisher)
        {
            return SimplifyMaker(publisher) + "/" + ProductName.Simplify(ProductName.Shorten(name));
        }

        internal static string SimplifyMaker(string publisher)
        {
            string simple = ProductName.Simplify(CompanyKind.Replace(publisher, " "));
            return simple.Length > 0 ? simple : ProductName.Simplify(publisher);
        }
    }
}
