using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Packaging.Files;

namespace Packaging.Installers
{
    /// <summary>
    /// The real package in an unpacked EXE: one MSI, with the patches and transforms that belong to it. An EXE for
    /// Adobe Acrobat, for example, holds an old MSI and a patch, and only the patch has the real version.
    /// </summary>
    internal sealed class InnerPackage
    {
        private readonly List<string> notes = new List<string>();
        private readonly Func<string, MsiPatchInfo> readPatch;
        private readonly string root;
        private readonly IReadOnlyList<string> files;

        private InnerPackage(string root, IReadOnlyList<string> files, Func<string, MsiPatchInfo> readPatch)
        {
            this.root = root;
            this.files = files;
            this.readPatch = readPatch;
        }

        public InstallerInfo Msi { get; private set; }
        /// <summary>Everything in this folder belongs to the MSI.</summary>
        public string Folder { get; private set; }
        /// <summary>In the order in which they are installed, as paths in Folder.</summary>
        public IReadOnlyList<string> Patches { get; private set; } = new string[0];
        public IReadOnlyList<string> Transforms { get; private set; } = new string[0];
        public IReadOnlyList<string> AllTransforms { get; private set; } = new string[0];
        /// <summary>True when a setup.ini says which MSI it is.</summary>
        public bool IsNamed { get; private set; }
        /// <summary>What is missing, so the MSI alone would install something else. Empty when nothing is.</summary>
        public string Problem { get; private set; } = "";
        public IReadOnlyList<string> Notes => notes;

        /// <summary>Finds the MSI that the EXE is about. Returns null when nothing says which one it is.</summary>
        /// <param name="root">The folder with everything that was unpacked.</param>
        /// <param name="found">Every MSI in it.</param>
        /// <param name="readPatch">Reads a patch. Throws an InstallerException for any other file.</param>
        public static InnerPackage Find(string root, IReadOnlyList<InstallerInfo> found,
            Func<string, MsiPatchInfo> readPatch)
        {
            var package = new InnerPackage(root, FileStore.ListFiles(root), readPatch);
            if (package.UseSetupIni(found)) { return package; }
            if (found.Count != 1) { return null; }
            package.Msi = found[0];
            package.Folder = Path.GetDirectoryName(found[0].Path);
            package.AddMatchingPatches();
            package.ListTransforms();
            return package;
        }

        private bool UseSetupIni(IReadOnlyList<InstallerInfo> found)
        {
            foreach (string file in files.Where(SetupIni.IsName))
            {
                SetupIni ini = SetupIni.Read(FileStore.Combine(root, file));
                if (ini.Msi.Length == 0) { continue; }
                string folder = GetFolder(file);
                Msi = found.FirstOrDefault(info => IsSame(info.Path, Path.Combine(folder, ini.Msi)));
                if (Msi == null) { continue; }
                Folder = folder;
                IsNamed = true;
                notes.Add("setup.ini in the EXE names " + ini.Msi + " as the real package.");
                Patches = Locate(ini.Patches, "patch");
                Transforms = Locate(ini.Transforms, "transform");
                foreach (string patch in Patches) { CheckPatch(patch); }
                ListTransforms();
                return true;
            }
            return false;
        }

        private string GetFolder(string file)
        {
            return Path.GetDirectoryName(LongPath.Shorten(LongPath.Extend(FileStore.Combine(root, file))));
        }

        private static bool IsSame(string path, string other)
        {
            return LongPath.Extend(path).Equals(LongPath.Extend(other), StringComparison.OrdinalIgnoreCase);
        }

        private IReadOnlyList<string> Locate(IEnumerable<string> names, string kind)
        {
            var located = new List<string>();
            IReadOnlyList<string> beside = FileStore.ListFiles(Folder);
            foreach (string name in names)
            {
                string file = beside.FirstOrDefault(one => one.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (file != null) { located.Add(file); }
                else { Problem = "setup.ini names the " + kind + " " + name + ", which was not found in the EXE."; }
            }
            return located;
        }

        private void CheckPatch(string patch)
        {
            try { readPatch(FileStore.Combine(Folder, patch)); }
            catch (InstallerException)
            {
                Problem = "The patch " + patch + " in the EXE can't be read.";
                Patches = Patches.Where(name => name != patch).ToList();
            }
        }

        /// <summary>Without a setup.ini, a patch belongs to the MSI when it names the same product.</summary>
        private void AddMatchingPatches()
        {
            var patches = new List<string>();
            foreach (string file in files)
            {
                string path = FileStore.Combine(root, file);
                string name = Path.GetFileName(file);
                bool isNamedPatch = file.EndsWith(".msp", StringComparison.OrdinalIgnoreCase);
                if (IsSame(path, Msi.Path) || !isNamedPatch && !MayBePatch(file, path)) { continue; }
                MsiPatchInfo patch;
                try { patch = readPatch(path); }
                catch (InstallerException)
                {
                    // Other programs store their documents in the same kind of file.
                    if (isNamedPatch) { Problem = "The patch " + name + " in the EXE can't be read."; }
                    continue;
                }
                if (patch.ProductCodes.Contains(Msi.ProductCode)) { patches.Add(PutBeside(path)); }
                else { notes.Add("The patch " + name + " is for another product, so it is not used."); }
            }
            Patches = patches;
        }

        private static bool MayBePatch(string file, string path)
        {
            // A patch that is stored as a resource has lost its name, so the contents decide.
            return !file.EndsWith(".mst", StringComparison.OrdinalIgnoreCase) && InstallerReader.IsCompoundFile(path);
        }

        /// <summary>The package only takes the MSI's own folder, so a patch from elsewhere is copied to it.</summary>
        private string PutBeside(string path)
        {
            string full = LongPath.Extend(path);
            string start = LongPath.Extend(Folder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            if (full.StartsWith(start, StringComparison.OrdinalIgnoreCase)) { return full.Substring(start.Length); }
            string wanted = Path.GetFileNameWithoutExtension(path);
            string name = wanted + ".msp";
            for (int number = 2; FileStore.FileExists(Path.Combine(Folder, name)); number++)
            {
                name = wanted + "-" + number + ".msp";
            }
            FileStore.CopyFile(path, Path.Combine(Folder, name));
            return name;
        }

        private void ListTransforms()
        {
            AllTransforms = FileStore.ListFiles(Folder)
                .Where(file => file.EndsWith(".mst", StringComparison.OrdinalIgnoreCase)).ToList();
        }
    }
}
