using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Packaging.Delivery;

namespace Packaging.Packages
{
    /// <summary>What is known about one package: its build in Generated and its live version together.</summary>
    public sealed class PackageSummary
    {
        internal PackageSummary(CatalogEntry build, CatalogEntry live)
        {
            BuildEntry = build;
            LiveEntry = live;
        }

        private CatalogEntry BuildEntry { get; }
        private CatalogEntry LiveEntry { get; }

        public string Name => Current.Name;
        public string Type => Current.Type;
        /// <summary>The same as in the settings and in messages between parts of the tool.</summary>
        public string Key => GetKey(Current);

        /// <summary>The build that waits in Generated, or null.</summary>
        public SavedPackage Build => BuildEntry?.Package;
        /// <summary>The live version in Built, or null.</summary>
        public SavedPackage Live => LiveEntry?.Package;
        /// <summary>The live version, or the build when nothing is live.</summary>
        public SavedPackage Current => Live ?? Build;
        /// <summary>
        /// The one to go on from, as in SavedPackage.ListNewest. The newest work must not get lost, so a build goes
        /// first, unless it is damaged.
        /// </summary>
        public SavedPackage Latest => Live == null || Build?.Problem.Length == 0 ? Build : Live;

        /// <summary>The live version's status. A package that was never published has its own word for it.</summary>
        public string Status => (LiveEntry ?? BuildEntry).Status;
        public bool HasIntuneFiles => LiveEntry?.HasIntuneFiles == true;
        public bool HasBmcRules => LiveEntry?.HasBmcRules == true;
        /// <summary>True when a deployment system can give the live version to PCs.</summary>
        public bool CanDeliver => Live != null && Live.Problem.Length == 0 && Live.Use != PackageUse.Tool;

        /// <summary>How far BMC's checksum of the live version is. Null when there is none to have.</summary>
        public BmcChecksum Checksum { get; internal set; }
        /// <summary>When somebody approved the live version. Null when nobody did, or when it was taken back.</summary>
        public HistoryEntry Approval { get; internal set; }

        /// <summary>The packages that have to be there first.</summary>
        public IReadOnlyList<string> Needs => LiveEntry?.Needs ?? new string[0];
        /// <summary>The packages that need this one.</summary>
        public IReadOnlyList<string> NeededBy { get; internal set; } = new string[0];
        /// <summary>What somebody should do about it. Empty when nothing is wrong.</summary>
        public IReadOnlyList<string> Attention => new[] { LiveEntry, BuildEntry }.Where(entry => entry != null)
            .SelectMany(entry => entry.Attention).Distinct().ToList();

        /// <summary>The newer installer in Intake. Null when there is none, or when it was not looked for.</summary>
        public NewerInstaller Newer { get; private set; }

        /// <summary>True when the build or the live version fits.</summary>
        public bool Matches(CatalogFilter filter)
        {
            return new[] { BuildEntry, LiveEntry }.Any(entry => entry != null && filter.Matches(entry));
        }

        /// <summary>Says which installer waits in Intake. One that is already in the build is not newer.</summary>
        public void SetNewer(NewerInstaller found)
        {
            bool isBuilt = found != null && new[] { Build, Live }.Any(package => package != null
                && package.Problem.Length == 0 && found.IsIn(package));
            Newer = isBuilt ? null : found;
        }

        public static string GetKey(SavedPackage package) => package.Type + "\\" + package.Name;
    }

    /// <summary>The list with one line for each package. It only reads.</summary>
    public static class PackageOverview
    {
        /// <summary>Lists every package in Generated and Built, by name. It doesn't look in Intake.</summary>
        /// <param name="packages">The Packages folder.</param>
        /// <param name="systems">The deployment systems that count, as in the list of packages. Null for all.</param>
        public static IReadOnlyList<PackageSummary> List(PackagesFolder packages, DeploymentSystems systems = null)
        {
            systems = systems ?? DeploymentSystems.Every;
            List<PackageSummary> all = Catalog.List(packages, false, systems)
                .GroupBy(entry => PackageSummary.GetKey(entry.Package))
                .Select(group => new PackageSummary(group.FirstOrDefault(entry => !IsPublished(packages, entry)),
                    group.FirstOrDefault(entry => IsPublished(packages, entry))))
                .OrderBy(summary => summary.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (PackageSummary summary in all)
            {
                summary.NeededBy = all.Where(other => other.Needs.Contains(summary.Name)).Select(other => other.Name)
                    .ToList();
                summary.Approval = summary.Status == PackageRecord.Published ? null
                    : summary.Live?.History.LastOrDefault(entry => entry.Action == "Validated");
                if (systems.UsesBmc && summary.CanDeliver) { summary.Checksum = FindChecksum(packages, summary); }
            }
            return all;
        }

        /// <summary>A record that can't be read has no version, but its folder is still in Built.</summary>
        private static bool IsPublished(PackagesFolder packages, CatalogEntry entry)
        {
            SavedPackage package = entry.Package;
            return package.Published != null
                || package.GetFolder(packages) == packages.GetBuilt(package.Type, package.Name);
        }

        private static BmcChecksum FindChecksum(PackagesFolder packages, PackageSummary summary)
        {
            try { return new BmcBuilder(packages).FindChecksum(summary.Type, summary.Name); }
            // One file that somebody is just writing must not hide the list.
            catch (Exception error) when (error is PackageException || error is IOException
                || error is UnauthorizedAccessException)
            {
                return new BmcChecksum { State = ChecksumState.Refused, Text = error.Message };
            }
        }
    }
}
