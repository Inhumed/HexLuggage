using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Installers;

namespace Packaging.Packages
{
    /// <summary>
    /// Everything the package will do, worked out before anything is written.
    /// </summary>
    public sealed class PackagePlan
    {
        public string Name { get; private set; }
        public string Type { get; private set; }
        public string AppName { get; private set; }
        public string AppVersion { get; private set; }
        /// <summary>The contents of Package.json, without the list of files.</summary>
        public JObject Settings { get; private set; }
        /// <summary>How each choice was made, for the packager and Definition.json.</summary>
        public IReadOnlyDictionary<string, Finding> Findings => findings;

        /// <summary>When the deployment tool tries again. The package itself doesn't need it.</summary>
        internal JObject Retry { get; private set; }
        /// <summary>The answer about the app's own updater, for Definition.json.</summary>
        internal JObject Updater => options.Updater.Save();
        /// <summary>The template that the choices started with, for Definition.json. Null for none.</summary>
        internal JObject Template => options.Template.Length == 0 ? null
            : new JObject { ["name"] = options.Template, ["answers"] = options.TemplateAnswers };
        internal string Schedule => options.Start.Schedule;

        /// <summary>The transforms that the package uses, in their order.</summary>
        public IReadOnlyList<string> Transforms { get; private set; } = new string[0];

        /// <summary>The packager's own scripts, where they are now.</summary>
        internal IReadOnlyList<string> ScriptFiles { get; private set; } = new string[0];

        private readonly Dictionary<string, Finding> findings = new Dictionary<string, Finding>();
        private readonly Source source;
        private readonly PackageOptions options;

        private PackagePlan(Source source, PackageOptions options)
        {
            this.source = source;
            this.options = options;
        }

        public static PackagePlan Create(Source source, PackageOptions options)
        {
            var plan = new PackagePlan(source, options);
            plan.SetNames();
            if (options.UninstallName.Length > 0)
            {
                CheckPattern("The uninstall name (--uninstall-name)", options.UninstallName);
            }
            if (options.InstallAsUser) { plan.ThrowIfNotForUser(); }
            JObject main = options.CopyTo.Length > 0 ? plan.GetCopyStep()
                : source.Main.Kind == InstallerKind.Msi ? plan.GetMsiStep() : plan.GetExeStep();
            if (options.InstallAsUser) { main["runAs"] = "User"; }
            JObject[] scripts = plan.GetScriptSteps(main["actions"].Values<string>().ToArray());
            var steps = new JArray();
            if (options.RemoveOlder.Length > 0) { steps.Add(plan.GetOlderStep()); }
            foreach (JObject step in scripts.Where(step => (string)step["when"] == "Before")) { steps.Add(step); }
            JObject[] firewall = options.FirewallRules.Count > 0 ? plan.GetFirewallSteps() : new JObject[0];
            foreach (JObject step in firewall.Where(step => (string)step["when"] == "Before")) { steps.Add(step); }
            steps.Add(main);
            if (options.ShortcutTarget.Length > 0) { steps.Add(plan.GetShortcutStep()); }
            foreach (JObject step in firewall.Where(step => (string)step["when"] == "After")) { steps.Add(step); }
            if (options.AcceptLicense)
            {
                foreach (JObject step in plan.GetLicenseSteps()) { steps.Add(step); }
            }
            JObject updater = plan.GetUpdaterStep(main["actions"].Values<string>());
            if (updater != null) { steps.Add(updater); }
            foreach (JObject step in plan.GetAlsoRemoveSteps()) { steps.Add(step); }
            foreach (JObject step in scripts.Where(step => (string)step["when"] == "After")) { steps.Add(step); }
            plan.Settings = new JObject
            {
                ["schemaVersion"] = 1,
                ["packageId"] = plan.Name,
                // For the result file of each run, paths in firewall rules, and the packager's own scripts.
                ["version"] = plan.AppVersion,
                ["actions"] = new JArray(main["actions"].Values<string>()),
                ["detection"] = plan.GetDetection(),
                ["steps"] = steps
            };
            if (options.RemoveAfterRun.Count > 0 || plan.HasHiddenValues)
            {
                plan.Settings["removeAfterRun"] = plan.GetSecretFiles();
            }
            if (options.SkipInstalled) { plan.Settings["skipInstallFrom"] = plan.GetSkipVersion(); }
            plan.Retry = options.Start.GetRetry();
            options.Start.AddTo(plan.Settings, plan.findings, source, plan.GetWaitPrograms(),
                plan.GetOpenPattern(), options.CopyTo.Length > 0);
            return plan;
        }

