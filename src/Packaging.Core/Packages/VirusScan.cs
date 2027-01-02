using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Files;

namespace Packaging.Packages
{
    /// <summary>What the packager's own antivirus said about the files of a package.</summary>
    public sealed class VirusScan
    {
        /// <summary>A published package was scanned within this time, because Defender learns new threats.</summary>
        private static readonly TimeSpan Validity = TimeSpan.FromDays(7);

        internal VirusScan(DateTime at, string version, string problem)
        {
            At = at;
            Version = version;
            Problem = problem;
        }

        public DateTime At { get; }
        /// <summary>Defender's version. Empty when nothing was scanned.</summary>
        public string Version { get; }
        /// <summary>Why nothing was scanned. Empty after a scan that found nothing.</summary>
        public string Problem { get; }
        public bool IsClean => Version.Length > 0;
        internal bool IsOld => !IsClean || At < DateTime.Now - Validity || At > DateTime.Now.AddDays(1);

        internal string Warning => IsClean ? ""
            : "Microsoft Defender didn't scan these files: " + Problem + " Decide whether you trust them.";

        /// <summary>For Definition.json. Without the problem, because that can hold a path on this PC.</summary>
        internal JObject Save()
        {
            return new JObject
            {
                ["at"] = At.ToString("s", CultureInfo.InvariantCulture), ["foundNothing"] = IsClean,
                ["version"] = Version
            };
        }

        /// <summary>
        /// Null for a package from before there was a scan, and for an entry that somebody damaged. Then it is scanned
        /// again.
        /// </summary>
        internal static VirusScan Read(JToken saved)
        {
            if (!(saved is JObject scan) || scan["at"]?.Type != JTokenType.Date
                || scan["foundNothing"]?.Type != JTokenType.Boolean || scan["version"]?.Type != JTokenType.String)
            {
                return null;
            }
            return new VirusScan((DateTime)scan["at"], (bool)scan["foundNothing"] ? (string)scan["version"] : "", "");
        }

        /// <summary>For the page that publishes a build.</summary>
        public static string Describe(VirusScan scan)
        {
            if (scan == null) { return "Not done yet. Publish does it first"; }
            string day = scan.At.ToString("d", CultureInfo.CurrentCulture);
            return !scan.IsClean ? "Not done on " + day + ". Publish tries again. Decide whether you trust the files"
                : "Nothing found on " + day + " by Microsoft Defender " + scan.Version
                    + (scan.IsOld ? ". Publish does it again first" : "");
        }
    }

    /// <summary>
    /// Has Microsoft Defender look at files, with its own command and on this PC only. Defender only reports. It
    /// changes and deletes nothing.
    /// </summary>
    public sealed class VirusScanner
    {
        // It needed two minutes for an installer of 766 MB.
        private const int TimeLimitMinutes = 60;
        // Its code for a threat, and also for a scan that went wrong.
        private const int ThreatOrError = 2;
        // Such as 0x80070002. Windows' numbers for errors begin with 8 to F, and are the same in every language.
        private static readonly Regex ErrorNumber = new Regex(@"\b0x[89A-Fa-f][0-9A-Fa-f]{7}\b");

        private readonly string program;
        private readonly string version;
        private readonly Func<string, string, KeyValuePair<int, string>> run;
        private readonly Func<string, bool> isOnThisPC;

        public VirusScanner()
        {
            program = FindProgram();
            version = program.Length == 0 ? "" : ReadVersion(program).ToString();
            run = Run;
            isOnThisPC = IsOnThisPC;
        }

        /// <summary>For the tests, which have no Defender.</summary>
        internal VirusScanner(string program, Func<string, string, KeyValuePair<int, string>> run,
            Func<string, bool> isOnThisPC)
        {
            this.program = program;
            version = "4.18";
            this.run = run;
            this.isOnThisPC = isOnThisPC;
        }

        /// <summary>Gets a line to show when a scan begins, because a large one takes minutes.</summary>
        public Action<string> Report { private get; set; } = text => { };

        /// <summary>Scans a folder. A threat is an error, so nobody can go on with it.</summary>
        public VirusScan Scan(string folder)
        {
            if (program.Length == 0) { return NotDone("It isn't on this PC."); }
            Report("Microsoft Defender is looking at the files. Large ones take a few minutes");
            // Defender works in the background as SYSTEM, which may not reach a share or a drive of this user.
            if (isOnThisPC(folder)) { return ScanHere(folder); }
            string copy = FileStore.Combine(Path.GetTempPath(), "packager-scan-" + Guid.NewGuid().ToString("N"));
            try
            {
                FileStore.CopyFolder(folder, copy);
                return ScanHere(copy);
            }
            finally
            {
                FileStore.DeleteFolder(copy);
            }
        }

