using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Installers;

namespace Packaging.Packages
{
    /// <summary>
    /// This person's own settings, shared by the command line and the wizard. The Packages folder, the chosen
    /// 7-Zip and the folder to look for installers are the only full paths the tool ever saves.
    /// </summary>
    public sealed class UserSettings
    {
        private const string PackagesFolderKey = "packagesFolder";
        private const string UseSevenZipKey = "useSevenZip";
        private const string SevenZipProgramKey = "sevenZipProgram";
        private const string ThemeKey = "theme";
        private const string RecentKey = "recent";
        private const string SearchFolderKey = "searchFolder";
        private const string PluginsKey = "plugins";
        private const string HiddenSystemsKey = "hiddenSystems";
        private const int MostRecent = 8;

        private readonly string file;
        private readonly string folder;

        /// <param name="folder">Folder for the settings. The caller decides, so tests never touch the real one.</param>
        public UserSettings(string folder)
        {
            this.folder = folder;
            file = Path.Combine(folder, "Settings.json");
        }

        /// <summary>What plugins made ready for Intake.</summary>
        public PreparedFolders Prepared => new PreparedFolders(Path.Combine(folder, "Prepared"));

        /// <summary>The numbers that plugins supplied last, for other plugins.</summary>
        internal Plugins.PluginDataStore PluginData => new Plugins.PluginDataStore(Path.Combine(folder, "PluginData"));

        /// <summary>Where a plugin may keep files for this person. One that nobody approved gets another folder.</summary>
        internal string GetPluginFolder(Plugins.Plugin plugin)
        {
            return Path.Combine(folder, "PluginFiles", plugin.ApprovedBy.Length > 0 ? plugin.Id : plugin.Id + "~try");
        }

        /// <summary>The folder for this person's settings and the tool's logs.</summary>
        public static string DefaultFolder => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packager");

        public string GetPackagesFolder() => (string)Read()[PackagesFolderKey] ?? "";

        public void SetPackagesFolder(string path) => Set(PackagesFolderKey, path);

        /// <summary>System, Light or Dark.</summary>
        public string GetTheme() => (string)Read()[ThemeKey] ?? "System";

        public void SetTheme(string theme) => Set(ThemeKey, theme);

        /// <summary>The packages that were opened last, the newest first, each as Type\Name.</summary>
        public IReadOnlyList<string> GetRecent()
        {
            return (Read()[RecentKey] as JArray ?? new JArray()).Values<string>().ToList();
        }

        public void AddRecent(string type, string name)
        {
            string added = type + "\\" + name;
            Set(RecentKey, new JArray(new[] { added }.Concat(GetRecent().Where(entry => entry != added))
                .Take(MostRecent).Cast<object>().ToArray()));
        }

        /// <summary>Whether 7-Zip may help to look inside an EXE.</summary>
        public bool GetUseSevenZip() => (bool?)Read()[UseSevenZipKey] ?? true;

        /// <summary>The 7z.exe that the packager chose, or an empty text for the installed one.</summary>
        public string GetSevenZipProgram() => (string)Read()[SevenZipProgramKey] ?? "";

        /// <param name="use">Whether 7-Zip may help.</param>
        /// <param name="program">Full path of a 7z.exe, or an empty text for the installed one.</param>
        public void SetSevenZip(bool use, string program)
        {
            Set(UseSevenZipKey, use);
            Set(SevenZipProgramKey, program);
        }

        /// <summary>The 7z.exe to use, or null for none.</summary>
        public string FindSevenZip()
        {
            if (!GetUseSevenZip()) { return null; }
            string chosen = GetSevenZipProgram();
            return chosen.Length > 0 ? chosen : SevenZip.FindInstalled();
        }

        /// <summary>Where this person looked for newer installers last. The downloads until then.</summary>
        public string GetSearchFolder()
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return (string)Read()[SearchFolderKey] ?? Path.Combine(profile, "Downloads");
        }

        public void SetSearchFolder(string path) => Set(SearchFolderKey, path);

        /// <summary>The deployment systems that this person doesn't use, see DeploymentSystems.</summary>
        internal IReadOnlyList<string> GetHiddenSystems()
        {
            return (Read()[HiddenSystemsKey] as JArray ?? new JArray())
                .Where(entry => entry.Type == JTokenType.String).Values<string>().ToList();
        }

        internal void SetHiddenSystems(IEnumerable<string> names)
        {
            Set(HiddenSystemsKey, new JArray(names.Cast<object>().ToArray()));
        }

        /// <summary>Which plugins this person turned off, and their own answers for the others.</summary>
        internal JObject ReadPlugins() => Read()[PluginsKey] as JObject ?? new JObject();

        internal void WritePlugins(JObject plugins) => Set(PluginsKey, plugins);

        private void Set(string name, JToken value)
        {
            JObject settings;
            // A damaged file is replaced, because choosing again is the way to repair it.
            try { settings = Read(); }
            catch (PackageException) { settings = new JObject(); }
            settings[name] = value;
            FileStore.WriteText(file, settings.ToString());
        }

        private JObject Read()
        {
            if (!FileStore.FileExists(file)) { return new JObject(); }
            try
            {
                return JObject.Parse(FileStore.ReadText(file));
            }
            catch (JsonException error)
            {
                throw new PackageException("Your settings file is damaged. Choose the Packages folder again. File: "
                    + file, error);
            }
        }
    }
}