        private static void CheckPattern(string what, string pattern)
        {
            string problem = NamePattern.GetProblem(pattern);
            if (problem.Length == 0) { return; }
            throw new PackageException(what + " can't be used: " + pattern + ". " + problem);
        }

        /// <summary>True when the package brings hidden values, so its scripts need the module for them.</summary>
        internal bool HasHiddenValues => HiddenValues.FindIn(source).Count > 0;

        private JArray GetSecretFiles()
        {
            // Hidden values are always removed, also when nobody asked for it (decision 0003).
            string[] files = options.RemoveAfterRun.Select(FindSecretFile).Concat(HiddenValues.FindIn(source))
                .Distinct().ToArray();
            findings["secret files"] = Chosen(string.Join("; ", files));
            // Only the install has them. Uninstall and repair must also work when they are gone.
            return new JArray(files.Select(file => new JObject
            {
                ["file"] = @"Files\" + file, ["neededFor"] = new JArray("Install")
            }));
        }

        private string FindSecretFile(string name)
        {
            string file = source.FindFile(name);
            if (file == null)
            {
                throw new PackageException("There is no file " + name + " in the folder, so it can't be removed after "
                    + "the run. Put it in one folder with the installer and choose that folder.");
            }
            bool isNeeded = new[] { MainFile }.Concat(Transforms).Concat(source.Patches)
                .Contains(file, StringComparer.OrdinalIgnoreCase);
            if (isNeeded)
            {
                throw new PackageException(file + " can't be removed after the run, because uninstall and repair need "
                    + "it too.");
            }
            return file;
        }

        private string GetSkipVersion()
        {
            CheckVersion("Skipping an app that is already installed");
            findings["already installed"] = Chosen("Install changes nothing when " + AppVersion
                + " or later is there");
            return AppVersion;
        }

        /// <summary>Stops when the package's version can't be compared with another one.</summary>
        private void CheckVersion(string reason)
        {
            if (!Regex.IsMatch(AppVersion, @"^\d{1,9}(\.\d{1,9}){0,3}$"))
            {
                throw new PackageException(reason + " needs a version of one to four "
                    + "numbers, such as 8.7.1. This package has: "
                    + (AppVersion.Length == 0 ? "no version" : AppVersion));
            }
        }

        private JObject GetUpdaterStep(IEnumerable<string> actions)
        {
            string problem = options.Updater.GetProblem();
            if (problem.Length > 0) { throw new PackageException("The app's own updates: " + problem); }
            findings["own updates"] = options.Updater.Describe();
            return options.Updater.CreateStep(actions);
        }

        private string GetOpenPattern()
        {
            // Windows puts a new version of a Store app beside the open one. Each user gets it at the next sign-in.
            if (UsesStoreApp(source, options)) { return ""; }
            // The folder of a copied program is known, and the package always looks there.
            if (!options.Start.WhenAppOpen || options.CopyTo.Length > 0) { return ""; }
            if (AppPattern.Value.Length > 0) { return AppPattern.Value; }
            throw new PackageException("Nothing shows what the app is called, so the package can't see whether it is "
                + "open. Enter its name, or the names of its programs.");
        }

        private IReadOnlyList<string> GetWaitPrograms()
        {
            string problem = PackageOptions.GetProgramsProblem(options.RefuseWhenOpen);
            if (problem.Length > 0) { throw new PackageException("Open programs: " + problem); }
            return PackageOptions.SplitPrograms(options.RefuseWhenOpen);
        }

        private void SetNames()
        {
            InstallerInfo facts = source.Facts;
            findings["app"] = options.AppName.Length > 0 ? Chosen(options.AppName) : source.AppName;
            findings["version"] = options.AppVersion.Length > 0 ? Chosen(options.AppVersion) : source.Version;
            AppName = findings["app"].Value;
            AppVersion = findings["version"].Value;

            Finding name = options.Name.Length > 0
                ? Chosen(options.Name)
                : Suggested(PackageName.Suggest(facts.Publisher.Value, AppName), "publisher and product");
            findings["name"] = name;
            if (name.Value.Length == 0)
            {
                throw new PackageException("The installer gives no good name for the package. Add --name "
                    + "Publisher.Product.");
            }
            if (!PackageName.IsValid(name.Value))
            {
                throw new PackageException("The name must look like Publisher.Product, with only letters, digits and "
                    + "hyphens: " + name.Value);
            }
            Name = name.Value;
            Type = options.Type;
        }

