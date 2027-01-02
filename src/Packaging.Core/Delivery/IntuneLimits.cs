using System;
using System.Collections.Generic;
using System.Linq;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>
    /// Counts the apps that a package is linked to, because Intune takes only so many. It knows what was entered for
    /// the packages here, and not what somebody linked in Intune itself.
    /// </summary>
    internal sealed class IntuneLimits
    {
        private const int MostDependencies = 100;
        private const int MostReplaced = 10;
        private readonly Func<string, string, IEnumerable<string>> getNames;
        private readonly List<string> warnings;

        /// <param name="getNames">Returns the names that one package lists under one setting.</param>
        /// <param name="warnings">Gets what the packager should know.</param>
        public IntuneLimits(Func<string, string, IEnumerable<string>> getNames, List<string> warnings)
        {
            this.getNames = getNames;
            this.warnings = warnings;
        }

        /// <summary>Stops when a package is linked to more apps than Intune takes.</summary>
        public void Check(string package)
        {
            Check(package, "dependencies", MostDependencies, "needs");
            Check(package, "replaces", MostReplaced, "replaces");
        }

        private void Check(string package, string key, int most, string verb)
        {
            int count = Count(package, key);
            if (count < most) { return; }
            string found = package + " " + verb + " " + count + " other apps, with those that they name themselves. ";
            if (count > most)
            {
                throw new PackageException(found + "Intune takes " + most + " at most. Shorten the list, or the one of "
                    + "a package in it.");
            }
            // Microsoft's pages don't agree on it.
            warnings.Add(found + "That is the most that Intune takes, and it may count this app too. Links that were "
                + "made in Intune itself also count, but the tool doesn't know them.");
        }

        private int Count(string package, string key)
        {
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var left = new Queue<string>(new[] { package });
            var seen = new HashSet<string>(left, StringComparer.OrdinalIgnoreCase);
            while (left.Count > 0)
            {
                string name = left.Dequeue();
                foreach (string other in GetNames(package, name, key))
                {
                    // A package can replace its own older version. That is another app in Intune, so it counts too.
                    found.Add(other.Equals(name, StringComparison.OrdinalIgnoreCase) ? other + " (older)" : other);
                    if (seen.Add(other)) { left.Enqueue(other); }
                }
            }
            return found.Count;
        }

        private IEnumerable<string> GetNames(string package, string name, string key)
        {
            try { return getNames(name, key).ToArray(); }
            catch (PackageException error) when (name != package)
            {
                warnings.Add("The apps that " + name + " is linked to are not counted for Intune's limit: "
                    + error.Message);
                return new string[0];
            }
        }
    }
}
