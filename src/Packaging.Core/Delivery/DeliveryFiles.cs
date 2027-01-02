using System;
using System.IO;
using System.Linq;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>Puts the files for BMC or Intune beside the live package, and beside its copy in Archive.</summary>
    public static class DeliveryFiles
    {
        /// <summary>The live version of a package. The only one that files for BMC and Intune are made from.</summary>
        public static SavedPackage FindLive(PackagesFolder packages, string type, string name)
        {
            SavedPackage live = SavedPackage.ListVersions(packages, type, name)
                .FirstOrDefault(version => version.Published.IsLive);
            if (live == null)
            {
                throw new PackageException(name + " is not published yet, so it can't be prepared for BMC or Intune.");
            }
            if (live.Problem.Length > 0) { throw new PackageException(live.Problem); }
            if (live.Use == PackageUse.Tool)
            {
                throw new PackageException(name + " is a tool for packagers, so it is never deployed.");
            }
            return live;
        }

        /// <summary>Finds another package that this one names. It has to be published.</summary>
        internal static SavedPackage FindRelated(PackagesFolder packages, SavedPackage package, string key, string name)
        {
            string type = PackagesFolder.Types.FirstOrDefault(known =>
                PackageRecord.Open(packages.GetBuilt(known, name)) != null);
            if (type == null) { throw new PackageException(key + ": " + name + " is not published."); }
            bool isSame = name.Equals(package.Name, StringComparison.OrdinalIgnoreCase);
            if (isSame)
            {
                throw new PackageException(key == "dependencies" ? "A package can't need itself."
                    : "For this package's own older version, use \"Replaces its own older version\" (replacesOlder).");
            }
            return SavedPackage.ListVersions(packages, type, name).First(version => version.Published.IsLive);
        }

        /// <summary>
        /// Does the work in a new folder on this PC, while nobody can publish another version. The folder is removed
        /// at the end.
        /// </summary>
        internal static void Make(string home, Action<string> work)
        {
            string unique = Guid.NewGuid().ToString("N").Substring(0, 8);
            string folder = Path.Combine(Path.GetTempPath(), "packager-" + unique);
            try
            {
                PackagePublisher.WithLock(home, () => work(folder));
            }
            finally
            {
                FileStore.DeleteFolder(folder);
            }
        }

        /// <param name="stage">The folder with the finished files.</param>
        /// <param name="home">The package's folder in Built.</param>
        /// <param name="live">The live version that they were made from.</param>
        /// <param name="suffix">What comes after the package's name in the folder's name.</param>
        /// <param name="action">What the history of the package says.</param>
        /// <param name="note">More about it for the history.</param>
        /// <returns>The folder beside the live package.</returns>
        internal static string Save(string stage, string home, SavedPackage live, string suffix, string action,
            string note)
        {
            string folder = live.Name + suffix;
            string current = FileStore.Combine(FileStore.Combine(home, "Current"), folder);
            // In Archive too, so going back to this version brings its files back.
            Replace(stage, FileStore.Combine(PackagePublisher.GetArchive(home, live.Published.Id), folder));
            Replace(stage, current);
            PackageRecord record = PackageRecord.Open(home);
            record.AddHistory(live.Published.Id, action, note);
            record.Save();
            return current;
        }

        /// <summary>Puts a copy of a folder in place of an older one, which stays when the copy fails.</summary>
        private static void Replace(string source, string target)
        {
            string partial = target + ".new";
            FileStore.DeleteFolder(partial);
            try
            {
                FileStore.CopyFolder(source, partial);
                FileStore.DeleteFolder(target);
                FileStore.MoveFolder(partial, target);
            }
            finally
            {
                FileStore.DeleteFolder(partial);
            }
        }
    }
}