        private IReadOnlyList<string> GetTransforms()
        {
            if (options.Transforms == null) { return source.Transforms; }
            string missing = options.Transforms.FirstOrDefault(name =>
                !source.AllTransforms.Contains(name, StringComparer.OrdinalIgnoreCase));
            if (missing != null)
            {
                throw new PackageException("There is no transform " + missing + " beside the MSI. "
                    + (source.AllTransforms.Count == 0 ? "Put it in one folder with the MSI and choose that folder."
                        : "There is: " + string.Join(", ", source.AllTransforms)));
            }
            findings["transforms"] = Chosen(options.Transforms.Count == 0 ? "None"
                : string.Join(", ", options.Transforms));
            return options.Transforms;
        }

        /// <summary>The property that makes an MSI for the whole PC or one user choose the user.</summary>
        internal const string ForOneUser = "MSIINSTALLPERUSER";

        /// <summary>Says why an installer can't run as the signed-in user, or returns an empty text.</summary>
        /// <param name="main">The installer.</param>
        /// <param name="enteredScope">What the packager entered for ALLUSERS. Null for nothing.</param>
        public static string GetUserProblem(InstallerInfo main, string enteredScope)
        {
            const string other = " Use an installer that its maker offers for one user, or let the package install for "
                + "the whole PC.";
            if (main.Kind == InstallerKind.Msi && (enteredScope ?? main.AllUsers) == "1")
            {
                return "This MSI installs for the whole PC (ALLUSERS=1), and the signed-in user may not do that."
                    + other;
            }
            return main.NeedsAdministrator ? "Windows only starts this installer with administrator rights, which the "
                + "signed-in user does not get." + other : "";
        }

        /// <summary>
        /// Inno Setup asks for an administrator only after it has started, and its file doesn't show that. So this
        /// warns about each one whose maker doesn't call it a user installer. Empty when there is nothing to say.
        /// </summary>
        public static string GetUserWarning(InstallerInfo main)
        {
            bool isNamed = (main.FileName + " " + main.Name.Value).IndexOf("user", StringComparison.OrdinalIgnoreCase)
                >= 0;
            return main.Kind != InstallerKind.InnoSetup || isNamed ? ""
                : "This file doesn't say whether it can install for one user. If it can't, it asks for an "
                    + "administrator, nobody answers, and the install fails. Ask its maker for the user installer, as "
                    + "VSCodeUserSetup is for Visual Studio Code, and test it as a user without administrator rights.";
        }

        /// <summary>Who can read the files that the package removes after the run, and where BMC puts it.</summary>
        public static string GetSecretNote(bool asUser)
        {
            return asUser ? "The app installs as the signed-in user, who can read them until then. So this package "
                + "can't go to BMC's folder that users can't open."
                : "From the start, only administrators can read them. BMC puts the package in the folder that users "
                    + "can't open, unless you change that for its rules.";
        }

        /// <summary>Why such a package has no shortcut of its own.</summary>
        public const string NoUserShortcut = "An app that installs as the signed-in user can't get a desktop shortcut "
            + "from the package yet. Most of these installers make one themselves.";

        /// <summary>Stops when the app can't be installed for the signed-in user only.</summary>
        private void ThrowIfNotForUser()
        {
            if (options.CopyTo.Length > 0)
            {
                throw new PackageException("The package copies this program to %ProgramFiles%, where the signed-in "
                    + "user may not write. So it can't install as that user.");
            }
            if (options.ShortcutTarget.Length > 0) { throw new PackageException(NoUserShortcut); }
            options.Properties.TryGetValue("ALLUSERS", out string scope);
            string problem = GetUserProblem(source.Main, scope);
            if (problem.Length > 0) { throw new PackageException(problem); }
            findings["installs as"] = Chosen("The signed-in user, for that user only");
        }

        /// <summary>Says why a package can't set an MSI property, or returns an empty text.</summary>
        /// <param name="name">The property's name, without its value.</param>
        public static string GetPropertyProblem(string name)
        {
            // The wrapper refuses the same ones. Windows Installer takes no others from outside.
            const string valid = "^[A-Z_][A-Z0-9_.]*$";
            if (Regex.IsMatch(name, valid)) { return ""; }
            string capitals = name.ToUpperInvariant();
            return Regex.IsMatch(capitals, valid)
                ? "The MSI property " + name + " must be in capital letters: " + capitals
                    + ". Windows Installer takes no others from outside."
                : name + " can't be an MSI property. Its name has only capital letters, digits, _ and dots.";
        }

