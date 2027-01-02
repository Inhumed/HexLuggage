using System;
using System.Linq;
using Packaging.Packages;

namespace Packaging.ImportPackages
{
    /// <summary>What the new package is going to be. The person can change each of these on the page.</summary>
    internal sealed class Target
    {
        public string Name { get; set; } = "";
        public string Type { get; set; } = "";
        public bool RunsMsi { get; set; }
        /// <summary>Just the files, without our wrapper.</summary>
        public bool IsPlain { get; set; }

        /// <summary>What the older package says. An empty name when nothing in it fits our rule.</summary>
        public static Target Suggest(OldPackage old)
        {
            string app = old.Text("identity.applicationName");
            string type = old.Text("identity.type");
            string[] names =
            {
                old.Text("identity.packageId"), PackageName.Suggest(old.Text("identity.publisher"), app),
                old.Text("identity.folderName")
            };
            return new Target
            {
                Name = names.FirstOrDefault(PackageName.IsValid) ?? "",
                Type = PackagesFolder.Types.FirstOrDefault(known => known.Equals(type,
                    StringComparison.OrdinalIgnoreCase)) ?? PackagesFolder.Types[0],
                RunsMsi = IsMsi(old), IsPlain = old.IsOn("packaging.generateNoPsadtWrapper")
            };
        }

        private static bool IsMsi(OldPackage old)
        {
            string kind = old.Text("discovery.installerType");
            if (kind.Length > 0) { return kind.Equals("MSI", StringComparison.OrdinalIgnoreCase); }
            return ListInstallerNames(old).Any(name => name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The names that the older package has for its installer, the surest first.</summary>
        internal static string[] ListInstallerNames(OldPackage old)
        {
            return new[]
            {
                old.Text("packaging.folderEntryPointRelativePath"), old.Text("discovery.fileName"),
                old.Text("packaging.installerBaseName"), old.Text("packaging.sourceInstallerPath")
            }.Select(path => path.Split('\\', '/').Last()).Where(name => name.Length > 0).ToArray();
        }
    }
}
