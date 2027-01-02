using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Plugins;

namespace Packaging.Packages
{
    /// <summary>One choice in a template, for people.</summary>
    public sealed class TemplateLine
    {
        internal TemplateLine(string key, string title, string value)
        {
            Key = key;
            Title = title;
            Value = value;
        }

        /// <summary>Its name on the command line.</summary>
        public string Key { get; }
        public string Title { get; }
        public string Value { get; }
    }

    /// <summary>
    /// Saved choices that fill in a new package. A package takes a copy, so changing the template later changes no
    /// package. TemplatePart says what can be in it. Nothing in it belongs to one certain app.
    /// </summary>
    public sealed class PackageTemplate
    {
        public const string FolderName = "Templates";
        /// <summary>The template that is always there. A team can save its own one under this name.</summary>
        public const string StandardName = "Standard";

        private const string FileName = "Template.json";
        private const string SettingName = "newPackageTemplate";
        private const string NameRule = "^[A-Za-z0-9][A-Za-z0-9 _-]{0,49}$";

        private readonly JObject choices;
        private readonly JObject answers;
        // Where the scripts are now: a package's folder or the template's own.
        private readonly string folder;

        private PackageTemplate(string name, JObject choices, JObject answers, string folder)
        {
            Name = name;
            this.choices = choices;
            this.answers = answers;
            this.folder = folder;
        }

        public string Name { get; }
        /// <summary>False for the one that comes with the tool.</summary>
        public bool IsSaved => folder.Length > 0;

        /// <summary>What a list shows.</summary>
        public override string ToString() => Name;

        /// <summary>What is in it, one line for each choice.</summary>
        public IReadOnlyList<TemplateLine> Lines => TemplatePart.All.Where(part => choices[part.Key] != null)
            .Select(part => new TemplateLine(part.Key, part.Title, part.Describe(choices[part.Key])))
            .Concat(answers.Properties().Select(answer => new TemplateLine(answer.Name,
                DeliveryField.Find(answer.Name).Title, (string)answer.Value))).ToList();

        private static PackageTemplate CreateStandard()
        {
            var options = new PackageOptions
            {
                Start = new StartConditions { WhenAppOpen = true, WaitMinutes = 60 },
                Updater = new UpdaterChoice { Answer = UpdaterAnswer.TurnOff }
            };
            string[] keys = { "when-open", "wait", "busy", "try-again", "space", "pending-restart", "updater",
                "shortcut", "time-limit" };
            return new PackageTemplate(StandardName, Read(options, keys.Contains), new JObject(), "");
        }

        private static JObject Read(PackageOptions options, Func<string, bool> isWanted)
        {
            var choices = new JObject();
            foreach (TemplatePart part in TemplatePart.All.Where(part => isWanted(part.Key)))
            {
                JToken value = part.Read(options);
                if (value != null) { choices[part.Key] = value; }
            }
            return choices;
        }

        /// <summary>Takes the choices of a package that fit other apps too.</summary>
        public static PackageTemplate From(PackagesFolder packages, SavedPackage package)
        {
            if (package.Use != PackageUse.Wrapper)
            {
                throw new PackageException(package.Name + " doesn't have the wrapper, so it has no choices for a "
                    + "template.");
            }
            DeliveryChoices entered = DeliveryChoices.Read(packages, package.Type, package.Name);
            var answers = new JObject();
            foreach (string key in TemplatePart.Answers.Where(key => entered.Find(key) != null))
            {
                answers[key] = entered.Find(key);
            }
            return new PackageTemplate("", Read(package.ReadOptions(), key => true), answers, package.PackageFolder);
        }

        /// <summary>The same template without some of its lines.</summary>
        /// <param name="keys">The keys of those lines.</param>
        public PackageTemplate Without(IReadOnlyCollection<string> keys)
        {
            string unknown = keys.FirstOrDefault(key => Lines.All(line => line.Key != key));
            if (unknown != null)
            {
                throw new PackageException("There is no " + unknown + " in it. Choose from: "
                    + string.Join(", ", Lines.Select(line => line.Key)));
            }
            JObject Leave(JObject from) => new JObject(from.Properties().Where(entry => !keys.Contains(entry.Name)));
            return new PackageTemplate(Name, Leave(choices), Leave(answers), folder);
        }

        // ----- Using it -----

        /// <summary>Fills in the choices of a new package.</summary>
        /// <param name="options">The choices. The ones that are not wanted from the template stay.</param>
        /// <param name="runsMsi">True when the package runs an MSI, because only that can repair.</param>
        /// <param name="rule">How to turn off the app's updater, or null.</param>
        /// <param name="isWanted">Says for each key whether the template counts.</param>
        public void ApplyTo(PackageOptions options, bool runsMsi, UpdaterRule rule, Func<string, bool> isWanted)
        {
            options.Template = Name;
            options.TemplateAnswers = (JObject)answers.DeepClone();
            foreach (TemplatePart part in TemplatePart.All.Where(part => choices[part.Key] != null
                && isWanted(part.Key)))
            {
                part.Apply(options, choices[part.Key]);
            }
            if (isWanted("repair")) { options.AllowRepair &= runsMsi; }
            if (isWanted("updater") && choices["updater"] != null)
            {
                options.Updater.Rule = rule;
                // The tool doesn't know how for this app, so somebody has to look.
                if (options.Updater.Answer == UpdaterAnswer.TurnOff) { options.Updater = UpdaterChoice.Suggest(rule); }
            }
            if (isWanted("scripts") && choices["scripts"] != null)
            {
                string scripts = FileStore.Combine(folder, PackageScript.FolderName);
                options.Scripts = PackageScript.MoveTo(scripts, options.Scripts, options.AllowRepair);
            }
        }

