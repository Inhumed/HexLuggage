using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>The options, the review, the build and the settings page.</summary>
    internal sealed partial class PackageWindow
    {
        // ----- Step 4: options -----

        private void FillDetection()
        {
            SetVisible("DetectFilePanel", !Copies);
            SetVisible("RepairPanel", PackageEntries.RunsMsi(source));
            SetVisible("OpenAppCheck", !Copies);
            SetVisible("OpenAppHint", !Copies);
            SetVisible("CopyOpenText", Copies);
            if (Copies)
            {
                Find<TextBlock>("DetectionText").Text = "The package lists the app in Windows itself, with its "
                    + "version. It finds the app by that entry and by the program's file.";
                return;
            }
            if (source.Main.StoreApp.Length > 0 && GetText("UninstallName").Length == 0)
            {
                Find<TextBlock>("DetectionText").Text = "This app has Store format. The package looks whether Windows "
                    + "has this version or a later one ready for every user, under the name " + source.Main.StoreApp
                    + ".";
                return;
            }
            bool usesCode = PackagePlan.HasOwnCode(source) && GetText("UninstallName").Length == 0;
            Find<TextBlock>("DetectionText").Text = usesCode
                ? "The package finds the app by its product code. An app that updates itself, such as Chrome, gets a "
                    + "new code. For such an app, go back and enter its name for the uninstall. It is used here too."
                : "The package finds the app by its name in Windows, the same one as for the uninstall. Enter the "
                    + "oldest version below if an older one should count as not installed.";
        }

        /// <summary>Adds a line for a script that the packager picks. When it runs can be changed in the line.</summary>
        private void AddScript()
        {
            string path = Browse.ForScript();
            if (path == null) { return; }
            var box = Find<TextBox>("ScriptsBox");
            string line = PackageScript.Write("After", new[] { "install" }, path);
            box.Text = string.Join(Environment.NewLine, PackageEntries.SplitLines(box.Text).Concat(new[] { line }));
            box.Focus();
            box.Select(box.Text.Length - line.Length, "After".Length);
        }

        private async Task<bool> CheckOptions()
        {
            bool isGood = CheckOnTab("TimeTab", "Timeout", EntryChecks.GetTimeoutProblem(GetText("Timeout")));
            isGood &= CheckOnTab("DetectionTab", "MinimumVersion",
                EntryChecks.GetVersionProblem(GetText("MinimumVersion")));
            bool asUser = !Copies && IsChecked("AsUserBox");
            string file = GetText("DetectFile");
            isGood &= CheckOnTab("DetectionTab", "DetectFile",
                Copies || file.Length == 0 ? "" : DetectionRule.GetAppFileProblem(file, asUser));
            isGood &= CheckOnTab("DetectionTab", "AlsoDetect",
                DetectionRule.GetProblem(PackageEntries.SplitLines(GetText("AlsoDetect")), asUser));
            isGood &= CheckOnTab("OpenTab", "OpenPrograms", PackageOptions.GetProgramsProblem(GetText("OpenPrograms")));
            isGood &= CheckStart();
            isGood &= CheckOnTab("UpdatesTab", "UpdaterReason", ReadUpdater().GetProblem());
            isGood &= CheckOnTab("SecretTab", "SecretFiles",
                EntryChecks.GetFilesProblem(GetText("SecretFiles"), source));
            isGood &= CheckOnTab("ExtraTab", "RemoveOlder", IsChecked("RemoveOlderCheck")
                ? EntryChecks.GetPatternProblem(GetText("RemoveOlder"), false) : "");
            var actions = new List<string> { "Install", "Uninstall" };
            if (PackageEntries.RunsMsi(source) && IsChecked("RepairCheck")) { actions.Add("Repair"); }
            isGood &= CheckOnTab("ExtraTab", "Scripts",
                PackageScript.GetProblem(PackageEntries.SplitLines(GetText("Scripts")), actions));
            isGood &= CheckOnTab("ExtraTab", "Firewall",
                FirewallRule.GetProblem(PackageEntries.SplitLines(GetText("Firewall"))));
            isGood &= CheckOnTab("ShortcutTab", "ShortcutName",
                !IsChecked("ShortcutCheck") ? "" : asUser ? PackagePlan.NoUserShortcut
                    : ShortcutName.GetProblem(GetText("ShortcutName")));
            bool needsProgram = IsChecked("ShortcutCheck") && IsChecked("EnterProgramRadio");
            isGood &= CheckOnTab("ShortcutTab", "Shortcut",
                needsProgram ? DetectionRule.GetFileProblem(GetText("Shortcut")) : "");
            if (!isGood) { return false; }

            PackageEntries entries = ReadEntries();
            try
            {
                options = entries.ToOptions(source);
                KeepTemplate();
                plan = PackagePlan.Create(source, options);
                string build = FileStore.Combine(packages.GetGenerated(plan.Type, plan.Name), "Build");
                SettingsVerdict verdict = await RunInBackground("Checking your choices", "Checking the settings", false,
                    stop =>
                    {
                        replacesBuild = FileStore.FolderExists(build);
                        return wrapper.Check(plan.Settings);
                    });
                if (verdict.Problem.Length == 0) { return true; }
                ShowPage("Options");
                ShowPageMessage(ResultState.Error, "The package would not work",
                    "The wrapper says: " + verdict.Problem);
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowPage("Options");
                ShowError("The package can't be made like this", error);
            }
            return false;
        }

        // The field may be on a hidden tab, so a problem opens that tab.
        private bool CheckOnTab(string tab, string field, string problem)
        {
            if (problem.Length > 0)
            {
                Find<TabControl>("OptionTabs").SelectedItem = Find<TabItem>(tab);
                UpdateLayout();
                ShowPageMessage(ResultState.Error, "Check the tab " + Find<TabItem>(tab).Header, "");
            }
            return ShowFieldProblem(field, problem);
        }

        private PackageEntries ReadEntries()
        {
            var entries = new PackageEntries
            {
                AppName = GetText("AppName"),
                AppVersion = GetText("AppVersion"),
                Name = GetText("Name"),
                Type = (string)Find<ComboBox>("TypeCombo").SelectedItem,
                InstallArguments = GetText("Install"),
                HasNoArguments = IsChecked("NoArgumentsCheck"),
                Properties = GetText("Properties"),
                Transforms = Find<ItemsControl>("TransformList").Items.Cast<TickRow>().Where(row => row.IsChosen)
                    .Select(row => row.Name).ToArray(),
                UninstallName = GetText("UninstallName"),
                UninstallArguments = GetText("UninstallArguments"),
                Copies = Copies,
                CopyTo = GetText("CopyTo"),
                AddToPath = IsChecked("AddToPathCheck"),
                AcceptLicense = IsChecked("AcceptLicenseCheck"),
                AcceptMsiLicense = IsChecked("AcceptMsiLicenseCheck"),
                HasShortcut = IsChecked("ShortcutCheck"),
                FindsProgram = IsChecked("FindProgramRadio"),
                ShortcutTarget = GetText("Shortcut"),
                ShortcutForEveryone = IsChecked("PublicDesktopRadio"),
                KeepInstallerShortcut = !IsChecked("RemoveInstallerShortcutCheck"),
                ShortcutName = GetText("ShortcutName"),
                ShortcutOnRequest = IsChecked("ShortcutRequestRadio"),
                DetectFile = GetText("DetectFile"),
                MinimumVersion = GetText("MinimumVersion"),
                AlsoDetect = GetText("AlsoDetect"),
                InstallAsUser = IsChecked("AsUserBox"),
                SkipInstalled = IsChecked("SkipInstalledCheck"),
                AllowRepair = IsChecked("RepairCheck"),
                RefuseWhenOpen = GetText("OpenPrograms"),
                SecretFiles = GetText("SecretFiles"),
                RemovesOlder = IsChecked("RemoveOlderCheck"),
                RemoveOlder = GetText("RemoveOlder"),
                Scripts = GetText("Scripts"),
                FirewallRules = GetText("Firewall"),
                FirewallBeforeInstall = IsChecked("FirewallBeforeCheck"),
                ReplaceFirewallRules = IsChecked("FirewallReplaceCheck"),
                Timeout = GetText("Timeout")
            };
            ReadStart(entries);
            entries.Updater = ReadUpdater();
            return entries;
        }

        // ----- Step 5: review and build -----

        protected override IList<Row> GetReview()
        {
            if (plain != null) { return GetPlainReview(); }
            string shortcut = options.ShortcutTarget.Length == 0 ? "None"
                : plan.Findings["desktop shortcut"].Value + (options.ShortcutOnRequest ? "" : ", always");
            var rows = new List<Row>
            {
                new Row("App", plan.AppName + " " + plan.AppVersion),
                new Row("Package", plan.Name + ", in " + plan.Type),
                new Row(Copies ? "Main program" : "Runs", source.Main.FileName),
                new Row("Signed by", GetSignatureText()),
                Copies ? new Row("Copied to", GetChoice("copied to")) : new Row("Install", GetChoice("install"))
            };
            if (Copies)
            {
                rows.Add(new Row("PATH", options.AddToPath ? plan.Findings["path"].Value : "Not changed"));
                rows.Add(new Row("License", options.AcceptLicense ? plan.Findings["license"].Value
                    : "Not accepted. The program may ask each user"));
            }
            MsiLicense license = PackageEntries.RunsMsi(source) ? MsiLicense.Find(source) : null;
            if (license != null)
            {
                options.Properties.TryGetValue(license.Property, out string answer);
                rows.Add(new Row("License", answer == license.Value ? "Accepted for every user of the PC"
                    : "Not accepted. The app asks each user at the first start"));
            }
            if (!Copies)
            {
                rows.Add(new Row("Installs as", options.InstallAsUser
                    ? ("The signed-in user, for that user only. The package itself still runs as SYSTEM. "
                        + PackagePlan.GetUserWarning(source.Main)).Trim()
                    : "SYSTEM, for the whole PC"));
            }
            rows.AddRange(plan.Transforms.Select(name => new Row("Transform", name)));
            rows.AddRange(options.Properties.Select(pair => new Row("MSI property", pair.Key + "=" + pair.Value)));
            rows.Add(new Row("Uninstall", GetChoice("uninstall")
                + (options.UninstallArguments.Length > 0 ? ", with " + options.UninstallArguments : "")));
            rows.Add(new Row("Detection", GetChoice("detection")
                + (options.MinimumVersion.Length > 0 ? ", version " + options.MinimumVersion + " or later" : "")));
            if (plan.Findings.TryGetValue("secret files", out Finding secrets))
            {
                rows.Add(new Row("Removed after the run", secrets.Value + ". "
                    + PackagePlan.GetSecretNote(options.InstallAsUser)));
            }
            if (options.AlsoDetect.Count > 0) { rows.Add(new Row("Also needed", plan.Findings["also needed"].Value)); }
            rows.Add(new Row("Already installed",
                options.SkipInstalled ? plan.Findings["already installed"].Value : "Installs again"));
            rows.AddRange(GetStartRows());
            rows.Add(new Row("Its own updates", plan.Findings["own updates"].Value));
            rows.Add(new Row("Repair", options.AllowRepair ? "Allowed, with " + GetChoice("repair") : "Not allowed"));
            rows.Add(new Row("Desktop shortcut", shortcut));
            rows.Add(new Row("Older versions", plan.Findings.TryGetValue("older versions", out Finding older)
                ? older.Value
                : Copies ? "This version takes the place of the one in the folder" : "Left to the installer"));
            rows.Add(new Row("Your own scripts",
                plan.Findings.TryGetValue("scripts", out Finding scripts) ? scripts.Value : "None"));
            rows.Add(new Row("Firewall rules",
                plan.Findings.TryGetValue("firewall rules", out Finding rules) ? rules.Value : "None"));
            rows.Add(new Row("Time limit", options.TimeoutMinutes + " minutes"));
            if (options.Template.Length > 0) { rows.Add(new Row("Template", options.Template)); }
            if (opened != null) { rows.Add(new Row("Started from", DescribeOrigin(opened))); }
            rows.Add(GetAddressRow());
            rows.Add(new Row("Is made in", packages.GetGenerated(plan.Type, plan.Name)));
            rows.Add(new Row("Earlier build", replacesBuild ? "There is one. It will be replaced" : "None"));
            return rows;
        }

        private Row GetAddressRow()
        {
            string address = GetText("FoundAddress");
            return new Row("Download address", address.Length > 0 ? address : "None yet. Step 2 can save it");
        }

        /// <summary>Which build the choices came from, and what is different in the package's other build.</summary>
        private static string DescribeOrigin(SavedPackage package)
        {
            string origin = "The choices of " + package.Origin;
            return package.NotUsed.Length == 0 ? origin : origin + ". " + package.NotUsed;
        }

        private string GetChoice(string name)
        {
            Finding finding = plan.Findings[name];
            string value = finding.Value.Length == 0 ? "No arguments" : finding.Value;
            return finding.Certainty == Certainty.Suggested ? value + " (suggested, so test it)" : value;
        }

        protected override async Task<WizardResult> DoWork()
        {
            builtFolder = "";
            string name = plain == null ? plan.Name : options.Name;
            string address = GetText("FoundAddress");
            string instructions = GetText("FoundInstructions");
            WizardResult result = await RunInBackground("Building the package", "Copying and checking " + name, false,
                stop => Build(name, address, instructions));
            SetVisible("OpenFolderButton", builtFolder.Length > 0);
            result.OffersAnother = true;
            return result;
        }

        // Runs in the background, so it must not touch the window.
        private WizardResult Build(string name, string address, string instructions)
        {
            try
            {
                var builder = new PackageBuilder(packages, wrapper, scanner) { Held = reserved };
                BuildResult result = plain != null ? builder.BuildPlain(plain, options)
                    : builder.Build(source, plan, replacesBuild,
                        update != null || openedChanges.Count > 0 ? null : opened);
                builtFolder = result.PackageFolder;
                List<string> warnings = result.Check.Warnings.ToList();
                KeepDetails(plain == null ? plan.Type : options.Type, name, address, instructions,
                    warnings);
                if (MainSignature?.State == SignatureState.NotValid)
                {
                    warnings.Add("The signature is not valid, so don't use this package.");
                }
                string text = string.Join(" ", new[] { result.Check.FileCount + " files in " + builtFolder + "." }
                    .Concat(warnings));
                return new WizardResult(warnings.Count == 0 ? ResultState.Success : ResultState.Warning,
                    name + " was built", text)
                {
                    NextStep = "Test it on a test PC. "
                        + (plain != null ? "" : "The README in the package has the commands. ")
                        + "When it works, select it in the list and press Publish."
                };
            }
            catch (Exception error) when (IsExpected(error))
            {
                return new WizardResult(ResultState.Error, name + " wasn't built", error.Message)
                {
                    NextStep = "Fix this and try again. An earlier build is still there.",
                    Code = ErrorCodes.Get(error),
                    ExitCode = 2
                };
            }
        }

        private void ResetEntries()
        {
            SetText("Source", "");
            ClearExisting();
            ShowFieldProblem("Source", "");
            SetUse(PackageUse.Wrapper);
            ResetChoices();
        }

        /// <summary>Forgets the package that was opened, and what came from it.</summary>
        private void ResetChoices()
        {
            Release();
            KeepOpened(null, Array.Empty<string>());
            sourceKey = "";
            template = null;
            Find<CheckBox>("ShortcutCheck").IsChecked = false;
            Find<RadioButton>("ShortcutAlwaysRadio").IsChecked = true;
            Find<RadioButton>("FindProgramRadio").IsChecked = true;
            Find<RadioButton>("OwnDesktopRadio").IsChecked = true;
            Find<CheckBox>("RemoveInstallerShortcutCheck").IsChecked = true;
            SetText("Shortcut", "");
            SetText("Timeout", new PackageOptions().TimeoutMinutes.ToString());
            Find<TabControl>("OptionTabs").SelectedIndex = 0;
        }

        // ----- Settings -----

        private void FillSettings()
        {
            string installed = SevenZip.FindInstalled();
            SetHint("SevenZip", installed == null
                ? "7-Zip isn't installed here. Everything works without it, but fewer kinds of EXE can be read."
                : "Leave this empty to use the installed one: " + installed);
            ShowFieldProblem("Packages", "");
            ShowFieldProblem("SevenZip", "");
            try
            {
                SetText("Packages", settings.GetPackagesFolder());
                SetText("SevenZip", settings.GetSevenZipProgram());
                Find<CheckBox>("SevenZipCheck").IsChecked = settings.GetUseSevenZip();
            }
            catch (PackageException)
            {
                // The page already says that the settings file is damaged. Saving replaces it.
                Find<CheckBox>("SevenZipCheck").IsChecked = true;
            }
        }

        private void ChoosePackagesFolder()
        {
            var box = Find<TextBox>("PackagesBox");
            if (!Browse.ForFolder(box)) { return; }
            // Someone who picks a folder with other things in it wants the packages in a folder of their own.
            if (!PackagesFolder.IsUsable(box.Text)) { box.Text = Path.Combine(box.Text, "Packages"); }
        }

        protected override async Task<string> SaveSettings()
        {
            string path = GetText("Packages").Trim('"');
            bool useSevenZip = IsChecked("SevenZipCheck");
            string program = GetText("SevenZip").Trim('"');
            bool isProgram = program.Length == 0 || (File.Exists(program)
                && Path.GetFileName(program).Equals("7z.exe", StringComparison.OrdinalIgnoreCase));
            bool isGood = ShowFieldProblem("SevenZip",
                !useSevenZip || isProgram ? "" : "Choose the file 7z.exe in the folder of 7-Zip.");
            bool isFullPath = path.IndexOfAny(Path.GetInvalidPathChars()) < 0 && Path.IsPathRooted(path);
            isGood &= ShowFieldProblem("Packages", isFullPath ? "" : "Choose a folder, with its full path.");
            if (!isGood) { return null; }
            try
            {
                packages = await RunInBackground("Settings", "Opening your Packages folder", false,
                    stop => PackagesFolder.Create(path));
                settings.SetPackagesFolder(packages.Path);
                settings.SetSevenZip(useSevenZip, program);
                Log.Write("Info", "Settings saved: Packages folder " + packages.Path + ", 7-Zip "
                    + (useSevenZip ? program.Length > 0 ? program : "the installed one" : "not used"));
                allRows = null;
                FillSaved();
                return "Your packages go to " + packages.Path;
            }
            // The last two are for a path that Windows can't use.
            catch (Exception error) when (IsExpected(error) || error is NotSupportedException
                || error is ArgumentException)
            {
                ShowPage("Settings");
                ShowFieldProblem("Packages", error.Message);
                Log.Write("Error", error.Message);
                return null;
            }
        }

        protected override void SaveTheme(string choice) => settings.SetTheme(choice);
    }
}
