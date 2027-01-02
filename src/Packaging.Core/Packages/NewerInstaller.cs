using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Packaging.Files;
using Packaging.Installers;

namespace Packaging.Packages
{
    /// <summary>A file that looks like a newer installer for a package.</summary>
    public sealed class NewerInstaller
    {
        // Numbers in a file name that say the platform, not the version.
        private const string Platform = "x64|x86|amd64|arm64|win32|win64|(?:64|32)-?bit";
        private const string Number = @"\d+(?:[._]\d+)*";

        private readonly Func<string, string, InstallerInfo> read;

        private NewerInstaller(Func<string, string, InstallerInfo> read) => this.read = read;

        public SavedPackage Package { get; private set; }
        /// <summary>The file, or its folder when the package was made from a folder.</summary>
        public string Path { get; private set; }
        /// <summary>The file that is named like the package's installer.</summary>
        internal string File { get; private set; }
        /// <summary>Empty when the file doesn't say.</summary>
        public string Version { get; private set; } = "";
        /// <summary>
        /// The SHA-256 of the file. Empty when it could not be read. For a folder it says too little: Adobe's MSI stays
        /// the same for years, and only the patch beside it changes. So compare the version too.
        /// </summary>
        internal string Hash { get; private set; } = "";
        /// <summary>Why the file could not be read. Empty when it could.</summary>
        public string Problem { get; private set; } = "";

        /// <summary>True when it was found in another folder, and Intake has the very same one.</summary>
        public bool IsInIntake { get; private set; }

        /// <summary>True when the package was made from a folder, so the whole folder is the installer.</summary>
        internal bool IsFolder => Path != File;

        /// <summary>
        /// Finds newer installers for every package: for the build in Generated, or else for the live version.
        /// </summary>
        public static IReadOnlyList<NewerInstaller> FindAll(PackagesFolder packages) => FindAll(packages, ReadFiles);

        /// <param name="packages">The Packages folder.</param>
        /// <param name="read">Reads a file, and the patches in its folder when that is given.</param>
        internal static IReadOnlyList<NewerInstaller> FindAll(PackagesFolder packages,
            Func<string, string, InstallerInfo> read)
        {
            IReadOnlyList<string> files = ListIntake(packages);
            return SavedPackage.ListNewest(packages)
                .SelectMany(saved => Find(saved, packages.Intake, files, read)).ToList();
        }

        /// <summary>The one to use for a package. One that can't be read comes last. Null when there is none.</summary>
        internal static NewerInstaller PickNewest(IEnumerable<NewerInstaller> found)
        {
            return found.OrderBy(installer => installer.Problem.Length > 0)
                .ThenByDescending(installer => VersionText.Parse(installer.Version)).FirstOrDefault();
        }

        /// <summary>Finds the newest installer in Intake for one package. Null when there is none.</summary>
        public static NewerInstaller FindNewest(PackagesFolder packages, SavedPackage saved)
        {
            return saved.Problem.Length > 0 ? null : PickNewest(Find(packages, saved));
        }

        /// <summary>Finds files in Intake named like the package's installer, with any version.</summary>
        public static IReadOnlyList<NewerInstaller> Find(PackagesFolder packages, SavedPackage saved)
        {
            return Find(saved, packages.Intake, ListIntake(packages), ReadFiles);
        }

        /// <summary>
        /// Finds newer installers in any other folder, such as the downloads. Looks in the folder and in the folders
        /// directly in it, and passes over those that this person may not open.
        /// </summary>
        public static IReadOnlyList<NewerInstaller> FindIn(PackagesFolder packages, string folder)
        {
            return FindIn(packages, folder, ReadFiles);
        }

        internal static IReadOnlyList<NewerInstaller> FindIn(PackagesFolder packages, string folder,
            Func<string, string, InstallerInfo> read)
        {
            List<string> files = FileStore.ListFilesIn(folder).ToList();
            foreach (string inner in FileStore.ListFolders(folder))
            {
                try
                {
                    files.AddRange(FileStore.ListFilesIn(FileStore.Combine(folder, inner))
                        .Select(name => FileStore.Combine(inner, name)));
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    // Nobody keeps installers in a folder that they can't open.
                }
            }
            List<NewerInstaller> found = SavedPackage.ListNewest(packages)
                .SelectMany(saved => Find(saved, folder, files, read)).ToList();
            foreach (NewerInstaller known in found) { known.IsInIntake = known.FindSame(packages) != null; }
            foreach (NewerInstaller loose in found.Where(entry => entry.IsFolder && IsSame(entry.Path, folder)))
            {
                // Else everything in the chosen folder would belong to it.
                loose.Path = loose.File;
                loose.Problem = "This package was made from a folder with several files. Put the new files in a folder "
                    + "of their own.";
            }
            return found;
        }

        /// <summary>The same installer, after it was moved.</summary>
        internal NewerInstaller MovedTo(string path)
        {
            return new NewerInstaller(read)
            {
                Package = Package, Path = path, Version = Version, Hash = Hash,
                Problem = Problem,
                File = IsFolder ? FileStore.Combine(path, System.IO.Path.GetFileName(File)) : path
            };
        }