        // ----- In the Packages folder -----

        private static string GetHome(PackagesFolder packages) => FileStore.Combine(packages.Path, FolderName);

        /// <summary>All templates, with the one that comes with the tool.</summary>
        /// <param name="packages">The Packages folder.</param>
        /// <param name="problems">Gets a text for each one that can't be used.</param>
        public static IReadOnlyList<PackageTemplate> List(PackagesFolder packages, ICollection<string> problems)
        {
            var found = new List<PackageTemplate>();
            string home = GetHome(packages);
            foreach (string name in FileStore.ListFolders(home).Where(name => Regex.IsMatch(name, NameRule)))
            {
                try { found.Add(Load(FileStore.Combine(home, name), name)); }
                catch (Exception error) when (error is PackageException || error is System.IO.IOException
                    || error is UnauthorizedAccessException)
                {
                    problems.Add("The template " + name + " can't be used. " + error.Message);
                }
            }
            if (!found.Any(template => IsSame(template.Name, StandardName))) { found.Insert(0, CreateStandard()); }
            return found;
        }

        public static PackageTemplate Find(PackagesFolder packages, string name)
        {
            var problems = new List<string>();
            IReadOnlyList<PackageTemplate> all = List(packages, problems);
            return all.FirstOrDefault(template => IsSame(template.Name, name))
                ?? throw new PackageException(problems.FirstOrDefault(problem => problem.StartsWith("The template "
                    + name + " ", StringComparison.OrdinalIgnoreCase)) ?? "There is no template " + name
                    + ". Choose from: " + string.Join(", ", all.Select(template => template.Name)));
        }

        private static PackageTemplate Load(string folder, string name)
        {
            JObject data = PluginJson.Parse(FileStore.ReadText(FileStore.Combine(folder, FileName)), FileName);
            PluginJson.Read(data, FileName, "schemaVersion", "choices", "answers");
            if ((data["schemaVersion"] as JValue)?.Value as long? != 1)
            {
                throw new PackageException("It is from a newer version of this tool.");
            }
            var choices = data["choices"] as JObject ?? new JObject();
            var answers = data["answers"] as JObject ?? new JObject();
            TemplatePart.Check(choices, answers);
            return new PackageTemplate(name, choices, answers, folder);
        }

        /// <summary>Says how to fix a name, or returns an empty text.</summary>
        public static string GetNameProblem(string name)
        {
            return Regex.IsMatch(name.Trim(), NameRule) ? ""
                : "Use up to 50 letters, digits, spaces and hyphens, such as Office apps.";
        }

        /// <summary>Saves it for everybody who uses this Packages folder.</summary>
        /// <param name="packages">The Packages folder.</param>
        /// <param name="name">Its name.</param>
        /// <param name="replace">Replace the template that has this name.</param>
        public void Save(PackagesFolder packages, string name, bool replace)
        {
            name = name.Trim();
            string problem = GetNameProblem(name);
            if (problem.Length > 0) { throw new PackageException("The template's name: " + problem); }
            string home = FileStore.Combine(GetHome(packages), name);
            PackageLock.Wait(home, () => SaveReserved(name, home, replace));
        }

        private void SaveReserved(string name, string home, bool replace)
        {
            if (!replace && FileStore.FolderExists(home))
            {
                throw new PackageException("There is already a template " + name
                    + ". Replace it, or choose another name.");
            }
            // With a dot they are no template names, so nobody sees them in a list.
            string partial = home + ".new";
            FileStore.DeleteFolder(partial);
            try
            {
                foreach (string file in PackageScript.ListFiles((choices["scripts"] ?? new JArray()).Values<string>()))
                {
                    string place = FileStore.Combine(PackageScript.FolderName, file);
                    FileStore.CopyFile(FileStore.Combine(folder, place), FileStore.Combine(partial, place));
                }
                FileStore.WriteText(FileStore.Combine(partial, FileName), new JObject
                {
                    ["schemaVersion"] = 1, ["choices"] = choices.DeepClone(), ["answers"] = answers.DeepClone()
                }.ToString());
                FileStore.ReplaceFolder(partial, home);
            }
            finally
            {
                FileStore.DeleteFolder(partial);
            }
        }

        /// <summary>The name of the template that new packages start with in the wizard.</summary>
        public static string GetUsual(PackagesFolder packages)
        {
            return (string)packages.ReadSettings()[SettingName] ?? StandardName;
        }

        public static void SetUsual(PackagesFolder packages, string name)
        {
            string known = Find(packages, name).Name;
            packages.ChangeSettings(settings => settings[SettingName] = known);
        }

        private static bool IsSame(string one, string other) => one.Equals(other, StringComparison.OrdinalIgnoreCase);
    }
}
