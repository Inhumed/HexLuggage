using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;

namespace Packaging.Packages
{
    /// <summary>What a check of a package found.</summary>
    public sealed class CheckResult
    {
        /// <summary>The package can't be used like this.</summary>
        public List<string> Problems { get; } = new List<string>();
        /// <summary>It works, but the packager should know.</summary>
        public List<string> Warnings { get; } = new List<string>();
        public int FileCount { get; set; }
        public int LongestPath { get; set; }
    }

    /// <summary>Checks a finished package: its settings, that every file is unchanged, and the path lengths.</summary>
    public sealed class PackageChecker
    {
        // Estimates until the BMC and Intune test, see open item OI-001. Lengths are inside the package folder.
        public const int WarningLength = 150;
        public const int LongestAllowed = 180;

        public const string SettingsName = "Package.json";

        private readonly WrapperFiles wrapper;

        public PackageChecker(WrapperFiles wrapper)
        {
            this.wrapper = wrapper;
        }

        public CheckResult Check(string packageFolder)
        {
            CheckResult result = CheckFiles(packageFolder, out JObject settings);
            if (settings == null) { return result; }
            SettingsVerdict verdict = wrapper.Check(settings);
            if (verdict.Problem.Length > 0) { result.Problems.Insert(0, SettingsName + ": " + verdict.Problem); }
            return result;
        }

        /// <summary>
        /// Checks the files only, not the settings. For a published version, whose settings belong to its own wrapper.
        /// </summary>
        public static CheckResult CheckFiles(string packageFolder) => CheckFiles(packageFolder, out _);

        private static CheckResult CheckFiles(string packageFolder, out JObject settings)
        {
            settings = null;
            var result = new CheckResult();
            string settingsPath = FileStore.Combine(packageFolder, SettingsName);
            if (!FileStore.FileExists(settingsPath))
            {
                result.Problems.Add("There is no " + SettingsName + " in " + packageFolder);
                return result;
            }

            try
            {
                settings = JObject.Parse(FileStore.ReadText(settingsPath));
            }
            catch (JsonException error)
            {
                result.Problems.Add(SettingsName + " is damaged: " + error.Message);
                return result;
            }

            IReadOnlyList<string> files = FileStore.ListFiles(packageFolder);
            result.FileCount = files.Count;
            CompareFiles(packageFolder, settings["files"] as JObject ?? new JObject(), SettingsName, result);
            CheckLengths(files, result);
            return result;
        }

        /// <summary>Checks a package without the wrapper, against the list in its Definition.json.</summary>
        public static CheckResult CheckPlain(string packageFolder, JObject listed)
        {
            var result = new CheckResult();
            IReadOnlyList<string> files = FileStore.ListFiles(packageFolder);
            result.FileCount = files.Count;
            CompareFiles(packageFolder, listed, "", result);
            CheckLengths(files, result);
            return result;
        }

        /// <summary>Adds a problem or a warning for each path that is too long.</summary>
        public static void CheckLengths(IEnumerable<string> files, CheckResult result)
        {
            foreach (string file in files)
            {
                result.LongestPath = Math.Max(result.LongestPath, file.Length);
                if (file.Length <= WarningLength) { continue; }
                string text = string.Format("{0} characters is {1}: {2}. Shorten a folder name in it.", file.Length,
                    file.Length > LongestAllowed ? "over the limit of " + LongestAllowed : "close to the limit of "
                    + LongestAllowed, file);
                if (file.Length > LongestAllowed) { result.Problems.Add(text); }
                else { result.Warnings.Add(text); }
            }
        }

        /// <param name="folder">The package's folder.</param>
        /// <param name="listed">The hash of each file.</param>
        /// <param name="unlisted">A file that can't be on the list, because it holds the list. Or empty.</param>
        /// <param name="result">Gets the problems.</param>
        private static void CompareFiles(string folder, JObject listed, string unlisted, CheckResult result)
        {
            var present = new HashSet<string>(FileStore.ListFiles(folder).Select(ToPackagePath),
                StringComparer.OrdinalIgnoreCase);
            foreach (JProperty entry in listed.Properties())
            {
                if (!present.Remove(entry.Name))
                {
                    result.Problems.Add("Missing: " + entry.Name);
                }
                else if (FileStore.GetHash(FileStore.Combine(folder, FromPackagePath(entry.Name)))
                    != ((string)entry.Value ?? "").ToUpperInvariant())
                {
                    result.Problems.Add("Changed after it was built: " + entry.Name);
                }
            }
            present.Remove(unlisted);
            result.Problems.AddRange(present.Select(file => "Not on the package's own list: " + file));
        }

        /// <summary>Package.json always uses backslashes, because the wrapper runs on Windows.</summary>
        internal static string ToPackagePath(string file) => file.Replace('/', '\\');

        private static string FromPackagePath(string file)
        {
            return file.Replace('\\', System.IO.Path.DirectorySeparatorChar);
        }
    }
}
