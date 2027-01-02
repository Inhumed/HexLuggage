using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Packaging.Files;

namespace Packaging.Installers
{
    /// <summary>How much of an installer could be read.</summary>
    public enum UnpackResult
    {
        /// <summary>Only what our own code and Windows can open. More can be hidden.</summary>
        Partly,
        Fully
    }

    /// <summary>
    /// Unpacks a copy of an installer without running it. Uses only our own code and Windows, unless the packager
    /// has 7-Zip as a helper. See docs/decisions/0006.
    /// </summary>
    public sealed class Unpacker
    {
        // 0 is success and 1 is a warning, such as a part that 7-Zip skipped.
        private const int LargestGoodCode = 1;

        private readonly string helper;

        /// <param name="helper">Full path of a 7z.exe on this PC, or null for none.</param>
        public Unpacker(string helper = null)
        {
            if (helper != null && !FileStore.FileExists(helper))
            {
                throw new InstallerException("There is no such unpacking program: " + helper);
            }
            this.helper = helper;
        }

        /// <summary>Whether 7-Zip opened anything.</summary>
        public bool HasUsedHelper { get; private set; }

        /// <summary>Puts everything it can find in a file in the folder.</summary>
        public UnpackResult Unpack(string file, string targetFolder)
        {
            FileStore.CreateFolder(targetFolder);
            using (ProgramFile program = ProgramFile.TryOpen(file))
            {
                WixBundle bundle = program == null ? null : WixBundle.TryRead(program);
                if (bundle != null && UnpackBundle(program, bundle, targetFolder)) { return UnpackResult.Fully; }
                if (bundle == null && helper != null)
                {
                    if (RunHelper(file, targetFolder)) { return UnpackResult.Fully; }
                    // Half an answer from the helper would only be confusing.
                    FileStore.DeleteFolder(targetFolder);
                    FileStore.CreateFolder(targetFolder);
                }
                if (program != null) { UnpackEmbedded(program, file, targetFolder); }
                return UnpackResult.Partly;
            }
        }

        private static void UnpackEmbedded(ProgramFile program, string file, string targetFolder)
        {
            int number = 0;
            foreach (EmbeddedFile part in EmbeddedFiles.Find(program))
            {
                // Each gets a folder of its own, because the files beside an MSI count as part of it.
                string folder = Path.Combine(targetFolder, "part" + ++number);
                FileStore.CreateFolder(folder);
                if (!TryUnpack(program, part, file, folder)) { FileStore.DeleteFolder(folder); }
            }
        }

        private static bool TryUnpack(ProgramFile program, EmbeddedFile part, string file, string folder)
        {
            if (part.Kind == EmbeddedKind.Cabinet) { return UnpackCabinet(program, part.Offset, part.Size, folder); }
            if (part.Kind == EmbeddedKind.Msi)
            {
                string name = Path.GetFileNameWithoutExtension(file) + ".msi";
                program.Extract(part.Offset, part.Size, Path.Combine(folder, name));
                return true;
            }
            string archive = folder + ".archive";
            program.Extract(part.Offset, part.Size, archive);
            bool isUnpacked = part.Kind == EmbeddedKind.Zip
                ? ArchiveFile.TryUnpackZip(archive, folder) : ArchiveFile.TryUnpackSevenZip(archive, folder);
            FileStore.DeleteFile(archive);
            return isUnpacked;
        }

        private static bool UnpackCabinet(ProgramFile program, long offset, long size, string folder)
        {
            string cabinet = folder + ".cab";
            program.Extract(offset, size, cabinet);
            bool isUnpacked = CabinetFile.TryUnpack(cabinet, folder);
            FileStore.DeleteFile(cabinet);
            return isUnpacked;
        }

        private static bool UnpackBundle(ProgramFile program, WixBundle bundle, string targetFolder)
        {
            for (int index = 0; index < bundle.Cabinets.Count; index++)
            {
                string folder = Path.Combine(targetFolder, index == 0 ? "bundle" : "files");
                Tuple<long, long> cabinet = bundle.Cabinets[index];
                if (!UnpackCabinet(program, cabinet.Item1, cabinet.Item2, folder)) { return false; }
            }
            RenameBundleFiles(targetFolder);
            return bundle.Cabinets.Count > 0;
        }

        // Inside the cabinet the files are called a0, a1 and so on.
        private static void RenameBundleFiles(string targetFolder)
        {
            foreach (BundlePackage package in ReadBundlePackages(targetFolder))
            {
                string stored = Path.Combine(targetFolder, "files", package.StoredName);
                string named = Path.Combine(targetFolder, "files", package.FileName);
                if (package.StoredName.Length == 0 || package.FileName.Length == 0) { continue; }
                if (File.Exists(stored) && !File.Exists(named)) { File.Move(stored, named); }
            }
        }

        /// <summary>The packages of an unpacked bundle. Empty for anything else.</summary>
        public static IReadOnlyList<BundlePackage> ReadBundlePackages(string unpackedFolder)
        {
            string manifest = Path.Combine(unpackedFolder, "bundle", "0");
            return File.Exists(manifest) ? WixBundle.ReadPackages(manifest) : Array.Empty<BundlePackage>();
        }

        private bool RunHelper(string file, string targetFolder)
        {
            // -p- keeps 7-Zip from asking for a password.
            string arguments = string.Format("x -y -bso0 -bsp0 -p- \"-o{0}\" -- \"{1}\"", targetFolder, file);
            bool isUnpacked = UnpackProgram.Run(helper, arguments) <= LargestGoodCode
                && Directory.EnumerateFileSystemEntries(targetFolder).Any();
            HasUsedHelper |= isUnpacked;
            return isUnpacked;
        }
    }
}
