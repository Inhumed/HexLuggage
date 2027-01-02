using System;
using System.Collections.Generic;
using System.Linq;

namespace Packaging.Installers
{
    /// <summary>Checks the properties that a packager chose against what an MSI knows.</summary>
    internal static class MsiChoices
    {
        // These take the names of the app's parts. Windows Installer itself knows them.
        private static readonly string[] PartLists =
        {
            "ADDLOCAL", "ADDDEFAULT", "ADDSOURCE", "ADVERTISE", "REINSTALL", "REMOVE"
        };

        /// <summary>
        /// Returns the chosen properties, and the chosen parts of the app, that the MSI doesn't list.
        /// </summary>
        public static IReadOnlyList<string> FindUnknown(string msiPath, IDictionary<string, string> chosen)
        {
            using (MsiFile msi = MsiFile.Open(msiPath))
            {
                IReadOnlyDictionary<string, string> known = msi.GetProperties();
                var parts = new HashSet<string>(msi.Query("Feature", "Feature").Select(row => row[0])) { "ALL" };
                return chosen.SelectMany(property => PartLists.Contains(property.Key)
                    ? property.Value.Split(',').Select(part => part.Trim())
                        .Where(part => part.Length > 0 && !parts.Contains(part))
                        .Select(part => "the part " + part + " in " + property.Key)
                    : known.ContainsKey(property.Key) || MsiPropertyGuide.IsStandard(property.Key)
                        ? new string[0] : new[] { "the property " + property.Key }).ToList();
            }
        }
    }
}
