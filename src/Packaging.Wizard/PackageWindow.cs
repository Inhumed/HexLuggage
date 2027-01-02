using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;
using Packaging.Plugins;

namespace Packaging.Wizard
{
    /// <summary>The steps that turn an installer into a package. The work itself is in Packaging.Core.</summary>
    internal sealed partial class PackageWindow : WizardWindow, IDisposable
    {
        private static readonly Dictionary<InstallerKind, string> KindNames = new Dictionary<InstallerKind, string>
        {
            [InstallerKind.Msi] = "MSI", [InstallerKind.WixBundle] = "EXE, WiX bundle",
            [InstallerKind.InnoSetup] = "EXE, Inno Setup", [InstallerKind.Nsis] = "EXE, NSIS",
            [InstallerKind.InstallShield] = "EXE, InstallShield", [InstallerKind.Unknown] = "EXE of an unknown kind"
        };

        private readonly UserSettings settings;
        private readonly WrapperFiles wrapper;
        private readonly VirusScanner scanner = new VirusScanner();
        private readonly string toolFolder;
        private readonly string firstInstaller;
        private PackagesFolder packages;
        private Source source;
        // What the source was read from. The same choice isn't read again, so Back keeps every entry.
        private string sourceKey = "";
        // The installer that the install and uninstall entries belong to.
        private string methodKey = "";
        private PackageOptions options;
        private PackagePlan plan;
        private bool replacesBuild;
        private string builtFolder = "";

        /// <param name="log">The log of this run.</param>
        /// <param name="settings">This person's settings.</param>
        /// <param name="toolFolder">The folder of this program, with the wrapper.</param>
        /// <param name="installer">An installer to start with, or an empty text.</param>
        /// <param name="plugins">The approved plugins. Null to use none.</param>
        public PackageWindow(ToolLog log, UserSettings settings, string toolFolder, string installer,
            PluginStore plugins = null)
            : base(log, ListPage, "Packages", "SavedList")
        {
            this.settings = settings;
            this.toolFolder = toolFolder;
            wrapper = new WrapperFiles(Path.Combine(toolFolder, "Package"));
            scanner.Report = ShowProgressLater;
            sandbox = new SandboxRun(toolFolder, Path.Combine(UserSettings.DefaultFolder, "Sandbox"));
            firstInstaller = installer;
            pluginStore = plugins;

            AddStep("Source", "Choose an installer", "SourceBox");
            AddStep("Found", "Check what was found", "AppNameBox");
            // Everything about an MSI is optional. On the title, Enter goes on instead of adding a line.
            AddStep("Method", "Install and uninstall", "CopyToBox InstallBox PageTitleText");
            AddStep("Options", "Choose options", "ShortcutTab");
            AddReviewStep("Nothing has been made yet. Choose Back to change something.");
            ActionLabel = "B_uild package";

            Find<ComboBox>("TypeCombo").ItemsSource = PackagesFolder.Types;
            Find<ComboBox>("TypeCombo").SelectedIndex = 0;
            SetText("Timeout", new PackageOptions().TimeoutMinutes.ToString());
            RegisterControls();
        }

        public void Dispose()
        {
            source?.Dispose();
            Release();
        }

