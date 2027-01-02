using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Packaging.VersionCheck
{
    /// <summary>One app in winget's list, with the newest version there.</summary>
    internal sealed class WingetApp
    {
        public WingetApp(string id, string name, string version)
        {
            Id = id;
            Name = name;
            Version = version;
        }

        public string Id { get; }
        public string Name { get; }
        public string Version { get; }
    }

    /// <summary>What winget said to one question.</summary>
    internal sealed class WingetAnswer
    {
        public IReadOnlyList<WingetApp> Apps { get; set; } = new WingetApp[0];
        /// <summary>Why it could not answer. Empty when it did, also when it found nothing.</summary>
        public string Problem { get; set; } = "";
    }

    /// <summary>
    /// Asks winget through Microsoft's module for Windows PowerShell, with the script Find-WingetApp.ps1. This program
    /// can't use the module itself, because it only has commands for PowerShell.
    /// </summary>
    internal class WingetSource
    {
        private const string Script = "Find-WingetApp.ps1";

        private readonly Action<string> log;

        public WingetSource(Action<string> log) => this.log = log;

        /// <summary>When the list was made that winget answered from. Null when that is not known.</summary>
        public DateTimeOffset? ListTime { get; private set; }

        /// <summary>
        /// Whether this PC has a network at all. Without one, winget still answers from its saved list, and says
        /// nothing about that.
        /// </summary>
        public virtual bool HasNetwork => NetworkInterface.GetIsNetworkAvailable();

        /// <summary>The newest version of these apps, by their exact names in the list.</summary>
        public IReadOnlyList<WingetAnswer> GetVersions(IReadOnlyList<string> ids, Action<string> progress)
        {
            return Ask(ids.Select(id => new JObject { ["id"] = id }).ToList(), progress);
        }

        /// <summary>Apps with these words in their name, or with exactly this name in the list.</summary>
        public IReadOnlyList<WingetAnswer> Search(IReadOnlyList<KeyValuePair<string, string>> wordsAndIds,
            Action<string> progress)
        {
            return Ask(wordsAndIds.Select(pair => new JObject { ["words"] = pair.Key, ["id"] = pair.Value }).ToList(),
                progress);
        }

        private IReadOnlyList<WingetAnswer> Ask(IReadOnlyList<JObject> questions, Action<string> progress)
        {
            var answers = new List<WingetAnswer>();
            string text = new JObject { ["questions"] = new JArray(questions.Cast<object>().ToArray()) }
                .ToString(Formatting.None);
            progress("Starting winget. The first time, it gets its list, and that takes a while");
            ListTime = null;
            bool isComplete = false;
            int code = Run(text, line =>
            {
                // The last line is about the list itself.
                if (answers.Count == questions.Count)
                {
                    ListTime = ReadTime(line);
                    isComplete = true;
                    return;
                }
                answers.Add(Read(line));
                progress("Asked winget about " + answers.Count + " of " + questions.Count);
            });
            if (code != 0 || !isComplete)
            {
                throw new IOException("The script that asks winget ended with code " + code + " after "
                    + answers.Count + " of " + questions.Count + " answers. The log has what it wrote.");
            }
            return answers;
        }

        private static DateTimeOffset? ReadTime(string line)
        {
            return DateTimeOffset.TryParse(Regex.Match(line, "^{\"listTime\":\"([^\"]+)\"}$").Groups[1].Value,
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset time)
                ? time : (DateTimeOffset?)null;
        }

        private static WingetAnswer Read(string line)
        {
            try
            {
                JObject data = JObject.Parse(line);
                return new WingetAnswer
                {
                    Problem = (string)data["problem"] ?? "",
                    Apps = data["apps"].Select(app => new WingetApp((string)app["id"], (string)app["name"] ?? "",
                        (string)app["version"] ?? "")).ToList()
                };
            }
            catch (Exception error) when (error is JsonException || error is ArgumentException)
            {
                throw new IOException("winget's answer can't be read: " + error.Message, error);
            }
        }

        /// <summary>Runs the script with this text as its input, and returns its exit code.</summary>
        protected virtual int Run(string input, Action<string> useLine)
        {
            string folder = AppDomain.CurrentDomain.BaseDirectory;
            var start = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                // The script belongs to this plugin, and an administrator approved it with its fingerprint.
                Arguments = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \""
                    + Path.Combine(folder, Script) + "\"",
                WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false)
            };
            // A module path from PowerShell 7 would make Windows PowerShell load the wrong modules.
            start.EnvironmentVariables.Remove("PSModulePath");
            try
            {
                using (Process process = Process.Start(start))
                {
                    Task errors = Task.Run(() =>
                    {
                        string line;
                        while ((line = process.StandardError.ReadLine()) != null) { log(line); }
                    });
                    // Only ASCII, so that the code page of the PC doesn't matter.
                    byte[] data = Encoding.ASCII.GetBytes(Escape(input));
                    process.StandardInput.BaseStream.Write(data, 0, data.Length);
                    process.StandardInput.Close();
                    string answer;
                    while ((answer = process.StandardOutput.ReadLine()) != null)
                    {
                        if (answer.Trim().Length > 0) { useLine(answer); }
                    }
                    process.WaitForExit();
                    errors.Wait();
                    return process.ExitCode;
                }
            }
            catch (System.ComponentModel.Win32Exception error)
            {
                throw new IOException("Windows PowerShell could not be started: " + error.Message, error);
            }
        }

        private static string Escape(string json)
        {
            return JsonConvert.SerializeObject(JObject.Parse(json), Formatting.None, new JsonSerializerSettings
            {
                StringEscapeHandling = StringEscapeHandling.EscapeNonAscii
            });
        }
    }
}
