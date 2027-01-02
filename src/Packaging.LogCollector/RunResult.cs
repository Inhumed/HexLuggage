using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Packaging.LogCollector
{
    /// <summary>What one run of one package on one PC returned.</summary>
    internal sealed class RunResult
    {
        // Codes of an install that worked. Windows Installer and the wrapper use the same.
        private static readonly int[] Good = { 0, 1641, 1707, 3010 };
        // Nothing was changed, and the same command works later: the app was open, for example.
        private static readonly int[] TryLater = { 1618, 70007, 70022, 70027, 70029, 70031 };

        private RunResult() { }

        /// <summary>The name of the PC. It may show on the page, and never leaves it.</summary>
        public string Pc { get; private set; }
        public string Package { get; private set; }
        /// <summary>Empty when the package was built before the results had it.</summary>
        public string Version { get; private set; }
        public string PackageAndVersion => Version.Length > 0 ? Package + " " + Version : Package;
        public string Action { get; private set; }
        public int ExitCode { get; private set; }
        /// <summary>The step of the package that failed. Empty when that isn't known.</summary>
        public string Step { get; private set; }
        public string Windows { get; private set; }
        /// <summary>When the run ended, in UTC.</summary>
        public DateTime Time { get; private set; }
        /// <summary>For a failure, the cleaned lines around the errors.</summary>
        public IReadOnlyList<string> Lines { get; private set; }
        public string InstallerError { get; private set; }
        public string InstallerAction { get; private set; }

        public bool IsGood => Good.Contains(ExitCode);
        public bool IsWaiting => TryLater.Contains(ExitCode);
        public bool IsFailure => !IsGood && !IsWaiting;
        /// <summary>Runs with the same key are about the same thing going wrong.</summary>
        public string Key => string.Join("|", Package, Version, Action, ExitCode, Step);
        /// <summary>A PC that lost its list sends the same run again. It still counts once.</summary>
        public string Identity => string.Join("|", Pc, Key, Time.ToString("o", CultureInfo.InvariantCulture));

        /// <summary>Reads one entry of Results.json. PCs write that file, so nothing in it is trusted.</summary>
        public static RunResult Read(JToken data, string pc)
        {
            string Get(string name, string form, bool isRequired = false)
            {
                string text = (data as JObject)?[name] is JValue value && value.Value != null ? value.ToString(
                    CultureInfo.InvariantCulture) : "";
                if (text.Length == 0 && !isRequired) { return ""; }
                return Regex.IsMatch(text, "^(?:" + form + ")$") ? text
                    : throw new InvalidDataException("A result of a PC has no usable " + name);
            }
            // Any text without line breaks. It is only shown.
            const string words = "[^\\r\\n]{1,500}";
            string time = Get("time", @"\d{4}-\d\d-\d\dT\d\d[:]\d\d[:]\d\dZ", isRequired: true);
            if (!DateTime.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal,
                    out DateTime at) || !int.TryParse(Get("exitCode", @"-?\d{1,10}", isRequired: true), out int code))
            {
                throw new InvalidDataException("A result of a PC has no usable time or exitCode");
            }
            return new RunResult
            {
                Pc = pc, Package = Get("package", @"[\w.-]{1,100}", isRequired: true),
                Version = Get("version", @"[\w.+ -]{1,50}"), ExitCode = code, Time = at,
                Action = Get("action", "Install|Uninstall|Repair", isRequired: true),
                Step = Get("failedStep", words), Windows = Get("windows", @"[\d.]{1,40}"),
                InstallerError = Get("installerError", @"\d{1,5}"),
                InstallerAction = Get("installerAction", @"[\w.()]{1,72}"),
                Lines = (data["lines"] as JArray ?? new JArray()).Where(line => line.Type == JTokenType.String)
                    .Select(line => (string)line).Where(line => line.Length <= 510 && !line.Contains("\n"))
                    .Take(40).ToList()
            };
        }
    }
}