        private void RegisterControls()
        {
            Find<Button>("BrowseFileButton").Click += delegate { Browse.ForInstaller(Find<TextBox>("SourceBox")); };
            Find<Button>("BrowseFolderButton").Click += delegate { Browse.ForFolder(Find<TextBox>("SourceBox")); };
            Find<Button>("BrowsePackagesButton").Click += delegate { ChoosePackagesFolder(); };
            Find<Button>("BrowseSevenZipButton").Click += delegate
            {
                Browse.ForSevenZip(Find<TextBox>("SevenZipBox"));
            };
            Find<TextBox>("SourceBox").TextChanged += delegate { SetVisible("SourceMainPanel", false); };
            Find<Button>("ArgumentsButton").Click += async delegate { await ShowArguments(); };
            RegisterNameHelp();
            RegisterList();
            RegisterChecklist();
            RegisterPublish();
            RegisterUpdate();
            RegisterIntake();
            RegisterUse();
            RegisterUpdater();
            RegisterExisting();
            RegisterTemplates();
            RegisterShare();
            RegisterStatus();
            RegisterHidden();
            RegisterIntune();
            RegisterBmc();
            RegisterDefaults();
            RegisterHelp();
            RegisterPlugins();
            RegisterMenus();
            Find<Button>("AgainButton").Click += delegate
            {
                ShowHome();
                ShowNew();
            };
            Find<Button>("OpenFolderButton").Click += delegate { Process.Start("explorer.exe", Quote(builtFolder)); };
            Find<RadioButton>("RunMsiRadio").Checked += delegate { ChooseWhatToRun(); };
            Find<RadioButton>("RunExeRadio").Checked += delegate { ChooseWhatToRun(); };
            WhenChanged("CopyRadio", isChecked =>
            {
                SetVisible("CopyPanel", isChecked);
                SetVisible("InstallerPanel", !isChecked);
            });
            WhenChanged("AsUserBox", isChecked => SetOptionalText("AsUserWarning",
                isChecked && source != null ? PackagePlan.GetUserWarning(source.Main) : ""));
            WhenChanged("SevenZipCheck", isChecked => SetVisible("SevenZipPanel", isChecked));
            Find<TextBox>("ScriptsBox").TextChanged += delegate { ShowMissingScripts(); };
            Find<Button>("AddScriptButton").Click += delegate { AddScript(); };
            WhenChanged("RemoveOlderCheck", isChecked => SetVisible("RemoveOlderPanel", isChecked));
            WhenChanged("ShortcutCheck", isChecked => SetVisible("ShortcutPanel", isChecked));
            WhenChanged("EnterProgramRadio", isChecked => SetVisible("ProgramPanel", isChecked));
            WhenChanged("NoArgumentsCheck", isChecked => Find<TextBox>("InstallBox").IsEnabled = !isChecked);
            AllowDrop = true;
            // The preview events, because a text box refuses files by itself.
            PreviewDragOver += (sender, drag) => AcceptDrop(drag);
            PreviewDrop += (sender, drag) =>
            {
                AcceptDrop(drag);
                if (drag.Effects != DragDropEffects.None)
                {
                    if (IsHome) { ShowNew(); }
                    SetText(CurrentPage, ((string[])drag.Data.GetData(DataFormats.FileDrop))[0]);
                }
            };
        }

        private void WhenChanged(string name, Action<bool> action)
        {
            var box = Find<ToggleButton>(name);
            box.Checked += delegate { action(true); };
            box.Unchecked += delegate { action(false); };
        }

        private void AcceptDrop(DragEventArgs drag)
        {
            // On the list it starts a new package.
            bool takesFiles = HasPackages || new[] { "Source", UpdatePage, IntakePage }.Contains(CurrentPage);
            bool canUse = takesFiles && drag.Data.GetDataPresent(DataFormats.FileDrop);
            drag.Effects = canUse ? DragDropEffects.Copy : DragDropEffects.None;
            drag.Handled = true;
        }

        private static string Quote(string path) => "\"" + path + "\"";

        /// <summary>True for a problem that the message explains. Anything else is a fault in the tool.</summary>
        private static bool IsExpected(Exception error)
        {
            return error is PackageException || error is InstallerException || error is IOException
                || error is UnauthorizedAccessException;
        }

        protected internal override async Task Start()
        {
            await LoadPluginsQuietly();
            await DeleteOldPrepared();
            try
            {
                string path = settings.GetPackagesFolder();
                if (path.Length > 0)
                {
                    packages = await RunInBackground("Starting", "Opening your Packages folder", false,
                        stop => PackagesFolder.Open(path));
                    ShowHome();
                    if (firstInstaller.Length > 0)
                    {
                        SetText("Source", firstInstaller);
                        ShowNew();
                    }
                    return;
                }
                ShowSettings();
                ShowPageMessage(ResultState.Info, "Choose where your packages go",
                    "You only do this once. You can change it later with Settings.");
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowSettings();
                ShowError("Your Packages folder can't be used", error);
            }
        }

        protected override async Task<bool> LeaveStep(string step)
        {
            if (step == "Source") { return await ReadSource(); }
            // The next steps look into the installer again. An update has its own, outside the package.
            if (opened != null && update == null && !await Task.Run(() => opened.HasFiles))
            {
                ShowPageMessage(ResultState.Error, "The files of " + opened.Name + " are not there any more",
                    "Somebody may have published it, or the connection to the Packages folder was cut off for a while. "
                        + "Nothing was changed. Open it again.");
                return false;
            }
            switch (step)
            {
                case "Found": return await CheckFound();
                case "Method": return CheckMethod();
                default: return await CheckOptions();
            }
        }

