using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Files;

namespace Packaging.Packages
{
    /// <summary>
    /// A file or registry rule as one line of text, which is how a packager enters it. For example:
    /// %ProgramFiles%\Sample\part.dll &gt;= 1.2, or HKLM\SOFTWARE\Sample | Version &gt;= 1.2.
    /// </summary>
    public static class DetectionRule
    {
        private const string RegistryStart = @"HKLM\";
        private const string UserRegistryStart = @"HKCU\";
        private const string PersonalFolders = "^%(USERPROFILE|APPDATA|LOCALAPPDATA|TEMP|TMP|HOMEPATH)%";

        // The package looks up these folders of the signed-in user when it runs.
        private const string UserFolder = "%(LOCALAPPDATA|APPDATA|USERPROFILE)%";

        /// <summary>Says how to fix the first wrong line, or returns an empty text.</summary>
        /// <param name="lines">One rule in each.</param>
        /// <param name="forUser">The app belongs to the signed-in user.</param>
        public static string GetProblem(IEnumerable<string> lines, bool forUser = false)
        {
            return lines.Select(line =>
            {
                string problem = GetProblem(line, forUser);
                return problem.Length == 0 ? "" : line + ": " + problem;
            }).FirstOrDefault(problem => problem.Length > 0) ?? "";
        }

        /// <summary>Checks the path of a file on the PC that gets the package. It does not have to exist here.</summary>
        public static string GetFileProblem(string path)
        {
            if (!Regex.IsMatch(path, @"^(%[^%\\]+%|[A-Za-z]:)\\([^\\/:*?""<>|]+\\)*[^\\/:*?""<>|]+$"))
            {
                return "Enter the full path of a file, such as %ProgramFiles%\\Sample\\sample.exe.";
            }
            return Regex.IsMatch(path, PersonalFolders, RegexOptions.IgnoreCase)
                ? "This folder is different for every user, and packages run as SYSTEM. Use a shared folder." : "";
        }

        /// <summary>The same for a path that may start with a folder of the signed-in user.</summary>
        public static string GetUserFileProblem(string path)
        {
            string shared = Regex.Replace(path, "^" + UserFolder, "%ProgramFiles%", RegexOptions.IgnoreCase);
            return Regex.IsMatch(shared, UserFolder, RegexOptions.IgnoreCase)
                ? "A folder of the user only works at the start of the path." : GetFileProblem(shared);
        }

        /// <summary>The same for the file that shows that the app is there.</summary>
        public static string GetAppFileProblem(string path, bool forUser)
        {
            if (forUser) { return GetUserFileProblem(path); }
            string problem = GetFileProblem(path);
            return problem.Length > 0 && GetUserFileProblem(path).Length == 0 ? problem + ForOneUser : problem;
        }

        // The command line calls that --install-as-user.
        private const string ForOneUser = " Or let the package install as the signed-in user, for an app that belongs "
            + "to one person.";

        internal static JObject Parse(string line) => Parse(line, false);

        internal static JObject Parse(string line, bool forUser)
        {
            string problem = GetProblem(line, forUser);
            if (problem.Length > 0) { throw new PackageException("Detection rule '" + line + "': " + problem); }
            return Read(line);
        }

        /// <summary>The line that gives this rule again.</summary>
        internal static string Write(JToken rule)
        {
            var minimum = (string)rule["minimumVersion"];
            string end = minimum == null ? "" : " >= " + minimum;
            if (rule["file"] != null) { return rule["file"] + end; }
            if (rule["registryKey"] == null)
            {
                throw new PackageException("This package has a detection rule that only Package.json can hold: "
                    + rule.ToString(Newtonsoft.Json.Formatting.None));
            }
            if (rule["equals"] != null) { end = " = " + rule["equals"]; }
            return rule["registryKey"] + (rule["valueName"] == null ? "" : " | " + rule["valueName"]) + end;
        }

        private static bool IsRegistry(string line) => GetKey(line).StartsWith("HK", StringComparison.OrdinalIgnoreCase);

        /// <summary>The part before the line. Takes a key as the Registry Editor copies it.</summary>
        private static string GetKey(string line)
        {
            string key = Regex.Replace(line.Split('|')[0].Trim(), @"^Computer\\", "", RegexOptions.IgnoreCase);
            key = Regex.Replace(key, @"^(HKEY_CURRENT_USER|HKCU)\\", UserRegistryStart, RegexOptions.IgnoreCase);
            return Regex.Replace(key, @"^(HKEY_LOCAL_MACHINE|HKLM)\\", RegistryStart, RegexOptions.IgnoreCase)
                .TrimEnd('\\');
        }

        private static string GetProblem(string line, bool forUser)
        {
            JObject rule = Read(line);
            var minimum = (string)rule["minimumVersion"];
            if (minimum != null && !Regex.IsMatch(minimum, @"^\d{1,9}(\.\d{1,9}){0,3}$"))
            {
                return "After >= comes a version of one to four numbers, such as 8.7.1.";
            }
            if (!IsRegistry(line)) { return GetAppFileProblem((string)rule["file"], forUser); }
            var key = (string)rule["registryKey"];
            bool isOfUser = Regex.IsMatch(key, @"^HKCU\\[^\\]");
            if (!Regex.IsMatch(key, @"^HKLM\\[^\\]") && !(forUser && isOfUser))
            {
                return forUser ? "Start a registry key with HKLM\\, or with HKCU\\ for the signed-in user's own part."
                    : "Start a registry key with HKLM\\. The other parts belong to one user, and packages run as "
                        + "SYSTEM." + (isOfUser ? ForOneUser : "");
            }
            return !line.Contains("|") && line.Contains(">=") || (string)rule["valueName"] == ""
                ? "Put | and the name of the value after the key, such as HKLM\\SOFTWARE\\Sample | Version >= 8.7." : "";
        }

        private static JObject Read(string line)
        {
            var rule = new JObject();
            int bar = line.IndexOf('|');
            string compared = bar < 0 ? line : line.Substring(bar + 1);
            // A name, and perhaps >= and a version, or = and a text.
            Match match = Regex.Match(compared, IsRegistry(line) ? "^(.*?)(?:(>=|=)(.*))?$" : "^(.*?)(?:(>=)(.*))?$");
            string name = match.Groups[1].Value.Trim();
            if (!IsRegistry(line)) { rule["file"] = bar < 0 ? name : line.Trim(); }
            else
            {
                rule["registryKey"] = GetKey(line);
                if (bar >= 0) { rule["valueName"] = name; }
            }
            if (match.Groups[2].Success)
            {
                rule[match.Groups[2].Value == "=" ? "equals" : "minimumVersion"] = match.Groups[3].Value.Trim();
            }
            return rule;
        }
    }
}