        private JObject GetMsiStep()
        {
            if (options.InstallArguments != null)
            {
                throw new PackageException("An MSI takes --property NAME=value instead of --install-arguments.");
            }
            if (options.UninstallArguments.Length > 0 && options.UninstallName.Length == 0)
            {
                throw new PackageException("The package removes an MSI itself, without arguments of yours. "
                    + "--uninstall-arguments needs --uninstall-name here.");
            }
            string problem = options.Properties.Keys.Select(GetPropertyProblem).FirstOrDefault(text => text.Length > 0);
            if (problem != null) { throw new PackageException(problem); }
            findings["install"] = Recognized("/qn /norestart", "Windows Installer");
            JObject step = options.AllowRepair ? StartStep("Msi", "Install", "Uninstall", "Repair")
                : StartStep("Msi", "Install", "Uninstall");
            if (options.AllowRepair) { findings["repair"] = Chosen("the same MSI"); }
            step["file"] = MainFile;
            Transforms = GetTransforms();
            if (Transforms.Count > 0) { step["transforms"] = new JArray(Transforms); }
            if (source.Patches.Count > 0) { step["patches"] = new JArray(source.Patches); }
            JObject properties = JObject.FromObject(options.Properties);
            // Windows Installer ignores it in an MSI that is always for one user.
            if (options.InstallAsUser && properties[ForOneUser] == null) { properties[ForOneUser] = "1"; }
            if (properties.Count > 0) { step["properties"] = properties; }
            Finding folder = source.Main.InstallFolderProperty;
            if (AllowsOtherFolder && Regex.IsMatch(folder.Value, "^[A-Z_][A-Z0-9_.]*$"))
            {
                step["installFolderProperty"] = folder.Value;
                findings["install folder"] = folder;
            }
            if (options.UninstallName.Length > 0)
            {
                step["uninstall"] = GetUninstallByName();
            }
            else
            {
                findings["uninstall"] = Recognized("the same MSI", "Windows Installer");
            }
            return step;
        }

        private JObject GetCopyStep()
        {
            ThrowIfNotForCopy();
            CheckVersion("A program without an installer");
            string suggested = ProgramFolder.Suggest(AppName);
            string folder = options.CopyTo == PackageOptions.SuggestedFolder ? suggested : options.CopyTo;
            string problem = ProgramFolder.GetProblem(folder);
            if (problem.Length > 0) { throw new PackageException("The program's folder: " + problem); }
            findings["copied to"] = folder == suggested ? Suggested(folder, "the app's name") : Chosen(folder);
            findings["uninstall"] = Recognized("Removes that folder", "the package");
            if (options.AddToPath) { findings["path"] = Chosen("The folder is in the PATH"); }
            JObject step = StartStep("Copy", "Install", "Uninstall");
            step["file"] = MainFile;
            step["folder"] = folder;
            step["name"] = AppName;
            step["version"] = AppVersion;
            if (source.Facts.Publisher.Value.Length > 0) { step["publisher"] = source.Facts.Publisher.Value; }
            if (options.AddToPath) { step["addToPath"] = true; }
            return step;
        }

        /// <summary>Stops when a choice only makes sense for an installer.</summary>
        private void ThrowIfNotForCopy()
        {
            if (source.Main.Kind == InstallerKind.Msi)
            {
                throw new PackageException("An MSI is an installer, so copying it to the PC doesn't install the app.");
            }
            string wrong = options.InstallArguments != null ? "silent arguments (--install-arguments)"
                : options.Properties.Count > 0 ? "properties (--property)"
                : options.Transforms?.Count > 0 ? "transforms (--transform)"
                : options.UninstallName.Length > 0 ? "a name to uninstall (--uninstall-name)"
                : options.UninstallArguments.Length > 0 ? "uninstall arguments (--uninstall-arguments)"
                : options.DetectFile.Length > 0 ? "a file to detect it by (--detect-file)"
                : options.AllowRepair ? "Repair (--allow-repair)" : "";
            if (wrong.Length > 0)
            {
                throw new PackageException("The package copies this program and runs no installer, so it can't use "
                    + wrong + ".");
            }
        }

