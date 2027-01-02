using System;
using System.IO;
using System.IO.Compression;
using Packaging.Files;

namespace Packaging.Installers
{
    /// <summary>Unpacks ZIP files with .NET, and 7z files with the tar.exe that is part of Windows.</summary>
    internal static class ArchiveFile
    {
        /// <summary>Returns false when the file is damaged, has a password or is not safe.</summary>
        public static bool TryUnpackZip(string file, string targetFolder)
        {
            string root = Path.GetFullPath(targetFolder);
            try
            {
                using (ZipArchive archive = ZipFile.OpenRead(file))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        // An entry without a name is a folder.
                        if (entry.Name.Length == 0) { continue; }
                        string target = FileStore.GetSafeTarget(root, entry.FullName);
                        if (target == null) { return false; }
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        entry.ExtractToFile(target);
                    }
                }
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }

        /// <summary>Returns false when this version of Windows can't read it.</summary>
        public static bool TryUnpackSevenZip(string file, string targetFolder)
        {
            // A 32-bit program sees another System32 folder, which has no tar.exe.
            bool isRedirected = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess;
            string system = isRedirected
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Sysnative")
                : Environment.SystemDirectory;
            string tar = Path.Combine(system, "tar.exe");
            // By itself, tar.exe refuses names that lead out of the folder.
            return File.Exists(tar)
                && UnpackProgram.Run(tar, string.Format("-xf \"{0}\" -C \"{1}\"", file, targetFolder)) == 0;
        }
    }
}
