using System;
using System.Collections.Generic;
using System.Linq;

namespace Packaging.InstallChanges
{
    /// <summary>An app that Windows lists since the install.</summary>
    internal sealed class InstalledEntry
    {
        private const string Place = @"\CurrentVersion\Uninstall\";

        private InstalledEntry() { }

        public Change Source { get; private set; }
        public IReadOnlyList<Change> Parts { get; private set; }
        public string Name => Get("DisplayName");
        public string Version => Get("DisplayVersion");
        public string Publisher => Get("Publisher");
        public string Folder => Get("InstallLocation").Trim('"').TrimEnd('\\');
        /// <summary>The program that has the app's icon. Empty when the icon is in something else.</summary>
        public string Program
        {
            get
            {
                // Such as "%ProgramFiles%\Sample\app.exe",0
                string path = Get("DisplayIcon").Split(',')[0].Trim().Trim('"');
                return path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? path : "";
            }
        }

        private string Get(string name) => Parts.FirstOrDefault(part =>
            part.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Text.Trim() ?? "";

        public static IReadOnlyList<InstalledEntry> List(ChangeReport report)
        {
            List<Change> all = report.Changes.Where(change => change.IsRegistry && change.Path.IndexOf(Place,
                StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            return all.Where(change => change.IsFolder && change.How == Change.New).Select(key => new InstalledEntry
            {
                Source = key,
                Parts = all.Where(change => change.Path.Equals(key.Path, StringComparison.OrdinalIgnoreCase)).ToList()
                // Windows hides an entry without a name, and parts of a larger app.
            }).Where(app => app.Name.Length > 0 && app.Get("SystemComponent") != "1").ToList();
        }

        /// <summary>
        /// The app's own program: the one with the icon, or else the one in its folder with the same version as the
        /// app. Null when that is not clear.
        /// </summary>
        public NewProgram FindProgram(IReadOnlyList<NewProgram> programs)
        {
            NewProgram icon = programs.FirstOrDefault(program => program.Path.Equals(Program,
                StringComparison.OrdinalIgnoreCase) && !IsHelper(program.Path));
            if (icon != null || Folder.Length == 0) { return icon; }
            List<NewProgram> same = programs.Where(program => Finding.IsIn(program.Path, Folder)
                && !IsHelper(program.Path) && program.Version.Length > 0 && program.Version == Version).ToList();
            return same.Count == 1 ? same[0] : null;
        }

        private static bool IsHelper(string path)
        {
            string name = System.IO.Path.GetFileName(path);
            return new[] { "unins", "update", "setup", "install", "crash", "helper" }.Any(word =>
                name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }
}
