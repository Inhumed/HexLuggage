using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Plugins;

namespace Packaging.Packages
{
    /// <summary>The values that turn off one app's own updater, as its maker documents them.</summary>
    public sealed class UpdaterRule
    {
        private const int LongestPattern = 200;
        private static readonly TimeSpan LongestMatch = TimeSpan.FromSeconds(1);

        private string product = "";
        private string maker = "";
        private string architecture = "";

        private UpdaterRule() { }

        public string Name { get; private set; }
        /// <summary>The page on which the maker describes the values. Empty for a rule from a saved package.</summary>
        public string Source { get; private set; } = "";
        /// <summary>What the packager should know before choosing it.</summary>
        public string Note { get; private set; } = "";
        /// <summary>The app only listens to the values on a PC that is joined to a domain or managed.</summary>
        public bool OnlyManaged { get; private set; }
        /// <summary>Each with its key below HKLM, its name and its number or text.</summary>
        internal JArray Values { get; private set; }

        /// <summary>Lists the values for people.</summary>
        public string Describe()
        {
            return string.Join("; ", Values.Select(value => @"HKLM\" + value["key"] + ", " + value["name"] + " = "
                + value["value"]));
        }

        /// <param name="data">The contents of a rule file.</param>
        /// <param name="place">What it is, for messages.</param>
        internal static UpdaterRule Read(JObject data, string place)
        {
            PluginJson json = PluginJson.Read(data, place, "schemaVersion", "name", "product", "maker",
                "architecture", "source", "note", "onlyManaged", "values");
            if (data["schemaVersion"]?.Type != JTokenType.Integer || (int)data["schemaVersion"] != 1)
            {
                throw PluginJson.Refuse(place + " needs schemaVersion 1");
            }
            var rule = new UpdaterRule
            {
                Name = json.GetText("name", 100, true), Source = json.GetText("source", 500, true),
                Note = json.GetText("note", 500), OnlyManaged = json.GetFlag("onlyManaged"),
                product = ReadPattern(json, "product", place), maker = ReadPattern(json, "maker", place),
                architecture = json.GetChoice("architecture", "", "x86", "x64", "arm64"),
                Values = new JArray(json.GetObjects("values", value => ReadValue(value, place)))
            };
            return rule.Values.Count > 0 ? rule : throw PluginJson.Refuse(place + " needs values");
        }

        private static string ReadPattern(PluginJson json, string name, string place)
        {
            string pattern = json.GetText(name, LongestPattern, true);
            try { Regex.IsMatch("", pattern, RegexOptions.None, LongestMatch); }
            catch (ArgumentException error)
            {
                throw new PackageException(place + ": " + name + " is not a regular expression.", error);
            }
            return pattern;
        }

        // The package checks the same things again before it changes anything (Get-UpdaterProblem).
        private static JObject ReadValue(JObject data, string place)
        {
            PluginJson json = PluginJson.Read(data, place + ", values", "key", "name", "value");
            string key = json.GetText("key", 200, true);
            string name = json.GetText("name", 100, true);
            if (!Regex.IsMatch(key, @"^SOFTWARE(\\[A-Za-z0-9 ._{}-]+){2,}$", RegexOptions.IgnoreCase)
                || key.StartsWith(@"SOFTWARE\Microsoft\Windows", StringComparison.OrdinalIgnoreCase))
            {
                throw PluginJson.Refuse(place + @": a key must look like SOFTWARE\Policies\Sample, and can't be one "
                    + "of Windows itself");
            }
            if (!Regex.IsMatch(name, "^[A-Za-z0-9 ._{}-]+$"))
            {
                throw PluginJson.Refuse(place + ": the name of a value has a character that can't be used");
            }
            JToken value = data["value"];
            bool isNumber = value?.Type == JTokenType.Integer && (long)value >= 0 && (long)value <= int.MaxValue;
            if (!isNumber && value?.Type != JTokenType.String)
            {
                throw PluginJson.Refuse(place + ": a value must be a text or a whole number");
            }
            return new JObject { ["key"] = key, ["name"] = name, ["value"] = value };
        }

        /// <summary>The rule as a package holds it.</summary>
        internal static UpdaterRule FromStep(JToken step)
        {
            return new UpdaterRule
            {
                Name = (string)step["name"], OnlyManaged = (bool?)step["onlyManaged"] == true,
                Values = (JArray)step["values"].DeepClone()
            };
        }

        internal bool NeedsArchitecture => architecture.Length > 0;

        internal bool Fits(string appName, string publisher, string appArchitecture)
        {
            return (architecture.Length == 0 || architecture == appArchitecture)
                && IsMatch(appName, product) && IsMatch(publisher, maker);
        }

        private static bool IsMatch(string text, string pattern)
        {
            try { return Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase, LongestMatch); }
            catch (RegexMatchTimeoutException) { return false; }
        }
    }

    /// <summary>The rules that come with the tool, and the team's own in the Packages folder.</summary>
    public sealed class UpdaterRules
    {
        public const string FolderName = "Updaters";

        private readonly List<UpdaterRule> rules = new List<UpdaterRule>();
        private readonly List<string> problems = new List<string>();

        /// <summary>Why a file was left out. The other rules still work.</summary>
        public IReadOnlyList<string> Problems => problems;

        /// <param name="toolFolder">The folder of this program.</param>
        /// <param name="packagesFolder">The Packages folder. Its rules count more than the tool's.</param>
        public static UpdaterRules Load(string toolFolder, string packagesFolder)
        {
            var all = new UpdaterRules();
            all.Add(FileStore.Combine(packagesFolder, FolderName));
            all.Add(FileStore.Combine(toolFolder, FolderName));
            return all;
        }

        private void Add(string folder)
        {
            if (!FileStore.FolderExists(folder)) { return; }
            var found = new List<UpdaterRule>();
            foreach (string name in FileStore.ListFilesIn(folder).Where(name =>
                name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
            {
                string place = FolderName + @"\" + name;
                try
                {
                    string text = FileStore.ReadText(FileStore.Combine(folder, name));
                    found.Add(UpdaterRule.Read(PluginJson.Parse(text, place), place));
                }
                catch (Exception error) when (error is PackageException || error is IOException
                    || error is UnauthorizedAccessException)
                {
                    problems.Add(error.Message);
                }
            }
            // A rule for only one architecture says more about the app than one for all.
            rules.AddRange(found.OrderByDescending(rule => rule.NeedsArchitecture));
        }

        /// <summary>Finds the rule for an app, or returns null.</summary>
        public UpdaterRule Find(Source source, string appName)
        {
            return rules.FirstOrDefault(rule => rule.Fits(appName.Length > 0 ? appName : source.AppName.Value,
                source.Facts.Publisher.Value, source.Facts.Architecture.Value));
        }
    }
}