        protected override void EnterStep(string step)
        {
            switch (step)
            {
                case "Method": FillMethod(); break;
                case "Options": FillDetection(); break;
                case "Settings": FillSettings(); break;
            }
        }

        protected override void AfterStepShown(string step)
        {
            if (step == "Found" && MainSignature?.State == SignatureState.NotValid)
            {
                ShowPageMessage(ResultState.Warning, "The signature is not valid",
                    "The file may be damaged or changed. Get it again from its maker.");
            }
            else if (step == "Found" && opened != null && reserveProblem.Length > 0)
            {
                ShowPageMessage(ResultState.Warning, "You can look, but not change this package",
                    reserveProblem + " Open it again later, or enter another name to make a second package.");
            }
            else if (step == "Found" && openedChanges.Count > 0)
            {
                ShowPageMessage(ResultState.Warning, "Files changed after this package was built",
                    "Building it again accepts them: " + string.Join(", ", openedChanges.Take(5))
                        + (openedChanges.Count > 5 ? " and more" : ""));
            }
            else if (step == "Found" && update != null) { ShowUpdateMessage(); }
            else if (step == "Options") { ShowMissingScripts(); }
            else if (step == "Review" && MissingScripts.Count > 0)
            {
                ShowPageMessage(ResultState.Warning, "Scripts are missing", MissingText
                    + "Add them again on the tab Extra steps, or go on without them.");
            }
        }

        // ----- Step 1: the installer -----

        private async Task<bool> ReadSource()
        {
            // Windows' Copy as path puts quotes around it.
            string path = GetText("Source").Trim('"');
            SetText("Source", path);
            if (Existing != null) { return await UseExisting(path); }
            if (path.Length == 0) { return ShowFieldProblem("Source", "Choose a file or a folder."); }
            // Somebody came back from an existing package and wants a new one after all.
            if (opened != null) { ResetChoices(); }
            await UseTemplate();
            string main = ChosenUse == PackageUse.Wrapper ? GetMainChoice("Source") : "";
            string key = GetSourceKey(path, main);
            // The same choice isn't read again, so what was entered on the next steps stays.
            if (key == sourceKey) { return ShowFieldProblem("Source", ""); }
            if (!await Read("Source", path, main, ChosenUse, () => { })) { return false; }
            sourceKey = key;
            FillFound();
            OfferOtherInstallers();
            return true;
        }

        /// <summary>On the first step, the packager can come back and choose another file in the folder.</summary>
        private void OfferOtherInstallers()
        {
            if (source == null || source.Installers.Count < 2) { return; }
            ShowMainChoices("Source", source.Installers).SelectedItem = source.MainName;
            sourceKey = GetSourceKey(GetText("Source"), GetMainChoice("Source"));
            SetOptionalText("NotesText", string.Join(Environment.NewLine, source.Notes.Concat(new[]
            {
                "The folder holds " + source.Installers.Count + " installers or programs, and " + source.MainName
                    + " starts the install. To use another one, go back and choose it."
            })));
        }

        private void ShowTransforms(IReadOnlyList<string> chosen)
        {
            bool runsMsi = PackageEntries.RunsMsi(source);
            List<string> others = source.AllTransforms.Except(chosen, StringComparer.OrdinalIgnoreCase).ToList();
            // The chosen ones first, because their order can matter to the MSI.
            Find<ItemsControl>("TransformList").ItemsSource = chosen.Select(name => new TickRow(name, name, true))
                .Concat(others.Select(name => new TickRow(name, name, false))).Where(row => runsMsi).ToList();
            SetVisible("TransformPanel", runsMsi && source.AllTransforms.Count > 0);
        }

        private string GetSourceKey(string path, string main)
        {
            return string.Join("|", path, main, settings.FindSevenZip(), ChosenUse);
        }

