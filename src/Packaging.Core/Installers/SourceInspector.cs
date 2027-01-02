using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Installers
{
    /// <summary>
    /// Finds the real package in a chosen file or folder. Nothing that belongs to the installer is ever run.
    /// </summary>
    public sealed class SourceInspector
    {
        private const int DeepestLevel = 3;

        private const string NothingFound = "No MSI was found in the EXE, but parts of it could not be read. "
            + "If it is an installer, 7-Zip on this PC lets the tool look further. If you know that the EXE holds an "
            + "MSI, extract it and choose that MSI, or its folder.";
        private const string MoreMayBeHidden = "Parts of the EXE may be compressed and were not read. If it "
            + "installs more than this, such as a patch, the real version is higher. Then run the EXE instead, and "
            + "enter that version.";

        private readonly Unpacker unpacker;
        private CancellationToken stop;

        public SourceInspector(Unpacker unpacker)
        {
            this.unpacker = unpacker;
        }

        /// <param name="path">A file, or a folder that holds an installer and its other files.</param>
        /// <param name="mainFile">The file in the folder that starts the install. Empty to find it.</param>
        /// <param name="stop">Stops between two files.</param>
        public Source Inspect(string path, string mainFile = "", CancellationToken stop = default(CancellationToken))
        {
            this.stop = stop;
            var source = new Source();
            try
            {
                if (FileStore.FolderExists(path)) { InspectFolder(source, path, mainFile); }
                else { InspectFile(source, path); }
                AddVersion(source);
                return source;
            }
            catch
            {
                source.Dispose();
                throw;
            }
        }

        private static void InspectFolder(Source source, string folder, string mainFile)
        {
            IReadOnlyList<string> files = FileStore.ListFiles(folder);
            string iniPath = files.FirstOrDefault(SetupIni.IsName);
            SetupIni ini = iniPath == null ? null : SetupIni.Read(FileStore.Combine(folder, iniPath));
            string beside = iniPath == null ? "" : Path.GetDirectoryName(iniPath);
            string Locate(string name) => FindName(files, Path.Combine(beside, name));

            PreparedInstaller prepared = PreparedInstaller.TryRead(folder);
            string main = mainFile.Length > 0 ? FindName(files, mainFile) : null;
            if (mainFile.Length > 0 && main == null)
            {
                throw new InstallerException("The folder has no file " + mainFile);
            }
            if (main == null && ini != null && ini.Msi.Length > 0) { main = Locate(ini.Msi); }
            if (main == null && prepared != null)
            {
                main = FindName(files, prepared.Main) ?? throw new InstallerException(PreparedInstaller.FileName
                    + " names " + prepared.Main + ", which is not in the folder.");
            }
            main = main ?? FindOnlyInstaller(files);

            source.Folder = folder;
            source.MainName = main;
            source.Files = files;
            source.Installers = files.Where(file => HasEnding(file, ".msi") || HasEnding(file, ".exe")).ToList();
            source.Outer = source.Main = source.Facts = InstallerReader.Read(FileStore.Combine(folder, main));
            // Another file that somebody chose is not what the rule was about.
            if (prepared != null && main.Equals(prepared.Main, StringComparison.OrdinalIgnoreCase))
            {
                prepared.AddTo(source.Main);
            }
            if (source.Main.Kind != InstallerKind.Msi) { return; }
            source.AllTransforms = files.Where(file => HasEnding(file, ".mst")).ToList();
            if (ini != null && ini.Msi.Length > 0)
            {
                source.Notes.Add("setup.ini names " + ini.Msi + " as the real package.");
                source.Patches = ini.Patches.Select(name => Require(Locate(name), name)).ToList();
                source.Transforms = ini.Transforms.Select(name => Require(Locate(name), name)).ToList();
                return;
            }
            AddMatchingPatches(source, files);
        }

        private static bool HasEnding(string file, string ending)
        {
            return file.EndsWith(ending, StringComparison.OrdinalIgnoreCase);
        }

        private static string FindName(IEnumerable<string> files, string name)
        {
            return files.FirstOrDefault(file => file.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        private static string Require(string found, string name)
        {
            return found ?? throw new InstallerException("setup.ini names " + name + ", which is not in the folder.");
        }

        private static string FindOnlyInstaller(IReadOnlyList<string> files)
        {
            // One program at the top with several MSI files below it installs those, as Visual Studio's does.
            List<string> top = files.Where(file => Path.GetDirectoryName(file).Length == 0
                && (HasEnding(file, ".msi") || HasEnding(file, ".exe"))).ToList();
            foreach (string extension in new[] { ".msi", ".exe" })
            {
                List<string> matches = files.Where(file => HasEnding(file, extension)).ToList();
                if (matches.Count == 1) { return matches[0]; }
                if (matches.Count > 1 && top.Count == 1) { return top[0]; }
                if (matches.Count > 1)
                {
                    // The one that starts the install is mostly at the top, and there can be hundreds below.
                    List<string> choices = top.Count > 0 ? top.Concat(matches).Distinct().ToList() : matches;
                    throw new InstallerException("The folder has more than one " + extension
                        + " file. Say which one starts the install: " + string.Join(", ", choices.Take(10)))
                    {
                        Choices = choices
                    };
                }
            }
            throw new InstallerException("The folder has no MSI or EXE.");
        }

        private static void AddMatchingPatches(Source source, IEnumerable<string> files)
        {
            var patches = new List<string>();
            foreach (string file in files)
            {
                if (HasEnding(file, ".mst"))
                {
                    source.Notes.Add("The folder has the transform " + file + ". You choose whether it is used.");
                }
                if (!HasEnding(file, ".msp")) { continue; }
                MsiPatchInfo patch = MsiFile.ReadPatch(FileStore.Combine(source.Folder, file));
                if (patch.ProductCodes.Contains(source.Main.ProductCode)) { patches.Add(file); }
                else { source.Notes.Add("The patch " + file + " is for another product, so it is not used."); }
            }
            source.Patches = patches;
        }

        private void InspectFile(Source source, string path)
        {
            if (HasEnding(path, ".msp"))
            {
                throw new InstallerException(Path.GetFileName(path) + " is a patch, which only works together with its "
                    + "MSI. Put both in one folder, and choose that folder.");
            }
            source.Outer = source.Main = source.Facts = InstallerReader.Read(path);
            if (source.Outer.Kind == InstallerKind.Msi)
            {
                return;
            }
            if (!Regex.IsMatch(source.Outer.FileName, @"\.exe$", RegexOptions.IgnoreCase))
            {
                throw new InstallerException(source.Outer.FileName + " is not an MSI or an EXE.");
            }
            string ini = Path.Combine(Path.GetDirectoryName(source.Outer.Path) ?? "", "setup.ini");
            if (FileStore.FileExists(ini))
            {
                source.Notes.Add("There is a setup.ini beside this file. Choose the folder to use what it names.");
            }
            LookInside(source);
        }

        private void LookInside(Source source)
        {
            source.TemporaryFolder = Path.Combine(Path.GetTempPath(), "packager-" + Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(source.TemporaryFolder, "1");
            var found = new List<InstallerInfo>();
            bool isAllRead = Unpack(source.Outer.Path, folder, 1, found);
            source.Inner = found;
            source.Outer.BundlePackageCount = Unpacker.ReadBundlePackages(folder).Count;
            if (found.Count > 0) { ChooseMain(source); }
            if (unpacker.HasUsedHelper) { source.Notes.Add("The 7-Zip on this PC was used to look inside."); }
            if (isAllRead) { return; }
            // Nobody looks for an MSI in a program that is known to have no installer.
            if (found.Count == 0 && ProgramLicense.Find(source) == null) { source.Notes.Add(NothingFound); }
            else if (source.RunsInnerMsi) { source.Notes.Add(MoreMayBeHidden); }
        }

        // Returns false when a part of the file, or of an installer in it, could not be read.
        private bool Unpack(string file, string folder, int level, List<InstallerInfo> found)
        {
            bool isAllRead = unpacker.Unpack(file, folder) == UnpackResult.Fully;
            foreach (string relative in FileStore.ListFiles(folder))
            {
                stop.ThrowIfCancellationRequested();
                string path = FileStore.Combine(folder, relative);
                InstallerInfo info = TryReadMsi(path);
                if (info != null) { found.Add(info); }
                else if (level < DeepestLevel && IsInstallerProgram(path))
                {
                    string next = Path.Combine(Path.GetDirectoryName(folder) ?? "",
                        level + 1 + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    isAllRead &= Unpack(path, next, level + 1, found);
                }
            }
            return isAllRead;
        }

        private static InstallerInfo TryReadMsi(string path)
        {
            // An MSI that is stored as a resource has lost its name, so the contents decide.
            if (Regex.IsMatch(path, @"\.(msp|mst)$", RegexOptions.IgnoreCase)) { return null; }
            if (!InstallerReader.IsCompoundFile(path)) { return null; }
            try
            {
                InstallerInfo info = InstallerReader.Read(path);
                return info.ProductCode.Length > 0 ? info : null;
            }
            catch (InstallerException)
            {
                // Other programs store their documents in the same kind of file.
                return null;
            }
        }

        private static bool IsInstallerProgram(string path)
        {
            if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { return false; }
            return InstallerReader.ReadKind(path) != InstallerKind.Unknown
                || Regex.IsMatch(Path.GetFileName(path), "setup|install", RegexOptions.IgnoreCase);
        }

        private static void ChooseMain(Source source)
        {
            InstallerKind kind = source.Outer.Kind;
            bool canBeOnlyPart = kind != InstallerKind.InnoSetup && kind != InstallerKind.Nsis
                && (kind != InstallerKind.WixBundle || source.Outer.BundlePackageCount == 1);
            InnerPackage package = canBeOnlyPart
                ? InnerPackage.Find(source.TemporaryFolder, source.Inner, MsiFile.ReadPatch) : null;
            if (package == null)
            {
                source.Notes.Add(source.Inner.Count == 1
                    ? "It holds an MSI, but installs more than that, so the EXE is run."
                    : "It holds " + source.Inner.Count + " MSI files, so the EXE is run.");
                return;
            }
            source.InnerPackage = package;
            source.Facts = package.Msi;
            source.Notes.AddRange(package.Notes);
            source.ChooseMain(runOuter: source.IsOuterSafer);
            if (package.Problem.Length == 0) { return; }
            source.Notes.Add(package.Problem + " The version " + package.Msi.Version.Value + " of the MSI may be too "
                + "low. Run the EXE, and enter the version that Windows lists after the install.");
        }

        private static void AddVersion(Source source)
        {
            source.Version = source.Facts.Version;
            // The patch counts also when the EXE is run, because the EXE installs it.
            string folder = source.InnerPackage?.Folder ?? source.Folder;
            foreach (string patch in source.InnerPackage?.Patches ?? source.Patches)
            {
                string updated = MsiFile.ReadPatch(FileStore.Combine(folder, patch)).UpdatedVersion;
                Version current = VersionText.Parse(source.Version.Value);
                if (updated.Length > 0 && (current == null || VersionText.Parse(updated) > current))
                {
                    source.Version = new Finding(updated, Certainty.Recognized, "the patch " + Path.GetFileName(patch));
                }
            }
        }
    }
}
