using System;
using System.Collections.Generic;
using System.Linq;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>
    /// The deployment systems that the tool itself makes files for, and which of them one packager uses. The others
    /// are only hidden: what was entered for them stays saved. A system from a plugin is hidden with its plugin.
    /// </summary>
    public sealed class DeploymentSystems
    {
        public const string Intune = "Intune";
        public const string Bmc = "BMC";

        private readonly IReadOnlyList<string> used;

        private DeploymentSystems(IEnumerable<string> hidden)
        {
            used = BuiltIn.Except(hidden, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static IReadOnlyList<string> BuiltIn { get; } = new[] { Bmc, Intune };

        /// <summary>Nothing is hidden, as at first.</summary>
        public static DeploymentSystems Every { get; } = new DeploymentSystems(new string[0]);

        public bool UsesIntune => Uses(Intune);
        public bool UsesBmc => Uses(Bmc);
        public bool HasAny => used.Count > 0;

        /// <summary>The ones in use, for a sentence.</summary>
        public string Names => HasAny ? string.Join(" and ", used) : "your deployment tool";

        /// <exception cref="PackageException">The settings file is damaged.</exception>
        public static DeploymentSystems Read(UserSettings own) => new DeploymentSystems(own.GetHiddenSystems());

        public bool Uses(string system) => used.Contains(system);

        /// <summary>Hides a system for this person, or shows it again.</summary>
        public static void Show(UserSettings own, string system, bool isShown)
        {
            if (!BuiltIn.Contains(system)) { throw new ArgumentException("There is no system " + system, nameof(system)); }
            IEnumerable<string> hidden = own.GetHiddenSystems().Where(name =>
                !name.Equals(system, StringComparison.OrdinalIgnoreCase));
            own.SetHiddenSystems(isShown ? hidden : hidden.Concat(new[] { system }));
        }
    }
}