        private VirusScan ScanHere(string folder)
        {
            KeyValuePair<int, string> result;
            try
            {
                result = run(program, "-Scan -ScanType 3 -File \"" + folder.TrimEnd('\\') + "\" -DisableRemediation");
            }
            // For example, another antivirus can have turned it off.
            catch (Exception error) when (error is System.ComponentModel.Win32Exception || error is IOException
                || error is TimeoutException)
            {
                return NotDone("It could not start, or took too long. " + error.Message);
            }
            return Judge(result.Key, result.Value, folder);
        }

        /// <summary>
        /// Takes a threat for a threat in any language, and never takes a scan that went wrong for a clean one.
        /// </summary>
        private VirusScan Judge(int code, string text, string folder)
        {
            const string advice = ". Don't use these files, and tell your security team.";
            string[] threats = FindThreats(text, folder).ToArray();
            if (threats.Length > 0)
            {
                throw new PackageException("Microsoft Defender found a threat: " + string.Join(", ", threats) + advice);
            }
            string last = text.Split('\n').Select(line => line.Trim()).LastOrDefault(line => line.Length > 0) ?? "";
            bool hasError = ErrorNumber.IsMatch(text);
            if (code == 0 && !hasError) { return new VirusScan(DateTime.Now, version, ""); }
            // No threat that we can read, and no error either. Then better stop once too often.
            if (code == ThreatOrError && !hasError && last.Length > 0)
            {
                throw new PackageException("Microsoft Defender may have found a threat: " + last.TrimEnd('.') + advice);
            }
            return NotDone("It stopped with code " + code + ". " + last);
        }

        private static VirusScan NotDone(string problem) => new VirusScan(DateTime.Now, "", problem.Trim());

        /// <summary>
        /// The names of the threats and of the files. Windows can speak another language, but a threat's name always
        /// looks like Virus:DOS/EICAR_Test_File.
        /// </summary>
        private static IEnumerable<string> FindThreats(string text, string folder)
        {
            IEnumerable<string> names = Regex.Matches(text, @"(?<=\s)[A-Za-z]+:[A-Za-z0-9_]+/[^\s,;]+").Cast<Match>()
                .Select(match => match.Value);
            if (!names.Any()) { return names; }
            IEnumerable<string> files = text.Split('\n').Select(line => line.Trim())
                .Select(line => new { line, start = line.IndexOf(folder, StringComparison.OrdinalIgnoreCase) })
                .Where(found => found.start > 0 && found.line.Contains(" : "))
                .Select(found => found.line.Substring(found.start + folder.Length).TrimStart('\\'))
                .Where(file => file.Length > 0);
            return names.Concat(files).Distinct();
        }

        /// <summary>Defender's newest command line program. Each update puts it in a folder of its own.</summary>
        private static string FindProgram()
        {
            const string name = "MpCmdRun.exe";
            string data = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string programs = Environment.GetEnvironmentVariable("ProgramW6432")
                ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string platform = Path.Combine(data, @"Microsoft\Windows Defender\Platform");
            IEnumerable<string> found;
            try { found = FileStore.ListFolders(platform); }
            // The one that came with Windows is then still there.
            catch (UnauthorizedAccessException) { found = new string[0]; }
            return found.Select(folder => Path.Combine(platform, folder, name)).Where(FileStore.FileExists)
                .OrderByDescending(ReadVersion)
                .Concat(new[] { Path.Combine(programs, "Windows Defender", name) })
                .FirstOrDefault(FileStore.FileExists) ?? "";
        }

        private static Version ReadVersion(string path)
        {
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
            return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
        }

        private static KeyValuePair<int, string> Run(string program, string arguments)
        {
            var start = new ProcessStartInfo
            {
                FileName = program, Arguments = arguments, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            using (Process process = Process.Start(start))
            {
                var errors = process.StandardError.ReadToEndAsync();
                var output = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(TimeLimitMinutes * 60 * 1000))
                {
                    process.Kill();
                    throw new TimeoutException("The limit is " + TimeLimitMinutes + " minutes.");
                }
                return new KeyValuePair<int, string>(process.ExitCode, output.Result + "\n" + errors.Result);
            }
        }

        /// <summary>False for a share, and for a drive letter that only this user has.</summary>
        private static bool IsOnThisPC(string path)
        {
            string root = Path.GetPathRoot(Path.GetFullPath(path)).TrimEnd('\\');
            var target = new StringBuilder(1024);
            return root.Length == 2 && QueryDosDevice(root, target, target.Capacity) > 0
                && target.ToString().StartsWith(@"\Device\HarddiskVolume", StringComparison.OrdinalIgnoreCase);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint QueryDosDevice(string drive, StringBuilder target, int length);
    }
}
