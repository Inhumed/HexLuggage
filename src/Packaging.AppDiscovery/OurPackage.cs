using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Installers;
using Packaging.Plugins;

namespace Packaging.AppDiscovery
{
    /// <summary>One of our packages: its live version, or its build when nobody published it.</summary>
    internal sealed class OurPackage
    {
        private OurPackage() { }

        /// <summary>Type/Name, as the tool and other plugins use it.</summary>
        public string Key { get; private set; }
        public string App { get; private set; }
        public string Name { get; private set; }
        public Version Version { get; private set; }
        public string VersionText { get; private set; }

        public static IReadOnlyList<OurPackage> List(JArray packages)
        {
            return packages.Cast<JObject>().GroupBy(package => (string)package["type"] + "/" + (string)package["name"])
                .Select(group => group.OrderByDescending(package => (bool)package["isLive"])
                    .ThenByDescending(package => (string)package["madeAt"], StringComparer.Ordinal).First())
                .Select(package => new OurPackage
                {
                    Key = (string)package["type"] + "/" + (string)package["name"], App = (string)package["app"],
                    Name = (string)package["name"], VersionText = (string)package["version"],
                    Version = Installers.VersionText.Parse((string)package["version"])
                }).OrderBy(package => package.App, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>How alike they are. Only 3 and more is a suggestion: the name and the maker are the same.</summary>
        public int Compare(InstalledApp app)
        {
            string ours = ProductName.Simplify(ProductName.Shorten(App)), theirs = ProductName.Simplify(app.Name);
            // A package is named Maker.Name.
            string maker = ProductName.Simplify(Name.Split('.')[0]), publisher =
                InstalledApp.SimplifyMaker(app.Publisher);
            bool isMaker = maker.Length > 1 && publisher.Length > 1
                && (publisher.StartsWith(maker, StringComparison.Ordinal)
                    || maker.StartsWith(publisher, StringComparison.Ordinal));
            if (ours == theirs) { return isMaker ? 3 : 2; }
            bool isPart = ours.Length > 2 && theirs.Length > 2 && (ours.Contains(theirs) || theirs.Contains(ours));
            return isPart ? 1 : 0;
        }
    }
}
