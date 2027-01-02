using System;
using System.Collections.Generic;
using System.Linq;
using Packaging.Installers;
using Packaging.Plugins;

namespace Packaging.HexHerald
{
    /// <summary>Finds apps with a similar name. They are only candidates: a person says which one is ours.</summary>
    internal static class Matches
    {
        // A shorter name, such as R, is a part of almost every other one.
        private const int ShortestPart = 4;

        /// <summary>Apps that nobody linked yet and that may be this package. The most similar is the first.</summary>
        /// <param name="package">Our package.</param>
        /// <param name="words">The words that the name has to have.</param>
        /// <param name="free">The apps that belong to no package.</param>
        public static IReadOnlyList<IntuneApp> Find(OurPackage package, string words, IEnumerable<IntuneApp> free)
        {
            string whole = ProductName.Simplify(words);
            ICollection<string> parts = Split(words);
            if (parts.Count == 0) { return new IntuneApp[0]; }
            return free.Where(app => !package.Declined.Contains(app.Id)).Where(app =>
                    parts.All(Split(app.Name).Contains)
                    || whole.Length >= ShortestPart && ProductName.Simplify(app.Name).Contains(whole))
                .OrderByDescending(app => ProductName.Simplify(ProductName.Shorten(app.Name)) == whole)
                .ThenByDescending(app => VersionText.Parse(app.Version))
                .ThenBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(app => app.Id).ToList();
        }

        /// <summary>The apps that belong to no package.</summary>
        /// <param name="packages">All packages, or the selected ones.</param>
        /// <param name="apps">All apps.</param>
        public static IReadOnlyList<IntuneApp> GetFree(IReadOnlyCollection<OurPackage> packages,
            IEnumerable<IntuneApp> apps)
        {
            var taken = new HashSet<string>(packages.SelectMany(package => package.Linked));
            // A package that isn't among the selected ones can own an app too. Then only the last reading knows it.
            bool IsOfAnother(IntuneApp app) => app.Package.Length > 0 && packages.All(package =>
                package.Key != app.Package);
            return apps.Where(app => !taken.Contains(app.Id) && !IsOfAnother(app)).ToList();
        }

        private static HashSet<string> Split(string name)
        {
            return new HashSet<string>(name.Split(new[] { ' ', '(', ')', '_', '-', ',' },
                StringSplitOptions.RemoveEmptyEntries).Select(ProductName.Simplify).Where(word => word.Length > 0));
        }
    }
}
