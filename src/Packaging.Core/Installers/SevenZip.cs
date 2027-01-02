using System.IO;
using Microsoft.Win32;

namespace Packaging.Installers
{
    /// <summary>
    /// Finds 7-Zip on the packager's PC. It is optional, and is never shipped with the tool or a package.
    /// </summary>
    public static class SevenZip
    {
        /// <summary>Full path of 7z.exe, or null when 7-Zip is not installed for everyone on this PC.</summary>
        public static string FindInstalled()
        {
            // Only the part of the registry that needs administrator rights, because this program will be run.
            foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                using (RegistryKey key = machine.OpenSubKey(@"SOFTWARE\7-Zip"))
                {
                    if (!(key?.GetValue("Path") is string folder) || folder.Length == 0) { continue; }
                    string program = Path.Combine(folder, "7z.exe");
                    if (File.Exists(program)) { return program; }
                }
            }
            return null;
        }
    }
}
