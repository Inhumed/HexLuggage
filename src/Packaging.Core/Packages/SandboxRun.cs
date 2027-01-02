using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;

namespace Packaging.Packages
{
    /// <summary>One action of a tested package.</summary>
    public sealed class SandboxStep
    {
        public string Title { get; set; } = "";
        public int ExitCode { get; set; }
        /// <summary>The exit codes that would have been right.</summary>
        public string Expected { get; set; } = "";
        public bool Passed { get; set; }
        public int Seconds { get; set; }
    }

    /// <summary>An app that Windows lists since the install.</summary>
    public sealed class SandboxApp
    {
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public string Publisher { get; set; } = "";
    }

    /// <summary>What an installer answered to one argument, such as /?.</summary>
    public sealed class HelpAnswer
    {
        public string Argument { get; set; } = "";
        public string Text { get; set; } = "";
        /// <summary>False when the text names no arguments, so it is probably something else.</summary>
        public bool IsHelp { get; set; }
    }

    /// <summary>What came out of Windows Sandbox.</summary>
    public sealed class SandboxResult
    {
        /// <summary>Why the job could not be done. Empty when it was.</summary>
        public string Error { get; set; } = "";
        public IReadOnlyList<SandboxStep> Steps { get; set; } = new SandboxStep[0];
        public IReadOnlyList<SandboxApp> Apps { get; set; } = new SandboxApp[0];
        public IReadOnlyList<HelpAnswer> Tries { get; set; } = new HelpAnswer[0];
        /// <summary>The folder with the logs of the package.</summary>
        [JsonIgnore]
        public string Folder { get; set; } = "";
    }

    /// <summary>
    /// Runs a job in Windows Sandbox, a copy of Windows that forgets everything when it is closed. The sandbox can
    /// read the package or the installer and write one folder with results. It has no clipboard, and no network unless
    /// a maker's program has to download its files, or a person allowed it for an installer that does the same.
    /// </summary>
    public sealed class SandboxRun
    {
        /// <summary>Where Windows keeps it, when the feature is on.</summary>
        private const string ProgramName = "WindowsSandbox.exe";
        private const string ScriptName = "Invoke-SandboxJob.ps1";
        private const string SettingsName = "Packager.wsb";
        // What an unknown installer writes is not trusted, so it can't fill the memory either.
        private const int MostResultBytes = 4 * 1024 * 1024;

        private readonly string own;
        private readonly string work;

        /// <param name="toolFolder">The folder of the tool. Its folder Sandbox has the script and the settings.</param>
        /// <param name="workFolder">A folder for one run at a time. Each run empties it first.</param>
        public SandboxRun(string toolFolder, string workFolder)
        {
            own = Path.Combine(toolFolder, "Sandbox");
            work = workFolder;
        }

        private static string Program => Path.Combine(Environment.SystemDirectory, ProgramName);

        /// <summary>Says how to make Windows Sandbox ready, or returns an empty text.</summary>
        public static string GetProblem()
        {
            if (!File.Exists(Program))
            {
                return "Windows Sandbox is not on this PC. An administrator turns it on under \"Turn Windows features "
                    + "on or off\", and the PC restarts once. Windows Home doesn't have it.";
            }
            return IsOpen() ? "Windows Sandbox is open, and Windows allows only one at a time. Close its window first."
                : "";
        }

        // Newer versions of Windows show it in another program than older ones.
        private static bool IsOpen()
        {
            Process[] open = Process.GetProcessesByName("WindowsSandboxClient")
                .Concat(Process.GetProcessesByName("WindowsSandboxRemoteSession")).ToArray();
            foreach (Process process in open) { process.Dispose(); }
            return open.Length > 0;
        }

        /// <summary>Installs, detects and removes a package. The sandbox stays open after it.</summary>
        public SandboxResult TestPackage(SavedPackage package, string packageFolder, CancellationToken stop)
        {
            var job = new JObject
            {
                ["kind"] = "Test", ["type"] = package.Type, ["name"] = package.Name,
                ["actions"] = new JArray(package.Actions)
            };
            // Before and after the installer, the wrapper and Windows need time too.
            int minutes = 15 + 3 * package.Steps.Sum(step => (int?)step["timeoutMinutes"] ?? 0);
            return Run(job, packageFolder, IsOnThisPc(packageFolder), TimeSpan.FromMinutes(minutes), stop);
        }

