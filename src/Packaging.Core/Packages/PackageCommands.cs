using System;
using System.Collections.Generic;
using System.Linq;
using Packaging.Delivery;

namespace Packaging.Packages
{
    /// <summary>The commands that run a package with our wrapper.</summary>
    public static class PackageCommands
    {
        /// <summary>One command for each action that the package allows.</summary>
        /// <param name="package">The package.</param>
        /// <param name="start">The command up to the action.</param>
        /// <param name="more">Extra arguments for the install, or an empty text.</param>
        internal static IReadOnlyList<KeyValuePair<string, string>> List(SavedPackage package, string start,
            string more)
        {
            var commands = new List<KeyValuePair<string, string>>();
            void Add(string action, string arguments)
            {
                commands.Add(new KeyValuePair<string, string>(action, start + action + arguments));
            }
            Add("Install", " -Execute" + (more.Length > 0 ? " " + more : ""));
            if (package.CanUninstall) { Add("Uninstall", " -Execute"); }
            if (package.CanRepair) { Add("Repair", " -Execute"); }
            Add("Detect", "");
            return commands;
        }

        /// <summary>The commands for the deployment systems as a text, to paste somewhere else.</summary>
        public static string GetText(PackagesFolder packages, SavedPackage package, DeploymentSystems systems)
        {
            if (package.Use != PackageUse.Wrapper || package.Problem.Length > 0)
            {
                throw new PackageException(package.Name + " has no commands of ours.");
            }
            var answers = DeliveryAnswers.Read(packages, package);
            string more = answers["extraArguments"];
            var lines = new List<string> { package.Name + " " + package.AppVersion };
            lines.AddRange(new[] { "", (systems.UsesIntune ? "Intune, or any" : "Any")
                + " tool that starts in the package's folder" });
            lines.AddRange(Describe(List(package, PackageDocs.CommandStart, more)));
            if (systems.UsesBmc)
            {
                lines.AddRange(new[] { "", "BMC, with the full path" });
                lines.AddRange(Describe(List(package, new BmcBuilder(packages).GetStart(package, answers), more)));
            }
            return string.Join(Environment.NewLine, lines);
        }

        private static IEnumerable<string> Describe(IEnumerable<KeyValuePair<string, string>> commands)
        {
            return commands.Select(command => command.Key + ": " + command.Value);
        }
    }
}
