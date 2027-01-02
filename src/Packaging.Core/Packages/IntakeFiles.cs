using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Packaging.Files;
using Packaging.Installers;

namespace Packaging.Packages
{
    /// <summary>Brings installers into Intake. The originals always stay where they are.</summary>
    public sealed class IntakeFiles
    {
        private const int LongestName = 60;
        private static readonly string[] Devices = { "CON", "PRN", "AUX", "NUL" };

        private readonly PackagesFolder packages;

        public IntakeFiles(PackagesFolder packages) => this.packages = packages;

        /// <summary>Why this can't be the name of a folder in Intake. Empty when it can.</summary>
        public string GetNameProblem(string name)
        {
            if (name.Trim().Length == 0) { return "Enter a name for the folder, such as Google.Chrome."; }
            bool isDevice = Devices.Contains(name.Split('.')[0].Trim(), StringComparer.OrdinalIgnoreCase);
            if (isDevice || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name != name.Trim(' ', '.')
                || name.Length > LongestName)
            {
                return "Windows can't use this as the name of a folder. Use letters, digits, dots and hyphens, "
                    + LongestName + " at most.";
            }
            string path = FileStore.Combine(packages.Intake, name);
            return FileStore.FolderExists(path) || FileStore.FileExists(path)
                ? "Intake already has this name. Nothing in it is overwritten, so choose another name." : "";
        }

        /// <summary>
        /// A name for the folder in Intake: of a folder its own, and of a file what it says about itself. Reads the
        /// whole file, which takes a while with a large one.
        /// </summary>
        public static string SuggestName(string path)
        {
            string plain = Path.GetFileNameWithoutExtension(path);
            if (FileStore.FolderExists(path)) { return Path.GetFileName(path); }
            try
            {
                InstallerInfo info = InstallerReader.Read(path);
                string name = PackageName.Suggest(info.Publisher.Value, info.Name.Value);
                return name.Length > 0 ? name : plain;
            }
            catch (Exception error) when (error is InstallerException || error is IOException
                || error is UnauthorizedAccessException)
            {
                // Copying it says what is wrong.
                return plain;
            }
        }

        /// <summary>Why this can't be copied to Intake. Empty when it can.</summary>
        public string GetSourceProblem(string path)
        {
            if (path.Length == 0) { return "Choose an installer or a folder."; }
            if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathRooted(path))
            {
                return "Enter the full path of a file or folder.";
            }
            if (FileStore.FileExists(path)) { return ""; }
            if (!FileStore.FolderExists(path)) { return "This is not there: " + path; }
            if (Path.GetPathRoot(path).TrimEnd('\\').Equals(path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                return "This is a whole drive. Choose a folder on it.";
            }
            // Copying a folder into itself would never end.
            if (IsInside(packages.Path, path)) { return "Your Packages folder is in this folder. Choose another one."; }
            return IsInside(path, packages.Intake) ? "This is in Intake already." : "";
        }

        /// <summary>Why the tool can't look for installers here. Empty when it can.</summary>
        public string GetSearchProblem(string folder)
        {
            if (folder.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || folder.Length == 0
                || !Path.IsPathRooted(folder) || !FileStore.FolderExists(folder))
            {
                return "Choose a folder that is there.";
            }
            return IsInside(folder, packages.Path) ? "This is in your Packages folder. For Intake, choose Find newer "
                + "installers in Intake in the Tools menu." : "";
        }

        /// <summary>Copies an installer or a whole folder to a new folder in Intake.</summary>
        /// <returns>The path of the installer, or of the folder.</returns>
        public string Add(string source, string name)
        {
            string added = "";
            packages.ChangeIntake(() =>
            {
                string problem = new[] { GetSourceProblem(source), GetNameProblem(name) }
                    .FirstOrDefault(text => text.Length > 0);
                if (problem != null) { throw new PackageException(problem); }
                string folder = FileStore.Combine(packages.Intake, name);
                bool isFile = FileStore.FileExists(source);
                added = isFile ? FileStore.Combine(folder, Path.GetFileName(source)) : folder;
                try { IntakeSwap.Copy(source, added); }
                catch (Exception error) when (isFile && (error is IOException || error is UnauthorizedAccessException))
                {
                    FileStore.DeleteFolder(folder);
                    throw;
                }
            });
            return added;
        }

        /// <summary>
        /// Copies a newer installer to Intake, and moves the older ones of its packages to Intake Replaced. When
        /// Intake has this very installer already, nothing changes and that one is used.
        /// </summary>
        /// <param name="found">What was found, with the same installer for each package.</param>
        /// <returns>The same, in Intake.</returns>
        public IReadOnlyList<NewerInstaller> Replace(IReadOnlyList<NewerInstaller> found)
        {
            NewerInstaller first = found[0];
            if (found.Any(entry => entry.Path != first.Path))
            {
                throw new ArgumentException("Every package needs the same installer.", nameof(found));
            }
            if (first.Problem.Length > 0) { throw new PackageException(first.Problem); }
            string problem = GetSourceProblem(first.Path);
            if (problem.Length > 0) { throw new PackageException(problem); }
            string added = "";
            NewerInstaller same = null;
            packages.ChangeIntake(() =>
            {
                same = first.FindSame(packages);
                if (same != null) { return; }
                string[] old = ListOld(found);
                string home = old.Length > 0 ? Path.GetDirectoryName(old[0]) : first.IsFolder ? "" : first.Package.Name;
                string name = Path.GetFileName(first.Path);
                added = home.Length == 0 ? name : home + "\\" + name;
                IntakeSwap.Make(packages, found.Select(entry => entry.Package).ToList(), first.Path, added, old);
            });
            string path = same == null ? FileStore.Combine(packages.Intake, added) : same.Path;
            return found.Select(entry => entry.MovedTo(path)).ToList();
        }

        // Paths inside Intake. A package that was made from a folder has its whole folder there.
        private string[] ListOld(IReadOnlyList<NewerInstaller> found)
        {
            int start = packages.Intake.Length + 1;
            string[] all = found.SelectMany(entry => entry.FindOld(packages).Select(file =>
            {
                string folder = Path.GetDirectoryName(file);
                return entry.IsFolder && folder.Length > start ? folder : file;
            })).Select(path => path.Substring(start)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            // What lies in one of the others goes with it.
            return all.Where(path => !all.Any(other => path != other
                && path.StartsWith(other + "\\", StringComparison.OrdinalIgnoreCase))).ToArray();
        }

        private static bool IsInside(string path, string folder)
        {
            string outer = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
            return (Path.GetFullPath(path).TrimEnd('\\') + "\\").StartsWith(outer, StringComparison.OrdinalIgnoreCase);
        }
    }
}