        /// <summary>
        /// The installers of this package in Intake that make room for this one. Those with a newer version stay. A
        /// name without a number, such as setup.exe, says too little, so then only the package's own installer counts.
        /// A folder that can't be read stays too, because nobody knows how new it is.
        /// </summary>
        internal IReadOnlyList<string> FindOld(PackagesFolder packages)
        {
            bool hasNumber = GetPattern(Package.InstallerFile).Contains(Number);
            return ListAlike(packages)
                .Where(file => (hasNumber || FileStore.GetHash(file) == Package.InstallerHash) && !IsNewer(file))
                .ToList();
        }

        /// <summary>This very installer, when Intake has it already. Else null.</summary>
        internal NewerInstaller FindSame(PackagesFolder packages)
        {
            string file = ListAlike(packages).FirstOrDefault(alike => FileStore.GetHash(alike) == Hash
                && (!IsFolder || HasSamePatches(alike, packages.Intake)));
            return file == null ? null : MovedTo(IsFolder ? System.IO.Path.GetDirectoryName(file) : file);
        }

        private bool HasSamePatches(string file, string intake)
        {
            string folder = System.IO.Path.GetDirectoryName(file);
            if (IsSame(folder, intake)) { return false; }
            try { return read(file, folder).Version.Value == Version; }
            catch (Exception error) when (IsUnreadable(error)) { return false; }
        }

        /// <summary>True when the package was built from this very installer, with the same patches.</summary>
        internal bool IsIn(SavedPackage package)
        {
            return Hash.Length > 0 && Hash == package.InstallerHash
                && !(IsFolder && VersionText.Parse(Version) > VersionText.Parse(package.ListedVersion));
        }

        // Every file in Intake that is named like the package's installer, whatever its version.
        private IEnumerable<string> ListAlike(PackagesFolder packages)
        {
            var pattern = new Regex(GetPattern(Package.InstallerFile), RegexOptions.IgnoreCase);
            return ListIntake(packages).Where(file => pattern.IsMatch(System.IO.Path.GetFileName(file)))
                .Select(file => FileStore.Combine(packages.Intake, file));
        }

        private bool IsNewer(string file)
        {
            Version now = VersionText.Parse(Version);
            if (now == null) { return false; }
            string folder = IsFolder ? System.IO.Path.GetDirectoryName(file) : "";
            try { return VersionText.Parse(read(file, folder).Version.Value) > now; }
            catch (Exception error) when (IsUnreadable(error)) { return IsFolder; }
        }

        private static bool IsUnreadable(Exception error)
        {
            return error is InstallerException || error is IOException || error is UnauthorizedAccessException;
        }

        /// <summary>Reads one file. With its folder, the version is the one after the patches in it.</summary>
        private static InstallerInfo ReadFiles(string file, string folder)
        {
            if (folder.Length == 0) { return InstallerReader.Read(file); }
            using (Source source = new SourceInspector(new Unpacker(null)).Inspect(folder,
                System.IO.Path.GetFileName(file)))
            {
                source.Outer.Version = source.Version;
                return source.Outer;
            }
        }

        private static IReadOnlyList<string> ListIntake(PackagesFolder packages)
        {
            return FileStore.ListFiles(packages.Intake);
        }

        private static bool IsSame(string path, string other)
        {
            return path.TrimEnd('\\').Equals(other.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        private static IReadOnlyList<NewerInstaller> Find(SavedPackage saved, string folder,
            IReadOnlyList<string> files, Func<string, string, InstallerInfo> read)
        {
            if (saved.InstallerFile.Length == 0) { return new NewerInstaller[0]; }
            var pattern = new Regex(GetPattern(saved.InstallerFile), RegexOptions.IgnoreCase);
            return files.Where(file => pattern.IsMatch(System.IO.Path.GetFileName(file)))
                .Select(file => Read(saved, FileStore.Combine(folder, file), folder, read))
                .Where(found => found != null)
                .OrderByDescending(found => VersionText.Parse(found.Version)).ToList();
        }

        /// <summary>'app-1.2.3-x64.msi' becomes a pattern that also finds 'app-1.3-x64.msi'.</summary>
        internal static string GetPattern(string fileName)
        {
            IEnumerable<string> parts = Regex.Split(fileName, "(" + Platform + "|" + Number + ")",
                RegexOptions.IgnoreCase).Select(part =>
                Regex.IsMatch(part, "^" + Number + "$") ? Number : Regex.Escape(part));
            return "^" + string.Concat(parts) + "$";
        }

        /// <summary>Returns null for the installer that the package already has, and for an older one.</summary>
        private static NewerInstaller Read(SavedPackage saved, string file, string root,
            Func<string, string, InstallerInfo> read)
        {
            var found = new NewerInstaller(read) { Package = saved, Path = file, File = file };
            if (!saved.IsImported && FileStore.FolderExists(saved.SourcePath))
            {
                found.Path = System.IO.Path.GetDirectoryName(file);
            }
            try
            {
                // Loose in the folder that is searched, the files beside it have nothing to do with it.
                InstallerInfo info = read(file, found.IsFolder && !IsSame(found.Path, root) ? found.Path : "");
                found.Version = info.Version.Value;
                found.Hash = info.Sha256;
                // Choices from a file have no installer yet, so the same one is welcome.
                if (!saved.IsImported && found.IsIn(saved)) { return null; }
                Version old = VersionText.Parse(saved.ListedVersion);
                Version now = VersionText.Parse(info.Version.Value);
                return old != null && now != null && now < old ? null : found;
            }
            catch (Exception error) when (IsUnreadable(error))
            {
                // One file that is still being copied must not hide the others.
                found.Problem = error.Message;
                return found;
            }
        }
    }
}
