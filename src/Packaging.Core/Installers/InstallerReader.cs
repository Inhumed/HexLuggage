using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Packaging.Files;

namespace Packaging.Installers
{
    /// <summary>
    /// Recognizes an installer from the file itself and reads its name, version and publisher. Never runs it.
    /// </summary>
    public static class InstallerReader
    {
        internal static readonly byte[] CompoundFile = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };

        // Common names of the property that holds the install folder, used when the MSI has no folder page.
        private static readonly string[] FolderNames =
        {
            "INSTALLDIR", "INSTALLFOLDER", "INSTALLLOCATION", "APPLICATIONFOLDER", "APPDIR", "INSTALL_ROOT",
            "APPLICATIONROOTDIRECTORY"
        };

        public static InstallerInfo Read(string path)
        {
            if (!FileStore.FileExists(path)) { throw new InstallerException("There is no such file: " + path); }
            var info = new InstallerInfo
            {
                Path = LongPath.Shorten(LongPath.Extend(path)),
                FileName = Path.GetFileName(path),
                Sha256 = FileStore.GetHash(path),
                Signature = Signature.Read(path)
            };
            if (IsCompoundFile(path)) { ReadWindowsInstallerFile(info); }
            else { ReadProgram(info); }
            return info;
        }

        internal static bool IsCompoundFile(string path)
        {
            var start = new byte[CompoundFile.Length];
            using (Stream stream = FileStore.OpenRead(path))
            {
                return stream.Read(start, 0, start.Length) == start.Length && start.SequenceEqual(CompoundFile);
            }
        }

        private static void ReadWindowsInstallerFile(InstallerInfo info)
        {
            if (info.FileName.EndsWith(".msp", StringComparison.OrdinalIgnoreCase))
            {
                info.Kind = InstallerKind.MsiPatch;
                info.Version = Finding.From(MsiFile.ReadPatch(info.Path).UpdatedVersion, "the patch");
                return;
            }
            // A transform is only a list of changes to an MSI, so there is nothing to install in it.
            if (info.FileName.EndsWith(".mst", StringComparison.OrdinalIgnoreCase)) { return; }

            using (MsiFile msi = MsiFile.Open(info.Path))
            {
                IReadOnlyDictionary<string, string> properties = msi.GetProperties();
                string Get(string name) => properties.TryGetValue(name, out string value) ? value : "";
                info.Kind = InstallerKind.Msi;
                info.Name = Finding.From(Get("ProductName"), "the MSI");
                info.Version = Finding.From(Get("ProductVersion"), "the MSI");
                info.Publisher = Finding.From(Get("Manufacturer"), "the MSI");
                info.Architecture = Finding.From(msi.GetArchitecture(), "the MSI");
                info.ProductCode = Get("ProductCode").ToUpperInvariant();
                info.AllUsers = Get("ALLUSERS").Trim();
                info.InstallFolderProperty = FindFolderProperty(msi, properties);
                // A name that starts with # is inside the MSI.
                info.OutsideCabinets = msi.Query("Media", "Cabinet").Select(row => row[0])
                    .Where(name => name.Length > 0 && name[0] != '#').ToList();
            }
        }

        private static Finding FindFolderProperty(MsiFile msi, IReadOnlyDictionary<string, string> properties)
        {
            // The standard folder page of WiX names the property it changes.
            if (properties.TryGetValue("WIXUI_INSTALLDIR", out string fromPage))
            {
                return new Finding(fromPage, Certainty.Recognized, "the MSI's folder page");
            }
            var folders = new HashSet<string>(msi.Query("Directory", "Directory").Select(row => row[0]));
            string known = FolderNames.FirstOrDefault(folders.Contains);
            return known == null ? Finding.Missing : new Finding(known, Certainty.Suggested, "the MSI's folder list");
        }

        private static void ReadProgram(InstallerInfo info)
        {
            using (ProgramFile program = ProgramFile.TryOpen(info.Path))
            {
                if (program == null) { return; }
                ReadVersionInfo(info);
                info.Architecture = FindArchitecture(info.FileName, program);
                info.NeedsAdministrator = NeedsAdministrator(program);

                WixBundle bundle = WixBundle.TryRead(program);
                info.BundleId = bundle == null ? "" : bundle.BundleId;
                info.Kind = bundle == null ? FindKind(program) : InstallerKind.WixBundle;
            }
        }

        /// <summary>Only recognizes the kind of a program, without reading the rest.</summary>
        internal static InstallerKind ReadKind(string path)
        {
            using (ProgramFile program = ProgramFile.TryOpen(path))
            {
                if (program == null) { return InstallerKind.Unknown; }
                return WixBundle.TryRead(program) == null ? FindKind(program) : InstallerKind.WixBundle;
            }
        }

        // A program says in its manifest which rights it needs. An installer can hold other programs with one of their
        // own, so when there is more than one kind nothing is certain.
        private static bool NeedsAdministrator(ProgramFile program)
        {
            bool Asks(string level) => program.Contains("level=\"" + level + "\"")
                || program.Contains("level='" + level + "'");
            return Asks("requireAdministrator") && !Asks("asInvoker") && !Asks("highestAvailable");
        }

        private static InstallerKind FindKind(ProgramFile program)
        {
            // The start of the table that Inno Setup keeps in its own program part.
            if (program.Contains("rDlPtS")) { return InstallerKind.InnoSetup; }
            if (program.Contains("Nullsoft.NSIS.exehead") || program.AddedPartStartsWith("NullsoftInst"))
            {
                return InstallerKind.Nsis;
            }
            return program.Contains("InstallShield") ? InstallerKind.InstallShield : InstallerKind.Unknown;
        }

        private static void ReadVersionInfo(InstallerInfo info)
        {
            const string source = "the file's version information";
            FileVersionInfo version = FileVersionInfo.GetVersionInfo(info.Path);
            info.Name = Finding.From(version.ProductName, source);
            info.Publisher = Finding.From(version.CompanyName, source);
            info.Version = Finding.From(VersionText.Choose(version.ProductVersion, version.FileVersion), source);
        }

        private static Finding FindArchitecture(string fileName, ProgramFile program)
        {
            // The installer program is often 32-bit while the app is not, so its name says more about the app.
            const string source = "the file name";
            string name = fileName.ToLowerInvariant();
            if (Regex.IsMatch(name, @"arm64|aarch64")) { return new Finding("arm64", Certainty.Suggested, source); }
            if (Regex.IsMatch(name, @"x64|amd64|win64|64-?bit|x86_64"))
            {
                return new Finding("x64", Certainty.Suggested, source);
            }
            if (Regex.IsMatch(name, @"x86|win32|32-?bit"))
            {
                return new Finding("x86", Certainty.Suggested, source);
            }
            const ushort amd64 = 0x8664;
            const ushort arm64 = 0xAA64;
            if (program.Machine == amd64) { return new Finding("x64", Certainty.Suggested, "the installer program"); }
            if (program.Machine == arm64) { return new Finding("arm64", Certainty.Suggested, "the installer program"); }
            return Finding.Missing;
        }
    }
}