        /// <summary>Asks an installer for its help. It never runs on this PC itself.</summary>
        public SandboxResult ReadHelp(string installer, CancellationToken stop)
        {
            // Only this file, because the folder can hold anything.
            string folder = Path.Combine(work, "Installer");
            Empty();
            FileStore.CopyFile(installer, Path.Combine(folder, Path.GetFileName(installer)));
            var job = new JObject { ["kind"] = "Help", ["installer"] = Path.GetFileName(installer) };
            return Run(job, folder, true, TimeSpan.FromMinutes(10), stop);
        }

        /// <summary>
        /// Starts a maker's program that downloads its own files. This is the only job with a network, so the caller
        /// checks first who signed the program.
        /// </summary>
        /// <param name="program">
        /// The maker's program. When it is in the target folder, it is started there, with the files beside it.
        /// </param>
        /// <param name="arguments">Its arguments. {folder} stands for the place that the files go to.</param>
        /// <param name="target">The folder on this PC that gets the files. New ones replace the old.</param>
        /// <param name="limit">How long to wait.</param>
        /// <param name="stop">Ends the waiting.</param>
        public void Download(string program, string arguments, string target, TimeSpan limit, CancellationToken stop)
        {
            string folder = Path.Combine(work, "Installer");
            Empty();
            FileStore.CopyFile(program, Path.Combine(folder, Path.GetFileName(program)));
            var job = new JObject
            {
                ["kind"] = "Download", ["installer"] = Path.GetFileName(program), ["arguments"] = arguments,
                ["isInFiles"] = Path.GetDirectoryName(LongPath.Extend(program)).Equals(
                    LongPath.Extend(target).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            };
            SandboxResult result = Run(job, folder, true, limit, stop, target);
            if (result.Error.Length > 0) { throw new PackageException(result.Error); }
            string link = FindLink(target);
            if (link.Length == 0) { return; }
            throw new PackageException("The download has a link to another place, so it is not used: " + link);
        }

        /// <summary>Lets a program of ours work with a package inside Windows Sandbox, which closes after it.</summary>
        /// <param name="program">
        /// The program. Everything in its folder goes along. It gets three arguments: the file Job.json, the folder with
        /// the package, and the folder for its results.
        /// </param>
        /// <param name="work">What it has to do. It is "work" in Job.json.</param>
        /// <param name="packageFolder">The built package.</param>
        /// <param name="hasNetwork">Lets the whole sandbox go online. Only after a person allowed it.</param>
        /// <param name="limit">How long to wait.</param>
        /// <param name="stop">Ends the waiting.</param>
        /// <returns>The folder with the results. The next run empties it.</returns>
        public string RunProgram(string program, JObject work, string packageFolder, bool hasNetwork, TimeSpan limit,
            CancellationToken stop)
        {
            var job = new JObject
            {
                ["kind"] = "Program", ["program"] = Path.GetFileName(program), ["work"] = work
            };
            SandboxResult result = Run(job, packageFolder, IsOnThisPc(packageFolder), limit, stop,
                hasNetwork: hasNetwork, programs: Path.GetDirectoryName(program));
            if (result.Error.Length > 0) { throw new PackageException(result.Error); }
            return result.Folder;
        }

        /// <summary>
        /// Finds a link in a folder, without following it. A program in the sandbox could leave one, and reading or
        /// deleting through it would reach files of this PC.
        /// </summary>
        internal static string FindLink(string folder)
        {
            foreach (string path in Directory.EnumerateFileSystemEntries(LongPath.Extend(folder)))
            {
                FileAttributes kind = File.GetAttributes(path);
                if (kind.HasFlag(FileAttributes.ReparsePoint)) { return LongPath.Shorten(path); }
                string inner = kind.HasFlag(FileAttributes.Directory) ? FindLink(path) : "";
                if (inner.Length > 0) { return inner; }
            }
            return "";
        }

        /// <summary>Windows Sandbox can only open folders on a drive of this PC.</summary>
        private static bool IsOnThisPc(string folder)
        {
            string root = Path.GetPathRoot(LongPath.Shorten(LongPath.Extend(folder)));
            return root.Length <= 3 && new DriveInfo(root).DriveType == DriveType.Fixed;
        }

        private void Empty()
        {
            if (!FileStore.FolderExists(work)) { return; }
            // An unknown installer may have left a link to a folder outside. Only the link is removed.
            try { FileStore.DeleteFolder(work); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                throw new PackageException("The last test can't be cleaned up. Close Windows Sandbox and try again: "
                    + work, error);
            }
        }

        private SandboxResult Run(JObject job, string input, bool canShare, TimeSpan limit, CancellationToken stop,
            string files = null, bool hasNetwork = false, string programs = null)
        {
            string problem = GetProblem();
            if (problem.Length > 0) { throw new PackageException(problem); }
            if (!input.StartsWith(work, StringComparison.OrdinalIgnoreCase)) { Empty(); }
            if (!canShare)
            {
                string copy = Path.Combine(work, "Package");
                FileStore.CopyFolder(input, copy);
                input = copy;
            }
            string jobs = Path.Combine(work, "Job");
            string results = Path.Combine(work, "Result");
            FileStore.CopyFile(Path.Combine(own, ScriptName), Path.Combine(jobs, ScriptName));
            FileStore.WriteText(Path.Combine(jobs, "Job.json"), job.ToString());
            if (programs != null) { FileStore.CopyFolder(programs, Path.Combine(jobs, "Program")); }
            FileStore.CreateFolder(results);
            string settings = Path.Combine(work, SettingsName);
            XElement template = XElement.Parse(FileStore.ReadText(Path.Combine(own, SettingsName)));
            FileStore.WriteText(settings, FillSettings(template, jobs, input, results, files,
                hasNetwork).ToString());
            var start = new ProcessStartInfo(Program, "\"" + settings + "\"") { UseShellExecute = false };
            Process.Start(start)?.Dispose();
            return Wait(Path.Combine(results, "Result.json"), limit, stop);
        }

        /// <summary>
        /// Fills the folders of this PC in the settings file for Windows Sandbox. Microsoft describes that file under
        /// "Use and configure Windows Sandbox".
        /// </summary>
        /// <param name="settings">The settings that come with the tool.</param>
        /// <param name="jobs">The script and what it has to do.</param>
        /// <param name="input">What it works on.</param>
        /// <param name="results">Gets the result.</param>
        /// <param name="files">Gets the files of a download. Null for any other job.</param>
        /// <param name="hasNetwork">Turns the network on. A download always has it.</param>
        internal static XElement FillSettings(XElement settings, string jobs, string input, string results,
            string files = null, bool hasNetwork = false)
        {
            var folders = new Dictionary<string, string>
            {
                ["Job"] = jobs, ["Input"] = input, ["Result"] = results
            };
            string inside = "";
            foreach (XElement shared in settings.Descendants("MappedFolder"))
            {
                inside = (string)shared.Element("SandboxFolder");
                shared.Element("HostFolder").Value = folders[inside.Split('\\').Last()];
            }
            if (files != null || hasNetwork) { settings.Element("Networking").Value = "Enable"; }
            if (files == null) { return settings; }
            // Beside the other folders in the Sandbox.
            inside = inside.Substring(0, inside.LastIndexOf('\\') + 1) + "Files";
            settings.Element("MappedFolders").Add(new XElement("MappedFolder", new XElement("HostFolder", files),
                new XElement("SandboxFolder", inside), new XElement("ReadOnly", "false")));
            return settings;
        }

        private static SandboxResult Wait(string file, TimeSpan limit, CancellationToken stop)
        {
            var clock = Stopwatch.StartNew();
            bool wasOpen = false;
            while (!File.Exists(file))
            {
                stop.ThrowIfCancellationRequested();
                if (clock.Elapsed > limit)
                {
                    throw new PackageException("Windows Sandbox gave no answer within " + (int)limit.TotalMinutes
                        + " minutes. Look in its window to see what it is waiting for, then close it.");
                }
                Thread.Sleep(1000);
                bool isOpen = IsOpen();
                // The result can come in the last moment before it closes.
                if (wasOpen && !isOpen && !File.Exists(file))
                {
                    throw new PackageException("Windows Sandbox was closed before it was done.");
                }
                wasOpen |= isOpen;
            }
            return ReadResult(file);
        }

        internal static SandboxResult ReadResult(string file)
        {
            if (FileStore.GetSize(file) > MostResultBytes)
            {
                throw new PackageException("The result from Windows Sandbox is too large to be right.");
            }
            try
            {
                SandboxResult result = JsonConvert.DeserializeObject<SandboxResult>(FileStore.ReadNewText(file));
                if (result == null) { throw new JsonException("It is empty."); }
                result.Folder = Path.GetDirectoryName(file);
                return result;
            }
            catch (JsonException error)
            {
                throw new PackageException("The result from Windows Sandbox can't be read.", error);
            }
        }
    }
}
