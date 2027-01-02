using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.InstallChanges
{
    /// <summary>A program that the install brought.</summary>
    internal sealed class NewProgram
    {
        public string Path { get; set; } = "";
        public string Version { get; set; } = "";
        public string Product { get; set; } = "";
    }

    /// <summary>
    /// What comes out of Windows Sandbox. Anything there could have written it, so it is only text to show.
    /// </summary>
    internal sealed class ChangeReport
    {
        public const string FileName = "Changes.json";
        private const long MostBytes = 64L * 1024 * 1024;
        private const int MostChanges = 100000;

        public int InstallCode { get; set; } = -1;
        /// <summary>Null when nobody asked for an uninstall.</summary>
        public int? UninstallCode { get; set; }
        public List<Change> Changes { get; set; } = new List<Change>();
        public List<NewProgram> Programs { get; set; } = new List<NewProgram>();
        /// <summary>How many things Windows changed by itself before the install.</summary>
        public int OwnChanges { get; set; }
        /// <summary>Folders and keys that could not be read.</summary>
        public List<string> Unreadable { get; set; } = new List<string>();
        /// <summary>How many changes are not in the list, because there were too many.</summary>
        public int Missing { get; set; }

        public bool IsInstalled => IsGood(InstallCode);

        // The codes of Windows Installer for success, with and without a restart.
        public static bool IsGood(int code) => new[] { 0, 1641, 1707, 3010 }.Contains(code);

        public void Write(string folder)
        {
            if (Changes.Count > MostChanges)
            {
                Missing = Changes.Count - MostChanges;
                Changes = Changes.Take(MostChanges).ToList();
            }
            FileStore.WriteText(Path.Combine(folder, FileName), JsonConvert.SerializeObject(this));
        }

        /// <exception cref="PackageException">It is missing or damaged.</exception>
        public static ChangeReport Read(string folder)
        {
            string file = Path.Combine(folder, FileName);
            if (!FileStore.FileExists(file)) { throw new PackageException("Windows Sandbox gave no list of changes."); }
            if (FileStore.GetSize(file) > MostBytes)
            {
                throw new PackageException("The list of changes is too large to be right.");
            }
            try
            {
                var report = JsonConvert.DeserializeObject<ChangeReport>(FileStore.ReadNewText(file));
                if (report?.Changes == null || report.Programs == null || report.Unreadable == null
                    || report.Changes.Any(change => change?.Path == null || change.Name == null || change.Text == null
                        || change.How == null)
                    || report.Programs.Any(program => program?.Path == null || program.Version == null
                        || program.Product == null))
                {
                    throw new JsonException("Something in it is missing.");
                }
                return report;
            }
            catch (JsonException error)
            {
                throw new PackageException("The list of changes from Windows Sandbox can't be read.", error);
            }
        }
    }
}
