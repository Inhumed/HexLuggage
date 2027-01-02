using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Plugins
{
    /// <summary>
    /// The choices for a package that isn't there yet, for a plugin that read them somewhere else. They become the same
    /// file as Export choices makes, so the tool asks for the installer next and shows every choice before it builds.
    /// </summary>
    public sealed class NewPackageChoices
    {
        public NewPackageChoices(PackageOptions options) => Options = options;

        public PackageOptions Options { get; }
        /// <summary>
        /// The installer is an MSI. An EXE takes its arguments as one text, and an MSI takes properties.
        /// </summary>
        public bool RunsMsi { get; set; }
        /// <summary>The name of its installer, to find newer ones in Intake. Empty when nobody knows it.</summary>
        public string InstallerFile { get; set; } = "";
        public string Publisher { get; set; } = "";
        public PackageDetails Details { get; } = new PackageDetails();
        /// <summary>
        /// Answers for Intune and BMC, by DeliveryField's keys. They count from the first publish on.
        /// </summary>
        public IDictionary<string, string> Answers { get; } = new SortedDictionary<string, string>();

        /// <summary>Writes the file, and reads it again to be sure that the tool can use it.</summary>
        /// <exception cref="PackageException">A choice is not right.</exception>
        public void Save(string file)
        {
            FileStore.WriteText(file, ToJson().ToString());
            SavedPackage.Import(file);
        }

        private JObject ToJson()
        {
            var json = new JObject
            {
                ["schemaVersion"] = 1, ["name"] = Options.Name, ["type"] = Options.Type, ["app"] = Options.AppName,
                ["version"] = Options.AppVersion, ["use"] = Options.Use.ToString(), ["publisher"] = Publisher,
                ["installer"] = new JObject { ["file"] = InstallerFile }, ["findings"] = GetFindings(),
                ["details"] = Details.ToJson()
            };
            // Without the wrapper, a package is nothing but its files.
            if (Options.Use != PackageUse.Wrapper) { return json; }
            json["updater"] = Options.Updater.Save();
            json["tryAgain"] = Options.Start.GetRetry();
            json["template"] = new JObject
            {
                ["name"] = Options.Template, ["answers"] = JObject.FromObject(Answers)
            };
            json["settings"] = GetSettings();
            return json;
        }

        /// <summary>What a person chose stays with the new installer. The rest is read from it again.</summary>
        private JObject GetFindings()
        {
            var findings = new JObject();
            void Add(string name, bool isChosen)
            {
                if (isChosen) { findings[name] = new JObject { ["source"] = "you" }; }
            }
            Add("install", Options.InstallArguments != null);
            Add("uninstall", Options.UninstallName.Length > 0);
            Add("transforms", Options.Transforms != null);
            Add("free space", Options.Start.FreeSpaceMB != null);
            return findings;
        }

        private JObject GetSettings()
        {
            string[] actions = Options.AllowRepair ? new[] { "Install", "Uninstall", "Repair" }
                : new[] { "Install", "Uninstall" };
            var detection = new JObject();
            if (Options.DetectFile.Length > 0) { detection["file"] = Options.DetectFile; }
            if (Options.MinimumVersion.Length > 0) { detection["minimumVersion"] = Options.MinimumVersion; }
            var steps = new JArray(GetMain());
            foreach (string line in Options.Scripts) { steps.Add(GetScript(line)); }
            if (Options.ShortcutTarget.Length > 0) { steps.Add(GetShortcut()); }
            if (Options.FirewallRules.Count > 0)
            {
                steps.Add(new JObject
                {
                    ["kind"] = "Firewall", ["when"] = "After", ["replaceOthers"] = Options.ReplaceFirewallRules,
                    ["rules"] = new JArray(Options.FirewallRules.Select(line =>
                        FirewallRule.Read(line, Options.AppName)))
                });
            }
            StartConditions start = Options.Start;
            var settings = new JObject
            {
                ["actions"] = new JArray(actions), ["steps"] = steps,
                ["detection"] = new JArray(new[] { detection }.Concat(Options.AlsoDetect.Select(line =>
                    DetectionRule.Parse(line, Options.InstallAsUser)))),
                ["wait"] = new JObject
                {
                    ["minutes"] = start.WaitMinutes, ["thenGoOn"] = start.GoOnAfterWait,
                    ["busy"] = new JArray(start.Busy)
                },
                ["checks"] = new JObject { ["pendingRestart"] = start.StopForRestart ? "Stop" : "Warn" }
            };
            if (start.FreeSpaceMB != null) { settings["checks"]["freeSpaceMB"] = start.FreeSpaceMB; }
            // SavedPackage only asks whether it is there. The building works out the app's name again.
            if (start.WhenAppOpen) { settings["refuseWhenAppOpen"] = Options.AppName; }
            return settings;
        }

        private JObject GetMain()
        {
            var main = new JObject
            {
                ["kind"] = RunsMsi ? "Msi" : "Exe", ["when"] = "Main",
                // The real name comes with the installer.
                ["file"] = InstallerFile.Length > 0 ? InstallerFile : RunsMsi ? "installer.msi" : "installer.exe",
                ["timeoutMinutes"] = Options.TimeoutMinutes
            };
            if (Options.InstallAsUser) { main["runAs"] = "User"; }
            if (Options.InstallArguments != null)
            {
                main["arguments"] = new JObject { ["Install"] = Options.InstallArguments };
            }
            if (Options.Properties.Count > 0) { main["properties"] = JObject.FromObject(Options.Properties); }
            if (Options.Transforms != null) { main["transforms"] = new JArray(Options.Transforms); }
            if (Options.UninstallName.Length > 0)
            {
                main["uninstall"] = new JObject
                {
                    ["namePattern"] = Options.UninstallName, ["arguments"] = Options.UninstallArguments
                };
            }
            return main;
        }

        /// <summary>Only its file name, so the tool asks for the script itself before it can run.</summary>
        private static JObject GetScript(string line)
        {
            PackageScript script = PackageScript.Read(line)
                ?? throw new PackageException("This is no line for a script: " + line);
            return new JObject
            {
                ["kind"] = "Script", ["when"] = script.When, ["actions"] = new JArray(script.Actions),
                ["file"] = script.FileName
            };
        }

        private JObject GetShortcut()
        {
            var shortcut = new JObject
            {
                ["kind"] = "Shortcut", ["when"] = "After", ["name"] = Options.ShortcutName,
                ["desktop"] = Options.ShortcutForEveryone ? "Public" : "EachUser",
                ["removeInstallerShortcut"] = !Options.KeepInstallerShortcut, ["onRequest"] = Options.ShortcutOnRequest
            };
            if (Options.ShortcutTarget != PackageOptions.FindProgram) { shortcut["target"] = Options.ShortcutTarget; }
            return shortcut;
        }
    }
}
