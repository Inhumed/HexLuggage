using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>The versions of a published package, and the page that makes one of them live.</summary>
    internal sealed partial class PackageWindow
    {
        private const string PublishPage = "Publish";

        // The builds, or the past version, that the page is about.
        private IReadOnlyList<SavedPackage> toPublish;

        private void RegisterPublish()
        {
            Find<ComboBox>("VersionCombo").SelectionChanged += delegate { ShowVersionChoice(); };
        }

        protected override Task<WizardResult> DoAction(string name)
        {
            switch (name)
            {
                case PublishPage: return DoPublish();
                case DetailsPage: return SaveDetails();
                case DefaultsPage: return SaveDefaults();
                case SeveralPage: return DoSeveral();
                case IntunePage: return DoIntune();
                case BmcPage: return DoBmc();
                case StatusPage: return SaveStatus();
                case HiddenPage: return HideValue();
                case SaveTemplatePage: return SaveTemplate();
                case TemplatesPage: return SaveUsualTemplate();
                case ConfirmPage: return DoConfirmed();
                case IntakePage: return AddToIntake();
                case SearchPage: return DoSearch();
                case PluginPage: return pluginWork();
                default: return DoUpdate();
            }
        }

        /// <summary>Fills the list of versions for the package that was selected.</summary>
        private async void ShowVersions(SavedPackage package)
        {
            var combo = Find<ComboBox>("VersionCombo");
            combo.ItemsSource = null;
            SetVisible("VersionPanel", false);
            ShowSelected(OnlyRow?.Entry);
            ShowVersionChoice();
            if (package?.Published == null) { return; }
            PackagesFolder folder = packages;
            try
            {
                List<VersionRow> rows = await Task.Run(() => SavedPackage.ListVersions(folder, package.Type,
                    package.Name).Select(version => new VersionRow(version)).ToList());
                // Another package may have been selected in the meantime.
                if (OnlyRow?.Package != package) { return; }
                combo.ItemsSource = rows;
                combo.SelectedItem = rows.First(row => row.Package.Published.Id == package.Published.Id);
                SetVisible("VersionPanel", rows.Count > 1);
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The versions of " + package.Name + " could not be listed", error);
            }
        }

        private void ShowVersionChoice()
        {
            PublishedVersion version = GetSelected()?.Published;
            // The menu items and buttons ask again whether they can be used.
            CommandManager.InvalidateRequerySuggested();
            SetOptionalText("VersionNote", version == null || version.Note.Length == 0 ? "" : "Note: " + version.Note);
        }

        private async Task<WizardResult> DoConfirmed()
        {
            builtFolder = "";
            WizardResult result = await confirmed();
            SetVisible("OpenFolderButton", builtFolder.Length > 0);
            return result;
        }

        private async Task ShowPublish()
        {
            IReadOnlyList<SavedPackage> chosen = SelectedPackages.Count > 1 ? SelectedPackages : new[] { GetSelected() };
            List<SavedPackage> ready = chosen.Where(package => package.NothingNew.Length == 0).ToList();
            string leftOut = string.Join(" ", chosen.Except(ready).Select(package =>
                package.Name + ": " + package.NothingNew + "."));
            if (ready.Count == 0)
            {
                ShowPageMessage(ResultState.Info, "There is nothing new to publish", leftOut);
                return;
            }
            if (ready.Count > 1) { ShowPublishSeveral(ready); }
            else { await ShowPublish(ready[0]); }
            if (leftOut.Length > 0) { Find<TextBlock>("PublishIntro").Text += " Left out: " + leftOut; }
        }

        private async Task ShowPublish(SavedPackage selected)
        {
            PackagesFolder folder = packages;
            PublishedVersion live;
            try
            {
                live = await Task.Run(() =>
                    PackageRecord.Open(folder.GetBuilt(selected.Type, selected.Name))?.Live);
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError(selected.Name + " can't be published", error);
                return;
            }
            toPublish = new[] { selected };
            bool isPast = selected.Published != null;
            Find<TextBlock>("PublishIntro").Text = isPast
                ? "Nothing has changed yet. This version is used again after you press the button."
                : "Nothing has changed yet. Only publish what you tested, because everybody uses the live version.";
            Find<ItemsControl>("PublishList").ItemsSource = new List<Row>
            {
                new Row("Package", selected.Name + ", in " + selected.Type),
                new Row("Goes live", selected.AppName + " " + (isPast ? selected.Published.Id : selected.AppVersion)),
                new Row("Replaces", live == null ? "Nothing. This is the first version"
                    : live.Id + ", published "
                        + live.PublishedAt.ToString("g", CultureInfo.CurrentCulture) + " by " + live.PublishedBy
                        + ". It stays in Archive"),
                new Row("Virus scan", isPast ? "Not done again for an earlier version"
                    : VirusScan.Describe(selected.Scan)),
                new Row("Is put in", FileStore.Combine(folder.GetBuilt(selected.Type, selected.Name), "Current"))
            };
            SetText("Note", "");
            SetHint("Note", isPast ? "For example, why the newer version has to go."
                : "For example, what changed. It is shown when you look back at this version.");
            ShowAction(PublishPage, isPast ? "Use an earlier version" : "Publish this build",
                isPast ? "_Make live" : "_Publish");
        }

        private async Task<WizardResult> DoPublish()
        {
            string note = GetText("Note");
            builtFolder = "";
            if (toPublish.Count > 1) { return await PublishSeveral(toPublish, note); }
            SavedPackage package = toPublish[0];
            WizardResult result = await RunInBackground(package.Published == null ? "Publishing" : "Going back",
                "Copying and checking " + package.Name, false, stop => Publish(package, note));
            SetVisible("OpenFolderButton", builtFolder.Length > 0);
            return result;
        }

        // Runs in the background, so it must not touch the window.
        private WizardResult Publish(SavedPackage package, string note)
        {
            try
            {
                var publisher = new PackagePublisher(packages, new PackageChecker(wrapper), scanner) { Held = reserved };
                PublishResult result = package.Published == null ? publisher.Publish(package.Type, package.Name, note)
                    : publisher.Rollback(package.Type, package.Name, package.Published.Id, note);
                builtFolder = result.PackageFolder;
                string text = string.Join(" ", new[] { "The live package is " + builtFolder + "." }
                    .Concat(result.Warnings));
                return new WizardResult(result.Warnings.Count == 0 ? ResultState.Success : ResultState.Warning,
                    package.Name + " " + result.Version.Id + " is live", text)
                {
                    NextStep = package.Use == PackageUse.Tool ? "Packagers can use it from there."
                        : "Update " + systems.Names + " with this version."
                            + (systems.HasAny ? " The buttons above the list make the files for it." : "")
                };
            }
            catch (Exception error) when (IsExpected(error))
            {
                return new WizardResult(ResultState.Error, "The live version of " + package.Name + " didn't change",
                    error.Message)
                {
                    NextStep = "Fix this and try again.",
                    Code = ErrorCodes.Get(error),
                    ExitCode = 2
                };
            }
        }
    }
}