        /// <summary>Reads an installer. When that doesn't work, it shows why on the page that asked for it.</summary>
        /// <param name="askedBy">The page with the field for the path. Or the list, which has no such field.</param>
        /// <param name="path">The file or folder.</param>
        /// <param name="main">The file that starts the install, when the folder holds more than one.</param>
        /// <param name="use">Without the wrapper, the files are not looked into.</param>
        /// <param name="first">What else to do in the background. It must not touch the window.</param>
        private async Task<bool> Read(string askedBy, string path, string main, PackageUse use, Action first)
        {
            string helper = settings.FindSevenZip();
            try
            {
                string text = "Looking inside " + Path.GetFileName(path);
                object found = await RunInBackground("Reading the files", text, true, stop =>
                {
                    first();
                    return use != PackageUse.Wrapper ? (object)PlainSource.Read(path)
                        : new SourceInspector(new Unpacker(helper)).Inspect(path, main, stop);
                });
                source?.Dispose();
                source = found as Source;
                plain = found as PlainSource;
                Log.Write("Info", "Read: " + path + (main.Length > 0 ? ", " + main : ""));
                foreach (string note in source?.Notes ?? new List<string>()) { Log.Write("Info", note); }
                if (askedBy != ListPage) { ShowFieldProblem(askedBy, ""); }
                return true;
            }
            catch (OperationCanceledException)
            {
                ShowAsker(askedBy);
                ShowPageMessage(ResultState.Info, "You stopped it", "Nothing was changed.");
            }
            catch (InstallerException error) when (error.Choices.Count > 0 && askedBy != ListPage)
            {
                ShowPage(askedBy);
                ComboBox choices = ShowMainChoices(askedBy, error.Choices);
                choices.Focus();
                ShowPageMessage(ResultState.Info, "This folder holds more than one installer",
                    "Choose the file that starts the install.");
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowAsker(askedBy);
                if (askedBy == ListPage) { ShowError("The installer can't be read", error); }
                else
                {
                    ShowFieldProblem(askedBy, error.Message);
                    Log.Write("Error", error.Message);
                }
            }
            return false;
        }

        private void ShowAsker(string page)
        {
            if (page == ListPage) { ShowHome(); }
            else { ShowPage(page); }
        }

        private ComboBox ShowMainChoices(string on, IEnumerable<string> files)
        {
            var choices = Find<ComboBox>(on + "MainCombo");
            choices.ItemsSource = files;
            SetVisible(on + "MainPanel", true);
            return choices;
        }

        private string GetMainChoice(string on)
        {
            return Find<FrameworkElement>(on + "MainPanel").Visibility == Visibility.Visible
                ? (string)Find<ComboBox>(on + "MainCombo").SelectedItem ?? "" : "";
        }

        // ----- Step 2: what was found -----

        private void FillFound()
        {
            methodKey = "";
            Find<ComboBox>("TypeCombo").IsEnabled = ChosenUse != PackageUse.Tool;
            if (plain != null)
            {
                FillPlain();
                return;
            }
            bool canChoose = source.InnerMain != null;
            SetVisible("InnerPanel", source.Inner.Count > 0);
            SetVisible("RunPanel", canChoose);
            Find<TextBlock>("InnerText").Text = source.Outer.FileName + " holds "
                + (source.Inner.Count == 1 ? "an MSI: " : source.Inner.Count + " MSI files: ")
                + string.Join(", ", source.Inner.Select(info => info.FileName));
            bool isExeBetter = source.IsOuterSafer;
            Find<RadioButton>("RunExeRadio").Content = "Run the _EXE" + (isExeBetter ? " (recommended)" : "");
            Find<RadioButton>("RunMsiRadio").Content = "Run the _MSI inside" + (isExeBetter ? "" : " (recommended)");
            Find<RadioButton>("RunExeRadio").IsChecked = canChoose && isExeBetter;
            Find<RadioButton>("RunMsiRadio").IsChecked = canChoose && !isExeBetter;

            Fill("AppName", source.AppName);
            Fill("AppVersion", source.Version);
            string name = PackageName.Suggest(source.Facts.Publisher.Value, source.AppName.Value);
            Fill("Name", name.Length == 0 ? Finding.Missing
                : new Finding(name, Certainty.Suggested, "the publisher and the app's name"));
            ShowOpenedNames();
            ShowWhatWasRead();
        }

        private void Fill(string field, Finding finding)
        {
            ShowFieldProblem(field, "");
            SetText(field, finding.Value);
            SetHint(field, Describe(finding));
        }

        private static string Describe(Finding finding)
        {
            switch (finding.Certainty)
            {
                case Certainty.Recognized: return "Read from " + finding.Source + ".";
                case Certainty.Suggested: return "Suggested from " + finding.Source + ". Check it.";
                default: return "Not found in the files. Enter it yourself.";
            }
        }

        private void ShowWhatWasRead()
        {
            Find<ItemsControl>("FoundList").ItemsSource = DescribeSource();
            SetOptionalText("NotesText", string.Join(Environment.NewLine, source.Notes));
        }

