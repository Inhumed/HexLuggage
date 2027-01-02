using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>
    /// What every BMC rule needs to know about this organization. Saved in the Packages folder, so all packagers use
    /// the same.
    /// </summary>
    public sealed class BmcSettings
    {
        private const string InstallFolderKey = "installFolder";
        private const string ClosedFolderKey = "closedFolder";
        private const string ChecksumFolderKey = "checksumFolder";
        private const string Section = "bmc";
        // The usual place: a folder on the drive that holds Windows.
        private static readonly string usualFolder = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory),
            "Install");
        // Only administrators can make or change a folder there, also before anybody closed it.
        private static readonly string usualClosedFolder = Path.Combine(
            Path.GetPathRoot(Environment.SystemDirectory), "Program Files", "InstallClosed");

        private readonly PackagesFolder packages;

        private BmcSettings(PackagesFolder packages)
        {
            this.packages = packages;
        }

        /// <summary>
        /// Where BMC puts packages on a PC. Each one goes into a folder below it: its type, and then its name.
        /// </summary>
        public string InstallFolder { get; private set; } = usualFolder;

        /// <summary>The same for packages that users must not read, because they hold a secret.</summary>
        public string ClosedFolder { get; private set; } = usualClosedFolder;

        /// <summary>Where the wizard and the checksum script exchange files. Empty for a folder in Packages.</summary>
        public string ChecksumFolder { get; private set; } = "";

        /// <summary>The checksum folder as a full path.</summary>
        public string ChecksumPath => ChecksumFolder.Length > 0 ? ChecksumFolder
            : FileStore.Combine(packages.Path, "Checksums");

        public static BmcSettings Read(PackagesFolder packages)
        {
            var settings = new BmcSettings(packages);
            JToken saved = packages.ReadSettings()[Section];
            settings.InstallFolder = (string)saved?[InstallFolderKey] ?? settings.InstallFolder;
            settings.ClosedFolder = (string)saved?[ClosedFolderKey] ?? settings.ClosedFolder;
            settings.ChecksumFolder = (string)saved?[ChecksumFolderKey] ?? "";
            return settings;
        }

        public void Save(string installFolder, string closedFolder, string checksumFolder)
        {
            string problem = string.Join(" ", new[]
            {
                GetInstallFolderProblem(installFolder), GetClosedFolderProblem(closedFolder, installFolder),
                GetChecksumFolderProblem(checksumFolder)
            }.Where(text => text.Length > 0));
            if (problem.Length > 0) { throw new PackageException(problem); }
            InstallFolder = installFolder.TrimEnd('\\');
            ClosedFolder = closedFolder.TrimEnd('\\');
            ChecksumFolder = checksumFolder.TrimEnd('\\');
            packages.ChangeSettings(all => all[Section] = new JObject
            {
                [InstallFolderKey] = InstallFolder, [ClosedFolderKey] = ClosedFolder,
                [ChecksumFolderKey] = ChecksumFolder
            });
        }

        /// <summary>Says how to fix the folder, or returns an empty text.</summary>
        public static string GetInstallFolderProblem(string folder)
        {
            // It goes into a command, so no quotes, and nothing that a command line would replace.
            return Regex.IsMatch(folder, @"^[A-Za-z]:(\\[^\\/:*?""<>|%&^]+)+\\?$") ? ""
                : "Use a full path on the PC that gets the packages, such as " + usualFolder + ".";
        }

        /// <summary>Says how to fix the folder, or returns an empty text.</summary>
        /// <param name="folder">The folder that users can't open.</param>
        /// <param name="installFolder">The folder for the other packages.</param>
        public static string GetClosedFolderProblem(string folder, string installFolder)
        {
            string problem = GetInstallFolderProblem(folder);
            if (problem.Length > 0) { return problem; }
            string closed = folder.TrimEnd('\\') + "\\";
            string open = installFolder.TrimEnd('\\') + "\\";
            // They have different permissions, and what is in a folder follows it.
            bool isInside = closed.StartsWith(open, StringComparison.OrdinalIgnoreCase)
                || open.StartsWith(closed, StringComparison.OrdinalIgnoreCase);
            return isInside ? "Use another folder than the one for the other packages, and not one inside it." : "";
        }

        /// <summary>Says how to fix the folder, or returns an empty text.</summary>
        public static string GetChecksumFolderProblem(string folder)
        {
            return folder.Length == 0 || Regex.IsMatch(folder, @"^([A-Za-z]:\\|\\\\[^\\]+\\[^\\]+)") ? ""
                : "Use the full path of the folder, or nothing for a folder in Packages.";
        }
    }
}
