using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using Packaging.Delivery;
using Packaging.Files;

namespace Packaging.Packages
{
    /// <summary>One line in the list of packages: a build, the live version, or a past version.</summary>
    public sealed class CatalogEntry
    {
        /// <summary>The status of a build in Generated.</summary>
        public const string NotPublished = "Not published";
        /// <summary>The status of a version in Archive that is not live.</summary>
        public const string Past = "Past version";

        internal CatalogEntry(SavedPackage package)
        {
            Package = package;
        }

        public SavedPackage Package { get; }

        public string Status => Package.Published == null ? NotPublished
            : Package.Published.IsLive ? Package.Published.Status : Past;

        public bool HasIntuneFiles { get; internal set; }
        public bool HasBmcRules { get; internal set; }

        /// <summary>The packages that have to be there first.</summary>
        public IReadOnlyList<string> Needs { get; internal set; } = new string[0];

        /// <summary>What somebody should do about it. Empty when nothing is wrong.</summary>
        public IReadOnlyList<string> Attention { get; internal set; } = new string[0];
    }

    /// <summary>What the list of packages shows. Everything is empty at first, which shows all of it.</summary>
    public sealed class CatalogFilter
    {
        /// <summary>Words that all have to be in the name, app, version, type, status, template or note.</summary>
        public string Text { get; set; } = "";
        public string Type { get; set; } = "";
        public string Status { get; set; } = "";
        public bool OnlyAttention { get; set; }

        public bool IsEmpty => Text.Trim().Length + Type.Length + Status.Length == 0 && !OnlyAttention;

        public bool Matches(CatalogEntry entry)
        {
            SavedPackage package = entry.Package;
            string all = string.Join(" ", package.Name, package.AppName, package.AppVersion, package.Type, entry.Status,
                package.Published?.Note, package.Details.Note, package.Template,
                string.Join(" ", package.History.Select(done => done.Note)));
            return (Type.Length == 0 || package.Type == Type) && (Status.Length == 0 || entry.Status == Status)
                && (!OnlyAttention || entry.Attention.Count > 0)
                && Text.Split(new char[0], StringSplitOptions.RemoveEmptyEntries).All(word =>
                    all.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0);
        }
    }

    /// <summary>The list of all packages, with what is known about each. It only reads.</summary>
    public static class Catalog
    {
        /// <param name="packages">The Packages folder.</param>
        /// <param name="withPast">Also lists the versions that are not live, each one after its live version.</param>
        /// <param name="systems">
        /// The deployment systems that count. Of the others, no files are found and nothing needs attention. Null for all.
        /// </param>
        public static IReadOnlyList<CatalogEntry> List(PackagesFolder packages, bool withPast = false,
            DeploymentSystems systems = null)
        {
            systems = systems ?? DeploymentSystems.Every;
            var entries = new List<CatalogEntry>();
            foreach (SavedPackage package in SavedPackage.List(packages))
            {
                entries.Add(Describe(packages, package, systems));
                if (!withPast || package.Published == null) { continue; }
                entries.AddRange(SavedPackage.ListVersions(packages, package.Type, package.Name)
                    .Where(version => !version.Published.IsLive).Select(version => new CatalogEntry(version)));
            }
            return entries;
        }

        /// <summary>
        /// The packages that can be built again, one for each name.
        /// </summary>
        public static IReadOnlyList<SavedPackage> ListForRebuild(PackagesFolder packages)
        {
            return SavedPackage.ListNewest(packages).Where(package => package.Use == PackageUse.Wrapper)
                .OrderBy(package => package.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Compares the files of every package with what was built. One line for each problem.</summary>
        public static IReadOnlyList<string> FindDamage(PackagesFolder packages, CancellationToken stop)
        {
            var problems = new List<string>();
            foreach (SavedPackage package in List(packages, withPast: true).Select(entry => entry.Package))
            {
                stop.ThrowIfCancellationRequested();
                string name = package.Name + " " + (package.Published?.Id ?? package.AppVersion);
                try
                {
                    string changed = package.Problem.Length > 0 ? package.Problem
                        : string.Join(", ", package.FindChangedFiles());
                    if (changed.Length > 0) { problems.Add(name + ": " + changed); }
                }
                catch (Exception error) when (IsDamage(error)) { problems.Add(name + ": " + error.Message); }
            }
            return problems;
        }

        /// <summary>What everybody did with the published packages, the newest first.</summary>
        public static IReadOnlyList<KeyValuePair<string, HistoryEntry>> ListHistory(PackagesFolder packages)
        {
            return SavedPackage.List(packages).Where(package => package.Published != null).SelectMany(package =>
                PackageRecord.Open(packages.GetBuilt(package.Type, package.Name)).History.Select(entry =>
                    new KeyValuePair<string, HistoryEntry>(package.Name, entry)))
                .OrderByDescending(pair => pair.Value.At).ToList();
        }

        private static bool IsDamage(Exception error)
        {
            return error is PackageException || error is IOException || error is UnauthorizedAccessException
                || error is JsonException;
        }

        private static CatalogEntry Describe(PackagesFolder packages, SavedPackage package, DeploymentSystems systems)
        {
            var entry = new CatalogEntry(package);
            var attention = new List<string>();
            if (package.Problem.Length > 0) { attention.Add("It can't be opened. " + package.Problem); }
            if (package.HasNewerVersion)
            {
                attention.Add("Version " + package.Details.LatestVersion + " is out. Use Update.");
            }
            if (package.Problem.Length == 0 && package.Published != null)
            {
                try
                {
                    DescribeLive(packages, entry, systems, attention);
                }
                // One damaged file must not hide the other packages.
                catch (Exception error) when (IsDamage(error)) { attention.Add(error.Message); }
            }
            entry.Attention = attention;
            return entry;
        }

        private static void DescribeLive(PackagesFolder packages, CatalogEntry entry, DeploymentSystems systems,
            List<string> attention)
        {
            SavedPackage live = entry.Package;
            if (entry.Status == PackageRecord.Published)
            {
                attention.Add("Nobody approved it yet. After a test, change its status to Validated.");
            }
            string current = FileStore.Combine(packages.GetBuilt(live.Type, live.Name), "Current");
            string rules = FileStore.Combine(current, live.Name + BmcBuilder.Suffix);
            entry.HasIntuneFiles = systems.UsesIntune && FileStore.FolderExists(
                FileStore.Combine(current, live.Name + IntuneBuilder.Suffix));
            entry.HasBmcRules = systems.UsesBmc && FileStore.FolderExists(rules);
            if (live.Use == PackageUse.Tool) { return; }

            DeliveryAnswers answers = DeliveryAnswers.Read(packages, live);
            entry.Needs = answers.GetList("dependencies").Select(needed => needed.Key).ToArray();
            bool hasDetection = live.Use == PackageUse.Wrapper
                ? live.Detection != null && live.Detection.HasValues
                : answers["detectFile"].Length + answers["detectName"].Length > 0;
            if (!hasDetection)
            {
                attention.Add("Nothing detects it, so nobody can see whether it is installed.");
            }
            if (entry.HasBmcRules && !new BmcBuilder(packages).AreRulesCurrent(live.Type, live.Name, rules))
            {
                attention.Add("BMC packed it again, so its rules have an old checksum. Make the rules again.");
            }
        }
    }
}