        private List<Row> DescribeSource()
        {
            InstallerInfo outer = source.Outer;
            var rows = new List<Row>
            {
                new Row("File", outer.FileName),
                new Row("Kind", KindNames[outer.Kind]),
                new Row("Package runs", source.Main.FileName),
                new Row("Publisher", OrNotFound(source.Facts.Publisher.Value)),
                new Row("Platform", OrNotFound(source.Facts.Architecture.Value)),
                new Row("Signed by", GetSignatureText()),
                new Row("SHA-256", outer.Sha256)
            };
            rows.AddRange(source.Patches.Select(patch => new Row("Patch", patch)));
            rows.AddRange(source.Transforms.Select(transform => new Row("Transform", transform)));
            return rows;
        }

        private static string OrNotFound(string value) => value.Length == 0 ? "Not found" : value;

        private string GetSignatureText()
        {
            Signature signature = MainSignature;
            if (signature == null) { return "Not checked. There is no single program in it"; }
            switch (signature.State)
            {
                case SignatureState.Valid: return signature.Signer + ", valid";
                case SignatureState.NotValid: return signature.Signer + ", NOT VALID: don't use this file";
                default: return "Nobody. Make sure that you got the file from its maker";
            }
        }

        private void ChooseWhatToRun()
        {
            if (source?.InnerMain == null) { return; }
            source.ChooseMain(runOuter: IsChecked("RunExeRadio"));
            ShowWhatWasRead();
        }

        private async Task<bool> CheckFound()
        {
            // The last problem gets the focus, so the first field is checked last.
            string problem = EntryChecks.GetNameProblem(GetText("Name"));
            if (problem.Length == 0)
            {
                problem = GetReserveProblem(GetText("Name"), (string)Find<ComboBox>("TypeCombo").SelectedItem);
            }
            bool isGood = ShowFieldProblem("Name", problem);
            isGood &= ShowFieldProblem("AppVersion", GetText("AppVersion").Length > 0 ? "" : "Enter the version.");
            isGood &= ShowFieldProblem("AppName", GetText("AppName").Length > 0 ? "" : "Enter the app's name.");
            return isGood && (plain == null || await KeepPlainChoices());
        }

        // ----- Step 3: install and uninstall -----

        private void FillMethod()
        {
            string key = sourceKey + "|" + source.Main.Path + "|" + GetText("AppName") + "|" + template?.Name;
            if (key == methodKey) { return; }
            methodKey = key;
            bool runsMsi = PackageEntries.RunsMsi(source);
            SetVisible("PropertiesPanel", runsMsi);
            SetVisible("MsiLicensePanel", runsMsi && MsiLicense.Find(source) != null);
            Find<CheckBox>("AcceptMsiLicenseCheck").IsChecked = false;
            SetVisible("InstallPanel", !runsMsi);
            SetVisible("WayPanel", !runsMsi);
            SetVisible("UninstallArgumentsPanel", !runsMsi);
            SetVisible("ArgumentsText", false);
            foreach (string field in new[] { "Properties", "UninstallArguments", "DetectFile", "MinimumVersion",
                "AlsoDetect", "OpenPrograms", "SecretFiles", "RemoveOlder", "Scripts", "Firewall" })
            {
                SetText(field, "");
                ShowFieldProblem(field, "");
            }
            Find<CheckBox>("NoArgumentsCheck").IsChecked = false;
            Find<CheckBox>("AsUserBox").IsChecked = false;
            ShowFieldProblem("AsUser", "");
            SetHint("AsUser", DescribeScope(source.Main));
            FindUpdaterRule();
            Find<CheckBox>("FirewallBeforeCheck").IsChecked = false;
            Find<CheckBox>("FirewallReplaceCheck").IsChecked = false;
            // A single file is the installer itself, and that one stays.
            SetVisible("SecretTab", source.Files.Count > 1);
            SetText("SecretFiles", string.Join(Environment.NewLine, HiddenValues.FindIn(source)));
            ShowTransforms(source.Transforms);
            ShowFieldProblem("ShortcutName", "");
            SetText("ShortcutName", ShortcutName.Suggest(GetText("AppName")));

            Finding install = SilentMethod.For(source.Main).Install;
            ShowFieldProblem("Install", "");
            SetText("Install", runsMsi ? "" : install.Value);
            SetHint("Install", install.Certainty == Certainty.Missing
                ? "This kind of installer is not known. Its maker's website often lists them."
                : source.Main.PreparedInstall.Value.Length > 0 ? "From " + install.Source + "."
                : install.Certainty == Certainty.Recognized ? "The usual ones for " + install.Source + "."
                : "Often used with " + install.Source + ". Check them on a test PC.");

            string pattern = PackageEntries.SuggestUninstallName(source, GetText("AppName"));
            ShowFieldProblem("UninstallName", "");
            SetText("UninstallName", pattern);
            SetText("UninstallArguments", runsMsi ? "" : source.Main.PreparedUninstall);
            SetHint("UninstallName", source.Main.StoreApp.Length > 0
                ? "Leave this empty. Windows doesn't list an app in Store format, and the same program removes it."
                : pattern.Length == 0
                ? "Leave this empty to use the installer's own product code. For an app that updates itself, such as "
                    + "Chrome, press Help me write this."
                : "Suggested from the app's name. A regular expression: ^ is the start of the name and $ is the end.");
            FillCopy(runsMsi);
            ShowTemplateChoices();
            ShowOpenedChoices();
            CloseNameHelp();
        }

