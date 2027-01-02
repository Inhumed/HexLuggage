using System;
using System.Collections.Generic;
using System.Linq;
using Packaging.Files;

namespace Packaging.Installers
{
    /// <summary>
    /// What the packager chose, and the real package that was found in it.
    /// </summary>
    public sealed class Source : IDisposable
    {
        private const string InnerIsRun = "It holds one MSI. The package runs that MSI instead of the EXE.";
        private const string NamedIsRun = "The package runs the MSI that setup.ini names, instead of the EXE.";
        private const string OuterIsRun = "You chose to run the EXE. The MSI inside is only used for its name, version "
            + "and product code.";
        private const string OthersMayGoFirst = "The EXE is run, because it holds other MSI files too, and one of them "
            + "may have to go first. The MSI that setup.ini names gives the name, version and product code.";

        /// <summary>The file that was chosen, or that starts the install in a chosen folder.</summary>
        public InstallerInfo Outer { get; set; }
        /// <summary>The MSI files found inside the outer file.</summary>
        public IReadOnlyList<InstallerInfo> Inner { get; set; } = Array.Empty<InstallerInfo>();
        /// <summary>The installer that the package should run: the outer file, or an MSI found inside it.</summary>
        public InstallerInfo Main { get; set; }
        /// <summary>The name, version and product code come from this one.</summary>
        public InstallerInfo Facts { get; set; }
        /// <summary>The app's name as the installer gives it.</summary>
        public Finding AppName => Facts.Name.Value.Length > 0 ? Facts.Name : Outer.Name;
        /// <summary>The version after any patch.</summary>
        public Finding Version { get; set; } = Finding.Missing;
        /// <summary>Everything in this folder belongs to the main installer. Empty when it is a single file.</summary>
        public string Folder { get; set; } = "";
        /// <summary>The patches that the package installs with the MSI, as paths in Folder.</summary>
        public IReadOnlyList<string> Patches { get; set; } = Array.Empty<string>();
        /// <summary>True when a patch raises the MSI's version, also when the EXE that is run brings it.</summary>
        internal bool HasPatch => Patches.Count > 0 || InnerPackage?.Patches.Count > 0;
        /// <summary>The transforms that setup.ini names.</summary>
        public IReadOnlyList<string> Transforms { get; set; } = Array.Empty<string>();
        /// <summary>Every transform in the folder. The packager can choose from them.</summary>
        public IReadOnlyList<string> AllTransforms { get; internal set; } = Array.Empty<string>();
        /// <summary>The path of the file that starts the install, inside Folder. Empty for a single file.</summary>
        public string MainName { get; internal set; } = "";
        /// <summary>Every file in the chosen folder. Empty for a single file.</summary>
        public IReadOnlyList<string> Files { get; internal set; } = Array.Empty<string>();

        /// <summary>Finds a file in the chosen folder. Returns its path as it is there, or null.</summary>
        public string FindFile(string name)
        {
            string wanted = name.Replace('/', '\\');
            return Files.FirstOrDefault(file => file.Equals(wanted, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The bytes of everything that the package will carry. 0 for facts without a file.</summary>
        internal long GetSize()
        {
            if (Folder.Length == 0) { return string.IsNullOrEmpty(Main.Path) ? 0 : FileStore.GetSize(Main.Path); }
            return FileStore.ListFiles(Folder).Sum(file => FileStore.GetSize(FileStore.Combine(Folder, file)));
        }

        /// <summary>Every MSI and EXE in the chosen folder. Empty when it is a single file.</summary>
        public IReadOnlyList<string> Installers { get; internal set; } = Array.Empty<string>();
        /// <summary>What the packager should know, in plain words.</summary>
        public List<string> Notes { get; } = new List<string>();

        internal string TemporaryFolder { get; set; }

        /// <summary>The MSI that the package can run instead of the EXE, with its patches. Or null.</summary>
        internal InnerPackage InnerPackage { get; set; }
        /// <summary>The MSI that the package can run instead of the EXE, or null.</summary>
        public InstallerInfo InnerMain => InnerPackage?.Msi;
        /// <summary>Why the MSI alone may install an older version. Empty when nothing is missing.</summary>
        public string InnerProblem => InnerPackage?.Problem ?? "";

        public bool RunsInnerMsi => !ReferenceEquals(Main, Outer);

        /// <summary>
        /// Runs the EXE, or the MSI that was found in it. The MSI always gives the name, version and product code.
        /// </summary>
        public void ChooseMain(bool runOuter)
        {
            if (InnerMain == null) { return; }
            Notes.RemoveAll(note => new[] { InnerIsRun, NamedIsRun, OuterIsRun, OthersMayGoFirst }.Contains(note));
            Notes.Insert(0, runOuter ? (IsOuterSafer && InnerProblem.Length == 0 ? OthersMayGoFirst : OuterIsRun)
                : Inner.Count == 1 ? InnerIsRun : NamedIsRun);
            Main = runOuter ? Outer : InnerMain;
            // The files beside the MSI may belong to it.
            Folder = runOuter ? "" : InnerPackage.Folder;
            Patches = runOuter ? Array.Empty<string>() : InnerPackage.Patches;
            Transforms = runOuter ? Array.Empty<string>() : InnerPackage.Transforms;
            AllTransforms = runOuter ? Array.Empty<string>() : InnerPackage.AllTransforms;
        }

        /// <summary>True when the EXE installs more than the MSI, or something that could not be read.</summary>
        public bool IsOuterSafer => Inner.Count > 1 || InnerProblem.Length > 0;

        public void Dispose()
        {
            if (TemporaryFolder != null) { FileStore.DeleteFolder(TemporaryFolder); }
            TemporaryFolder = null;
        }
    }
}
