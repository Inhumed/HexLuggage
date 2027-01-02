using System;
using System.IO;
using System.Threading;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Preparer
{
    /// <summary>
    /// Reads files the way the tool does. Only a download runs a program, and never on this PC. Tests replace what
    /// needs Windows Installer or Windows Sandbox.
    /// </summary>
    internal class InstallerFiles
    {
        public virtual Signature ReadSignature(string path) => Signature.Read(path);

        public virtual InstallerInfo ReadInstaller(string path) => InstallerReader.Read(path);

        public virtual StorePackage ReadStorePackage(string path) => StorePackage.Read(path);

        public virtual MsiPatchInfo ReadPatch(string path) => MsiFile.ReadPatch(path);

        /// <returns>False when parts could not be read.</returns>
        public virtual bool Unpack(string file, string folder)
        {
            // Windows opens these by itself, so 7-Zip is not needed.
            if (RuleRun.IsZip(file)) { return ArchiveFile.TryUnpackZip(file, folder); }
            return new Unpacker(SevenZip.FindInstalled()).Unpack(file, folder) == UnpackResult.Fully;
        }

        /// <summary>Why no program can download its files now. Empty when it can.</summary>
        public virtual string GetDownloadProblem() => SandboxRun.GetProblem();

        /// <summary>Lets the maker's program download its files, inside Windows Sandbox.</summary>
        public virtual void Download(string program, string arguments, int minutes, string folder)
        {
            new SandboxRun(AppDomain.CurrentDomain.BaseDirectory, Path.Combine(UserSettings.DefaultFolder, "Sandbox"))
                .Download(program, arguments, folder, TimeSpan.FromMinutes(minutes), CancellationToken.None);
        }
    }
}