        /// <summary>Who the installer installs for, as far as the file says so.</summary>
        private static string DescribeScope(InstallerInfo main)
        {
            const string general = "The package itself still runs as SYSTEM. It then starts the installer as the "
                + "user who is signed in, without administrator rights. ";
            if (PackagePlan.GetUserProblem(main, null).Length > 0)
            {
                return general + "Leave it off here: this installer is for the whole PC.";
            }
            if (main.Kind != InstallerKind.Msi) { return general + "Only for an installer that works that way."; }
            return general + (main.AllUsers == "2" ? "This MSI can install for one user or for the whole PC."
                : "This MSI names no one, so it installs for the account that runs it. Tick this, or enter ALLUSERS=1 "
                    + "above to install for the whole PC.");
        }

        private async Task ShowArguments()
        {
            var button = Find<Button>("ArgumentsButton");
            var list = Find<TextBox>("ArgumentsText");
            InstallerInfo main = source.Main;
            button.IsEnabled = false;
            try
            {
                IReadOnlyList<ArgumentEntry> entries = await Task.Run(() => ArgumentFinder.Find(main));
                IEnumerable<string> lines = entries.GroupBy(entry => entry.Source).SelectMany(group =>
                    new[] { "", group.Key + (group.First().IsCertain ? ":" : " (possible, not proven):") }
                        .Concat(group.Select(entry =>
                            "    " + entry.Text + (entry.Meaning.Length > 0 ? "   " + entry.Meaning : ""))));
                list.Text = entries.Count == 0 ? "None found. The installer may still accept some."
                    : "Most apps need nothing more than what is already filled in."
                        + Environment.NewLine + string.Join(Environment.NewLine, lines);
                SetVisible("ArgumentsText", true);
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The arguments could not be read", error);
            }
            button.IsEnabled = true;
        }

        /// <summary>True when the package copies a program that has no installer.</summary>
        private bool Copies => IsChecked("CopyRadio");

        private void FillCopy(bool runsMsi)
        {
            // Of a program with a license that we know, we also know that it has no installer.
            bool hasLicense = !runsMsi && ProgramLicense.Find(source) != null;
            Find<RadioButton>(hasLicense ? "CopyRadio" : "InstallerRadio").IsChecked = true;
            SetVisible("LicensePanel", hasLicense);
            Find<CheckBox>("AddToPathCheck").IsChecked = false;
            Find<CheckBox>("AcceptLicenseCheck").IsChecked = false;
            ShowFieldProblem("CopyTo", "");
            SetText("CopyTo", ProgramFolder.Suggest(GetText("AppName")));
        }

        private bool CheckMethod()
        {
            if (Copies) { return ShowFieldProblem("CopyTo", ProgramFolder.GetProblem(GetText("CopyTo"))); }
            bool runsMsi = PackageEntries.RunsMsi(source);
            bool needsPattern = PackageEntries.SuggestUninstallName(source, GetText("AppName")).Length > 0;
            bool isGood = ShowFieldProblem("UninstallName",
                EntryChecks.GetPatternProblem(GetText("UninstallName"), needsPattern));
            isGood &= ShowFieldProblem("Properties",
                runsMsi ? EntryChecks.GetPropertiesProblem(GetText("Properties")) : "");
            isGood &= ShowFieldProblem("Install",
                runsMsi ? "" : EntryChecks.GetInstallProblem(GetText("Install"), IsChecked("NoArgumentsCheck")));
            isGood &= ShowFieldProblem("AsUser", IsChecked("AsUserBox")
                ? EntryChecks.GetUserProblem(source.Main, runsMsi ? GetText("Properties") : "") : "");
            return isGood;
        }
    }
}
