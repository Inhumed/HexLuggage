using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Plugins
{
    /// <summary>
    /// What a plugin keeps for everybody who uses a Packages folder, such as which apps to ignore. Each choice has a
    /// name and a text. What belongs to one published version is kept with that version instead.
    /// </summary>
    internal sealed class PluginChoices
    {
        public const string FolderName = "Plugin choices";
        internal const int MostAtOnce = 1000;
        private const int Most = 20000;
        private const int LongestName = 400;

        private readonly string folder;
        private readonly string file;

        public PluginChoices(PackagesFolder packages, string plugin)
        {
            folder = FileStore.Combine(packages.Path, FolderName);
            file = FileStore.Combine(folder, plugin + ".json");
        }

        /// <summary>Every choice by its name.</summary>
        /// <exception cref="PackageException">The file is damaged. Nobody may think that it is empty.</exception>
        public JObject Read()
        {
            if (!FileStore.FileExists(file)) { return new JObject(); }
            PluginJson json = PluginJson.Read(PluginJson.Parse(FileStore.ReadText(file), file), file, "schemaVersion",
                "choices");
            var choices = new JObject();
            foreach (KeyValuePair<string, string> choice in json.GetValues("choices", Most, PluginAnswer.LongestValue))
            {
                choices[choice.Key] = choice.Value;
            }
            return choices;
        }

        /// <summary>Changes only these, one packager at a time, so a colleague's choices stay.</summary>
        public void Change(IReadOnlyDictionary<string, string> changes)
        {
            string wrong = changes.Keys.FirstOrDefault(name => name.Length == 0 || name.Length > LongestName);
            if (wrong != null) { throw PluginJson.Refuse("The name of a choice needs 1 to " + LongestName + " signs"); }
            FileStore.CreateFolder(folder);
            PackageLock.Wait(file, () =>
            {
                JObject choices = Read();
                foreach (KeyValuePair<string, string> change in changes)
                {
                    choices.Remove(change.Key);
                    if (change.Value.Length > 0) { choices[change.Key] = change.Value; }
                }
                if (choices.Count > Most) { throw PluginJson.Refuse("There are more than " + Most + " choices"); }
                FileStore.WriteText(file, new JObject { ["schemaVersion"] = 1, ["choices"] = choices }.ToString());
            });
        }
    }
}