        private IEnumerable<JObject> GetLicenseSteps()
        {
            ProgramLicense license = ProgramLicense.Find(source);
            if (license == null)
            {
                throw new PackageException("The tool doesn't know how this program remembers that its license was "
                    + "accepted. It only knows that for the Sysinternals tools.");
            }
            findings["license"] = Chosen(license.Name + " for every user of the PC");
            return license.Keys.Select(key =>
            {
                JObject step = StartStep("UserSetting", "Install", "Uninstall");
                step["when"] = "After";
                step["timeoutMinutes"] = 1;
                step["name"] = license.Name + " (" + key + ")";
                step["key"] = key;
                step["valueName"] = license.ValueName;
                step["value"] = 1;
                return step;
            });
        }

        private JObject GetExeStep()
        {
            if (options.Properties.Count > 0)
            {
                throw new PackageException("--property only works for an MSI. Use --install-arguments for an EXE.");
            }
            if (options.Transforms?.Count > 0)
            {
                throw new PackageException("--transform only works for an MSI, and this package runs an EXE.");
            }
            if (options.AllowRepair)
            {
                throw new PackageException("Only a package that runs an MSI can repair the app.");
            }
            SilentMethod method = SilentMethod.For(source.Main, options.InstallAsUser);
            Finding install = options.InstallArguments != null ? Chosen(options.InstallArguments) : method.Install;
            findings["install"] = install;
            if (options.InstallArguments == null && install.Certainty != Certainty.Recognized)
            {
                string hint = install.Value.Length == 0 ? "" : " This kind often takes " + install.Value + ".";
                throw new PackageException("The silent install arguments are not known for this installer." + hint
                    + " Add --install-arguments.");
            }

            JObject uninstall = GetExeUninstall();
            JObject step = uninstall == null ? StartStep("Exe", "Install") : StartStep("Exe", "Install", "Uninstall");
            step["file"] = MainFile;
            step["arguments"] = new JObject { ["Install"] = install.Value };
            if (AllowsOtherFolder && method.FolderArgument.Length > 0 && options.InstallArguments == null)
            {
                step["installFolderArgument"] = method.FolderArgument;
                findings["install folder"] = Recognized(method.FolderArgument, method.Install.Source);
            }
            if (uninstall != null) { step["uninstall"] = uninstall; }
            return step;
        }

        private JObject GetExeUninstall()
        {
            if (options.UninstallName.Length == 0 && source.Main.Kind == InstallerKind.WixBundle)
            {
                return GetUninstallByFile("/uninstall /quiet /norestart", "WiX bundle");
            }
            if (options.UninstallName.Length == 0 && source.Main.StoreApp.Length > 0)
            {
                return GetUninstallByFile(source.Main.PreparedUninstall, source.Main.PreparedInstall.Source);
            }
            if (AppPattern.Value.Length > 0) { return GetUninstallByName(); }
            if (options.UninstallArguments.Length > 0)
            {
                throw new PackageException("Nothing shows what the app is called, so the package can't find it to "
                    + "remove it. --uninstall-arguments needs --app-name or --uninstall-name here.");
            }
            findings["uninstall"] = Finding.Missing;
            return null;
        }

        /// <param name="usual">The arguments when the packager entered none.</param>
        /// <param name="from">Where those come from.</param>
        private JObject GetUninstallByFile(string usual, string from)
        {
            bool isChosen = options.UninstallArguments.Length > 0 && options.UninstallArguments != usual;
            string arguments = isChosen ? options.UninstallArguments : usual;
            string text = "the same file with " + arguments;
            // A rebuild keeps the arguments only when they came from the packager.
            findings["uninstall"] = isChosen ? Chosen(text) : Recognized(text, from);
            return new JObject { ["file"] = MainFile, ["arguments"] = arguments };
        }

        private JObject GetUninstallByName()
        {
            findings["uninstall"] = new Finding("what Windows lists as " + AppPattern.Value, AppPattern.Certainty,
                AppPattern.Source);
            var uninstall = new JObject { ["namePattern"] = AppPattern.Value };
            string arguments = options.UninstallArguments.Length > 0 ? options.UninstallArguments
                : source.Main.PreparedUninstall;
            if (arguments.Length > 0) { uninstall["arguments"] = arguments; }
            return uninstall;
        }

