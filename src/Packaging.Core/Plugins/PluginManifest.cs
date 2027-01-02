using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Plugins
{
    /// <summary>One item that a plugin adds to a menu.</summary>
    public sealed class PluginAction
    {
        public const string PluginsMenu = "plugins";
        public const string PackageMenu = "package";

        private const string NoPackages = "none";
        private const string OnePackage = "one";
        private const string SeveralPackages = "several";
        private const string AllPackages = "all";

        private PluginAction() { }

        public string Id { get; private set; }
        public string Title { get; private set; }
        /// <summary>Where it shows: the menu Plugins, the menu Package, or both.</summary>
        public IReadOnlyList<string> Menus { get; private set; }
        private string packages;

        /// <summary>True when it gets every package and version, whatever is selected.</summary>
        public bool TakesAll => packages == AllPackages;

        /// <summary>True when it works on what is selected in the list.</summary>
        public bool TakesSelection => packages == OnePackage || packages == SeveralPackages;

        /// <summary>True when it can start with this many selected packages.</summary>
        public bool Fits(int selected)
        {
            return packages == OnePackage ? selected == 1 : packages != SeveralPackages || selected > 0;
        }

        internal static PluginAction Read(JObject data)
        {
            PluginJson json = PluginJson.Read(data, "An action in Plugin.json", "id", "title", "menus", "packages");
            var action = new PluginAction
            {
                Id = json.GetText("id", 40, isRequired: true),
                Title = json.GetText("title", 60, isRequired: true),
                Menus = json.GetTexts("menus", 40),
                packages = json.GetChoice("packages", NoPackages, OnePackage, SeveralPackages, AllPackages)
            };
            if (!PluginField.IsKey(action.Id))
            {
                throw PluginJson.Refuse("Plugin.json: the action " + action.Id + " must start with a small letter and "
                    + "may only have letters and digits");
            }
            string unknown = action.Menus.FirstOrDefault(menu => menu != PluginsMenu && menu != PackageMenu);
            if (action.Menus.Count == 0 || unknown != null)
            {
                throw PluginJson.Refuse("Plugin.json: the menus of " + action.Id + " must be " + PluginsMenu + ", "
                    + PackageMenu + " or both");
            }
            return action;
        }
    }

    /// <summary>Plugin.json: what a plugin is, what it adds, and which program or script does the work.</summary>
    public sealed class PluginManifest
    {
        public const string FileName = "Plugin.json";
        private const int LongestId = 80;

        private PluginManifest() { }

        /// <summary>Its maker and name, such as Sample.Report. Also the name of its folder.</summary>
        public string Id { get; private set; }
        public string Name { get; private set; }
        public string Version { get; private set; }
        public string Maker { get; private set; }
        public string Description { get; private set; }
        /// <summary>The program or script inside the plugin's folder.</summary>
        public string Run { get; private set; }
        /// <summary>What it says that it connects to. The tool shows this, and can't enforce it.</summary>
        public IReadOnlyList<string> ConnectsTo { get; private set; }
        /// <summary>The formats of the numbers that it gives to other plugins. See PluginRows.</summary>
        public IReadOnlyList<string> Supplies { get; private set; }
        /// <summary>The formats of the numbers that it gets from other plugins.</summary>
        public IReadOnlyList<string> Reads { get; private set; }
        /// <summary>Whether it gets a folder for files of its own, in the person's Windows profile.</summary>
        public bool KeepsFiles { get; private set; }
        /// <summary>Whether it keeps choices in the Packages folder, for everybody who uses that.</summary>
        public bool SharesChoices { get; private set; }
        public IReadOnlyList<PluginAction> Actions { get; private set; }
        public IReadOnlyList<PluginField> Settings { get; private set; }

        internal static PluginManifest Read(string folder)
        {
            string file = FileStore.Combine(folder, FileName);
            if (!FileStore.FileExists(file))
            {
                throw new PackageException("This is not a plugin, because it has no " + FileName + ": " + folder);
            }
            PluginManifest manifest = Parse(FileStore.ReadText(file));
            if (!FileStore.FileExists(FileStore.Combine(folder, manifest.Run)))
            {
                throw PluginJson.Refuse(FileName + " names a file that is not there: " + manifest.Run);
            }
            return manifest;
        }

        internal static PluginManifest Parse(string text)
        {
            JObject data = PluginJson.Parse(text, FileName);
            // Before anything else, because a newer plugin may have entries that this version doesn't know.
            CheckToolVersion((data["minimumToolVersion"] as JValue)?.Value as string ?? "");
            PluginJson json = PluginJson.Read(data, FileName, "schemaVersion", "id", "name", "version", "maker",
                "description", "run", "minimumToolVersion", "connectsTo", "supplies", "reads", "keepsFiles",
                "sharesChoices", "actions", "settings");
            if (json["schemaVersion"]?.Type != JTokenType.Integer || (int)json["schemaVersion"] != 1)
            {
                throw PluginJson.Refuse(FileName + ": schemaVersion must be 1");
            }
            var manifest = new PluginManifest
            {
                Id = json.GetText("id", LongestId, isRequired: true),
                Name = json.GetText("name", 60, isRequired: true),
                Version = json.GetText("version", 40, isRequired: true),
                Maker = json.GetText("maker", 100, isRequired: true),
                Description = json.GetText("description", 500, isRequired: true),
                Run = json.GetText("run", 200, isRequired: true).Replace('/', '\\'),
                ConnectsTo = json.GetTexts("connectsTo", 200),
                Supplies = json.GetTexts("supplies", 40),
                Reads = json.GetTexts("reads", 40),
                KeepsFiles = json.GetFlag("keepsFiles"),
                SharesChoices = json.GetFlag("sharesChoices"),
                Actions = json.GetObjects("actions", PluginAction.Read),
                Settings = PluginField.ReadAll(json, "settings", "the settings in " + FileName, isSetting: true)
            };
            manifest.Check();
            return manifest;
        }

        private void Check()
        {
            const int mostActions = 10;
            if (!PackageName.IsValid(Id))
            {
                throw PluginJson.Refuse(FileName + ": the id must look like Maker.Name. It is " + Id);
            }
            if (!Regex.IsMatch(Version, @"^\d+(\.\d+){1,3}$"))
            {
                throw PluginJson.Refuse(FileName + ": the version must look like 1.0.0. It is " + Version);
            }
            bool isKnownKind = new[] { ".ps1", ".exe" }.Contains(Path.GetExtension(Run).ToLowerInvariant());
            // Any folder does, because only the shape of the path counts.
            if (!isKnownKind || FileStore.GetSafeTarget("x", Run) == null)
            {
                throw PluginJson.Refuse(FileName + ": run must be a .ps1 or .exe inside the plugin's folder. It is "
                    + Run);
            }
            string unknown = Supplies.Concat(Reads).FirstOrDefault(format => !PluginRows.Formats.Contains(format));
            if (unknown != null)
            {
                throw PluginJson.Refuse(FileName + ": supplies and reads may only hold "
                    + string.Join(" and ", PluginRows.Formats) + ". It has " + unknown);
            }
            if (Actions.Count == 0 || Actions.Count > mostActions)
            {
                throw PluginJson.Refuse(FileName + " needs 1 to " + mostActions + " actions");
            }
            if (Actions.Select(action => action.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() < Actions.Count)
            {
                throw PluginJson.Refuse(FileName + " has two actions with the same id");
            }
        }

        private static void CheckToolVersion(string minimum)
        {
            if (minimum.Length == 0) { return; }
            if (!System.Version.TryParse(minimum, out Version needed))
            {
                throw PluginJson.Refuse(FileName + ": minimumToolVersion must look like 1.0.0");
            }
            if (needed > ToolInfo.Version)
            {
                throw new PackageException("This plugin needs version " + minimum + " of this tool, or a later one.");
            }
        }

        /// <summary>What it gives to other plugins, gets from them and keeps, for the person who approves it.</summary>
        public string GetDataText()
        {
            string given = Supplies.Count == 0 ? "" : "Gives other plugins: " + string.Join(", ", Supplies) + ". ";
            string taken = Reads.Count == 0 ? "" : "Gets from other plugins: " + string.Join(", ", Reads) + ". ";
            string files = KeepsFiles ? "Keeps files in each person's Windows profile. " : "";
            string choices = SharesChoices ? "Keeps choices in the Packages folder, for everybody." : "";
            return (given + taken + files + choices).Trim();
        }

        public PluginAction FindAction(string id)
        {
            return Actions.FirstOrDefault(action => action.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                ?? throw new PackageException(Name + " has no action " + id + ". It has: "
                    + string.Join(", ", Actions.Select(action => action.Id)));
        }
    }
}
