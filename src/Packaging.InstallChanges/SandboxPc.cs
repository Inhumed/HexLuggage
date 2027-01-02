using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml.Linq;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.InstallChanges
{
    /// <summary>Windows Sandbox, from the inside. Never use it on a real PC, because it installs the package.</summary>
    internal sealed class SandboxPc : ISandboxPc
    {
        // The account that Windows Sandbox signs in with.
        private const string SandboxUser = "WDAGUtilityAccount";
        private const string TaskName = "Packager look";
        private static readonly TimeSpan pause = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan quietTime = TimeSpan.FromSeconds(20);
        private static readonly TimeSpan longestWait = TimeSpan.FromMinutes(5);

        private readonly HashSet<string> usualPrograms;
        private readonly string folder;
        private readonly string logs;

        public SandboxPc(string type, string name)
        {
            if (!IsHere) { throw new PackageException("This only runs in Windows Sandbox, because it installs apps."); }
            // The same folders as BMC.
            string root = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), "Install");
            folder = Path.Combine(root, type, name);
            logs = Path.Combine(root, "Logs", name);
            usualPrograms = new HashSet<string>(ListPrograms());
        }

        private static string OwnRoot => Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), "Packager");

        /// <summary>The sandbox's script runs as its user, and the package as SYSTEM in the same sandbox.</summary>
        internal static bool IsHere => Directory.Exists(Path.Combine(OwnRoot, "Job"))
            && (Environment.UserName == SandboxUser || Environment.UserName == "SYSTEM"
                || Environment.UserName == Environment.MachineName + "$");

        public void CopyPackage(string source) => FileStore.CopyFolder(source, folder);

        public void CopyLogs(string target)
        {
            if (Directory.Exists(logs)) { FileStore.CopyFolder(logs, target); }
        }

        public Look Look() => InstallChanges.Look.Take();

        public void LeaveAlone() => Thread.Sleep(TimeSpan.FromMinutes(1));

        public void WaitUntilQuiet()
        {
            // Programs that an installer starts, such as an updater, go on for a while. An app that stays open is no
            // work, so only a change in the list counts.
            var clock = Stopwatch.StartNew();
            TimeSpan since = clock.Elapsed;
            string last = "";
            while (clock.Elapsed - since < quietTime && clock.Elapsed < longestWait)
            {
                string now = string.Join("|", ListPrograms().Where(name => !usualPrograms.Contains(name)));
                if (now != last) { since = clock.Elapsed; }
                last = now;
                Thread.Sleep(pause);
            }
        }

        private static IEnumerable<string> ListPrograms()
        {
            Process[] all = Process.GetProcesses();
            List<string> names = all.Select(process => process.Id + " " + process.ProcessName)
                .OrderBy(name => name, StringComparer.Ordinal).ToList();
            foreach (Process process in all) { process.Dispose(); }
            return names;
        }

        public NewProgram Describe(string path)
        {
            try
            {
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
                return new NewProgram
                {
                    Path = path, Version = (info.ProductVersion ?? info.FileVersion ?? "").Trim(),
                    Product = (info.ProductName ?? "").Trim()
                };
            }
            // It can be gone again by now.
            catch (FileNotFoundException) { return null; }
        }

        public int Run(string action, bool isReal)
        {
            string answer = Path.Combine(OwnRoot, "Program", "ExitCode.txt");
            string task = Path.Combine(OwnRoot, "Program", "Task.xml");
            File.Delete(answer);
            MakeTask(Process.GetCurrentProcess().MainModule.FileName, string.Join(" ", new[]
            {
                Program.RunPackage, Path.Combine(folder, "Invoke-Package.ps1"), action, isReal ? "real" : "dry", answer
            }.Select(part => "\"" + part + "\""))).Save(task);
            StartTool("/create /tn \"" + TaskName + "\" /xml \"" + task + "\" /ru SYSTEM /f");
            StartTool("/run /tn \"" + TaskName + "\"");
            // No time limit here: the package has its own, and the tool stops waiting at some point.
            while (!File.Exists(answer)) { Thread.Sleep(pause); }
            StartTool("/delete /tn \"" + TaskName + "\" /f");
            return int.Parse(File.ReadAllText(answer));
        }

        /// <summary>A task that also starts on battery. Windows' own way to make one without a file doesn't.</summary>
        internal static XDocument MakeTask(string program, string arguments)
        {
            XNamespace space = "http://schemas.microsoft.com/windows/2004/02/mit/task";
            return new XDocument(new XDeclaration("1.0", "UTF-16", null), new XElement(space + "Task",
                new XAttribute("version", "1.2"), new XElement(space + "Settings",
                    new XElement(space + "DisallowStartIfOnBatteries", "false"),
                    new XElement(space + "StopIfGoingOnBatteries", "false"),
                    new XElement(space + "ExecutionTimeLimit", "PT0S")),
                new XElement(space + "Actions", new XElement(space + "Exec", new XElement(space + "Command", program),
                    new XElement(space + "Arguments", arguments)))));
        }

        private static void StartTool(string arguments)
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
                StandardErrorEncoding = Encoding.Default
            };
            using (Process process = Process.Start(start))
            {
                string problem = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode == 0) { return; }
                throw new PackageException("Windows could not start the package as SYSTEM. " + problem.Trim());
            }
        }

        /// <summary>In the task, as SYSTEM: starts the package and writes down its exit code.</summary>
        public static void RunAsSystem(string script, string action, bool isReal, string answer)
        {
            if (!IsHere) { throw new PackageException("This only runs in Windows Sandbox, because it installs apps."); }
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0",
                "powershell.exe"), "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + script
                + "\" -Action " + action + (isReal ? " -Execute" : ""))
            {
                UseShellExecute = false, CreateNoWindow = true
            };
            int code;
            using (Process process = Process.Start(start))
            {
                process.WaitForExit();
                code = process.ExitCode;
            }
            // Another name first, so nobody reads half a number.
            File.WriteAllText(answer + ".new", code.ToString());
            File.Move(answer + ".new", answer);
        }
    }
}