        private IEnumerable<JObject> GetAlsoRemoveSteps()
        {
            if (source.Main.AlsoRemove.Count == 0) { yield break; }
            findings["also removed"] = Recognized(string.Join("; ", source.Main.AlsoRemove),
                source.Main.PreparedInstall.Source);
            foreach (string name in source.Main.AlsoRemove)
            {
                JObject step = StartStep("RemoveApp", "Uninstall");
                step["when"] = "After";
                step["namePattern"] = NamePattern.Create(name, NameMatch.Exact);
                yield return step;
            }
        }

        /// <summary>True when the package looks for an app in Store format, which Windows lists nowhere.</summary>
        public static bool UsesStoreApp(Source source, PackageOptions options)
        {
            return source.Main.StoreApp.Length > 0 && options.DetectFile.Length == 0
                && options.UninstallName.Length == 0;
        }

        /// <summary>True when Windows lists the app under a code that the installer holds.</summary>
        public static bool HasOwnCode(Source source)
        {
            return source.Facts.ProductCode.Length > 0 || source.Main.BundleId.Length > 0;
        }

        // A packager who enters a name does that because the code changes, such as for an app that updates itself. Then
        // the code would also miss the app here.
        private JToken GetDetection()
        {
            InstallerInfo facts = source.Facts;
            string minimum = options.MinimumVersion;
            var needed = new List<JObject>();
            JObject rule;
            if (options.CopyTo.Length > 0)
            {
                // The package writes this entry itself, as the last thing of the install.
                rule = new JObject
                {
                    ["registryKey"] = AppListKey + @"\Packaging." + Name, ["valueName"] = "DisplayVersion"
                };
                if (minimum.Length == 0) { minimum = AppVersion; }
                needed.Add(new JObject { ["file"] = CopiedProgram });
                findings["detection"] = Recognized("Its entry in Windows' list of installed apps, and " + CopiedProgram,
                    "the package");
            }
            else if (options.DetectFile.Length > 0)
            {
                rule = new JObject { ["file"] = options.DetectFile };
                findings["detection"] = Chosen("file " + options.DetectFile);
            }
            else if (UsesStoreApp(source, options))
            {
                rule = new JObject { ["provisionedApp"] = source.Main.StoreApp };
                findings["detection"] = Recognized("the Store app " + source.Main.StoreApp + " for every user",
                    source.Main.PreparedInstall.Source);
                // Windows can have an older one from the start, so only the version shows that this one is there.
                if (minimum.Length == 0) { minimum = AppVersion; }
            }
            else if (HasOwnCode(source) && options.UninstallName.Length == 0)
            {
                // Windows lists a WiX bundle under its own code, in the same way as an MSI.
                string code = facts.ProductCode.Length > 0 ? facts.ProductCode : source.Main.BundleId;
                rule = new JObject { ["productCode"] = code };
                findings["detection"] = Recognized("product code " + code, "the installer");
                // The product code stays the same after a patch, so only the version shows that it is there.
                if (minimum.Length == 0 && source.HasPatch) { minimum = AppVersion; }
            }
            else if (AppPattern.Value.Length > 0)
            {
                rule = new JObject { ["namePattern"] = AppPattern.Value };
                findings["detection"] = new Finding("an installed app named like " + AppPattern.Value,
                    AppPattern.Certainty, AppPattern.Source);
            }
            else
            {
                throw new PackageException("Nothing shows how to detect this app. Add --detect-file or "
                    + "--uninstall-name.");
            }
            if (minimum.Length > 0)
            {
                rule["minimumVersion"] = minimum;
                findings["oldest version"] = options.MinimumVersion.Length > 0
                    ? Chosen(minimum + ", an older one doesn't count as installed")
                    : Recognized(minimum + ", an older one doesn't count as installed", "this version");
            }
            if (options.AlsoDetect.Count > 0)
            {
                JObject[] more = options.AlsoDetect
                    .Select(line => DetectionRule.Parse(line, options.InstallAsUser)).ToArray();
                findings["also needed"] = Chosen(string.Join("; ", more.Select(DetectionRule.Write)));
                needed.AddRange(more);
            }
            // The app's own rule stays first, because the wrapper reads the version from the first one that has it.
            return needed.Count == 0 ? (JToken)rule : new JArray(new[] { rule }.Concat(needed));
        }

