using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Packaging.InstallChanges
{
    /// <summary>The PC inside Windows Sandbox. Tests have their own.</summary>
    internal interface ISandboxPc
    {
        Look Look();
        /// <summary>Runs the package as SYSTEM, as BMC and Intune do, and returns its exit code.</summary>
        int Run(string action, bool isReal);
        /// <summary>Waits until no new program works any more.</summary>
        void WaitUntilQuiet();
        /// <summary>Windows gets this time alone, so what changes now is its own work.</summary>
        void LeaveAlone();
        /// <summary>Null when the file tells nothing about itself.</summary>
        NewProgram Describe(string path);
    }

    /// <summary>Inside Windows Sandbox: looks, installs, looks again, and the same for the uninstall.</summary>
    internal static class SandboxWork
    {
        private const int MostPrograms = 300;

        public static ChangeReport Do(ISandboxPc pc, bool uninstalls)
        {
            var report = new ChangeReport();
            pc.WaitUntilQuiet();
            Look first = pc.Look();
            // The first PowerShell and the first task as SYSTEM leave something behind too, and that isn't the app's.
            pc.Run("Detect", false);
            pc.LeaveAlone();
            Look before = pc.Look();
            HashSet<string> own = Change.ListNames(first, before);
            report.OwnChanges = own.Count;
            report.InstallCode = pc.Run("Install", true);
            if (!report.IsInstalled) { return report; }
            pc.WaitUntilQuiet();
            Look installed = pc.Look();
            report.Changes = Change.List(before, installed, own).ToList();
            report.Unreadable = installed.Unreadable.Distinct().ToList();
            report.Programs = report.Changes.Where(change => change.How == Change.New && !change.IsRegistry
                    && !change.IsFolder && change.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                .Take(MostPrograms).Select(change => pc.Describe(change.Path)).Where(program => program != null)
                .ToList();
            if (!uninstalls) { return report; }
            report.UninstallCode = pc.Run("Uninstall", true);
            pc.WaitUntilQuiet();
            MarkLeft(report, Change.List(before, pc.Look(), own));
            return report;
        }

        /// <summary>What is still different from before the install. The uninstall can add something too.</summary>
        private static void MarkLeft(ChangeReport report, IEnumerable<Change> left)
        {
            string GetName(Change change) => change.IsRegistry + change.Path + "|" + change.Name;
            Dictionary<string, Change> known = report.Changes.ToDictionary(GetName, StringComparer.OrdinalIgnoreCase);
            foreach (Change change in left)
            {
                if (known.TryGetValue(GetName(change), out Change same) && same.How == change.How)
                {
                    same.IsLeft = true;
                    continue;
                }
                change.IsLeft = true;
                report.Changes.Add(change);
            }
        }

        /// <summary>Called by the script in the sandbox.</summary>
        public static void Do(string jobFile, string packageFolder, string resultFolder)
        {
            var work = (JObject)JObject.Parse(File.ReadAllText(jobFile))["work"];
            var pc = new SandboxPc((string)work["type"], (string)work["name"]);
            pc.CopyPackage(packageFolder);
            try { Do(pc, (bool)work["uninstalls"]).Write(resultFolder); }
            finally { pc.CopyLogs(Path.Combine(resultFolder, "Logs")); }
        }
    }
}