        private JObject GetShortcutStep()
        {
            string name = options.ShortcutName.Length > 0 ? options.ShortcutName : ShortcutName.Suggest(AppName);
            string problem = ShortcutName.GetProblem(name);
            if (problem.Length > 0) { throw new PackageException("Desktop shortcut '" + name + "': " + problem); }
            // One step does both, so Uninstall always removes the name that Install created.
            JObject step = StartStep("Shortcut", "Install", "Uninstall");
            step["when"] = "After";
            step["timeoutMinutes"] = 1;
            step["name"] = name;
            // Of a copied program, the package knows where it is.
            string target = FindsProgram && options.CopyTo.Length > 0 ? CopiedProgram
                : FindsProgram ? "" : options.ShortcutTarget;
            if (target.Length == 0) { step["appName"] = PackageName.RemoveVersion(AppName); }
            else { step["target"] = target; }
            step["desktop"] = options.ShortcutForEveryone ? "Everyone" : "EachUser";
            if (!options.KeepInstallerShortcut) { step["removeInstallerShortcut"] = true; }
            if (options.ShortcutOnRequest) { step["onRequest"] = true; }
            string place = options.ShortcutForEveryone ? "the public desktop" : "each user's own desktop";
            findings["desktop shortcut"] = Chosen(name + ", on " + place + ", opens "
                + (target.Length == 0 ? "the program that it finds after the install" : target)
                + (options.ShortcutOnRequest ? ", only with -DesktopShortcut" : ""));
            return step;
        }

        private JObject GetOlderStep()
        {
            CheckVersion("Removing older versions");
            bool usesOwnName = options.RemoveOlder == PackageOptions.OwnName;
            string pattern = usesOwnName ? AppPattern.Value : options.RemoveOlder;
            if (pattern.Length == 0)
            {
                throw new PackageException("Nothing shows what the older versions are called. Enter their name.");
            }
            CheckPattern("The name of the older versions (--remove-older)", pattern);
            JObject step = StartStep("RemoveOldVersions", "Install");
            step["when"] = "Before";
            step["namePattern"] = pattern;
            step["belowVersion"] = AppVersion;
            if (options.InstallAsUser) { step["runAs"] = "User"; }
            findings["older versions"] = Chosen("Before the install, removes what Windows lists as " + pattern
                + " with a version below " + AppVersion);
            return step;
        }

        private JObject[] GetFirewallSteps()
        {
            string problem = FirewallRule.GetProblem(options.FirewallRules);
            if (problem.Length > 0) { throw new PackageException("Firewall rule " + problem); }
            string name = PackageName.RemoveVersion(AppName);
            JObject[] rules = options.FirewallRules.Select(line => FirewallRule.Read(line, name)).ToArray();
            findings["firewall rules"] = Chosen(string.Join("; ", rules.Select(FirewallRule.Write))
                + (options.FirewallRules.Any(FirewallRule.NeedsVersion)
                    ? ", where " + FirewallRule.Version + " is " + AppVersion : "")
                + (options.FirewallBeforeInstall ? ", added before the install" : "")
                + (options.ReplaceFirewallRules ? ", instead of other rules for the same programs" : ""));
            if (!options.FirewallBeforeInstall)
            {
                return new[] { StartFirewallStep("After", rules, "Install", "Uninstall") };
            }
            // The uninstall always takes them away at the end, so the app keeps its rules when that fails.
            return new[]
            {
                StartFirewallStep("Before", rules, "Install"), StartFirewallStep("After", rules, "Uninstall")
            };
        }

        private JObject StartFirewallStep(string when, JObject[] rules, params string[] actions)
        {
            JObject step = StartStep("Firewall", actions);
            step["when"] = when;
            step["timeoutMinutes"] = 1;
            step["rules"] = new JArray(rules.Select(rule => rule.DeepClone()));
            if (options.ReplaceFirewallRules && actions.Contains("Install")) { step["replaceOthers"] = true; }
            return step;
        }

        private JObject[] GetScriptSteps(IReadOnlyList<string> actions)
        {
            if (options.Scripts.Count == 0) { return new JObject[0]; }
            IReadOnlyList<PackageScript> scripts = PackageScript.Parse(options.Scripts, actions);
            ScriptFiles = scripts.Select(script => script.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            findings["scripts"] = Chosen(string.Join("; ", scripts.Select(script =>
                PackageScript.Write(script.When, script.Actions, script.FileName))));
            return scripts.Select(script =>
            {
                JObject step = StartStep("Script", script.Actions.ToArray());
                step["when"] = script.When;
                step["file"] = script.FileName;
                return step;
            }).ToArray();
        }

        private JObject StartStep(string kind, params string[] actions)
        {
            return new JObject
            {
                ["kind"] = kind,
                ["when"] = "Main",
                ["actions"] = new JArray(actions),
                ["timeoutMinutes"] = options.TimeoutMinutes
            };
        }

        private const string AppListKey = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

        /// <summary>Where the main program of a copied app is on the PC.</summary>
        private string CopiedProgram => (options.CopyTo == PackageOptions.SuggestedFolder
            ? ProgramFolder.Suggest(AppName) : options.CopyTo) + "\\" + MainFile;

        private bool FindsProgram => options.ShortcutTarget == PackageOptions.FindProgram;

        /// <summary>
        /// A file rule, and a shortcut or firewall rule with a fixed path, point to the usual folder and would miss the
        /// app elsewhere.
        /// </summary>
        private bool AllowsOtherFolder => options.DetectFile.Length == 0
            && options.AlsoDetect.All(line => DetectionRule.Parse(line, options.InstallAsUser)["file"] == null)
            && options.FirewallRules.All(line => !FirewallRule.HasProgram(line))
            && (options.ShortcutTarget.Length == 0 || FindsProgram);

        /// <summary>The main installer's path inside the Files folder.</summary>
        private string MainFile
        {
            get
            {
                if (source.Folder.Length == 0) { return source.Main.FileName; }
                string root = Files.LongPath.Shorten(Files.LongPath.Extend(source.Folder)).TrimEnd('\\', '/');
                return source.Main.Path.Substring(root.Length + 1);
            }
        }

        private Finding AppPattern
        {
            get
            {
                if (options.UninstallName.Length > 0) { return Chosen(options.UninstallName); }
                string pattern = NamePattern.Suggest(AppName, source.Facts.Publisher.Value);
                return pattern.Length == 0 ? Finding.Missing : Suggested(pattern, "the installer's product name");
            }
        }

        private static Finding Chosen(string value) => new Finding(value, Certainty.Recognized, "you");

        private static Finding Recognized(string value, string from) => new Finding(value, Certainty.Recognized, from);

        private static Finding Suggested(string value, string from) => new Finding(value, Certainty.Suggested, from);
    }

    /// <summary>The known silent arguments of one kind of EXE installer.</summary>
    public sealed class SilentMethod
    {
        private SilentMethod(Finding install, string folderArgument)
        {
            Install = install;
            FolderArgument = folderArgument;
        }

        public Finding Install { get; }
        /// <summary>The argument for another install folder, with {path} in it. Empty when there is none.</summary>
        public string FolderArgument { get; }

        // Installers that open the app after a silent install, and the task that does it. Each maker names that task
        // itself. Source: https://github.com/microsoft/vscode/blob/main/build/win32/code.iss
        private static readonly Dictionary<string, string> StartTasks = new Dictionary<string, string>
        {
            [@"^(Microsoft )?Visual Studio Code\b"] = "runcode"
        };

        /// <param name="main">The installer.</param>
        /// <param name="forUser">It installs for the user who runs it.</param>
        public static SilentMethod For(InstallerInfo main, bool forUser = false)
        {
            // A rule that prepared the installer knows more than its kind says.
            if (main.PreparedInstall.Value.Length > 0) { return new SilentMethod(main.PreparedInstall, ""); }
            InstallerKind kind = main.Kind;
            string task = StartTasks.Where(entry => Regex.IsMatch(main.Name.Value, entry.Key, RegexOptions.IgnoreCase))
                .Select(entry => entry.Value).FirstOrDefault();
            // Inno Setup ignores the last one when the installer has no choice between one user and the whole PC.
            // https://jrsoftware.org/ishelp/topic_setupcmdline.htm
            string inno = "/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART" + (forUser ? " /CURRENTUSER" : "")
                + (task == null ? "" : " /MERGETASKS=!" + task);
            switch (kind)
            {
                case InstallerKind.WixBundle: return Known("/quiet /norestart", "WiX bundle", "");
                case InstallerKind.InnoSetup:
                    return Known(inno, "Inno Setup", "/DIR=\"{path}\"");
                case InstallerKind.Nsis: return Known("/S", "NSIS", "/D={path}");
                case InstallerKind.InstallShield:
                    return new SilentMethod(new Finding("/s /v\"/qn\"", Certainty.Suggested, "InstallShield"), "");
                default: return new SilentMethod(Finding.Missing, "");
            }
        }

        private static SilentMethod Known(string install, string source, string folderArgument)
        {
            return new SilentMethod(new Finding(install, Certainty.Recognized, source), folderArgument);
        }
    }
}
