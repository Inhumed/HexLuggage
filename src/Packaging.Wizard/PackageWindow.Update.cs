using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>One installer in the list of newer ones. Public, because WPF reads it.</summary>
    public sealed class NewerRow
    {
        internal NewerRow(NewerInstaller installer)
        {
            Path = installer.Path;
            Title = installer.Problem.Length > 0 ? "Can't be read. " + installer.Problem
                : installer.Version.Length == 0 ? "It doesn't say its version" : "Version " + installer.Version;
        }

        internal string Path { get; }
        public string Title { get; }
        public string Details => Path;

        /// <summary>What a screen reader says.</summary>
        public override string ToString() => Title + ", " + Details;
    }

    /// <summary>Gives an earlier package a newer installer, and keeps the choices that were made for it.</summary>
    internal sealed partial class PackageWindow
    {
        private const string UpdatePage = "Update";

        // The package that gets a new installer.
        private SavedPackage toUpdate;
        // What the new installer changes, or null when this is not an update.
        private PackageUpdate update;

        private void RegisterUpdate()
        {
            Find<Button>("UpdateFileButton").Click += delegate { Browse.ForInstaller(Find<TextBox>("UpdateBox")); };
            Find<Button>("UpdateFolderButton").Click += delegate { Browse.ForFolder(Find<TextBox>("UpdateBox")); };
            Find<TextBox>("UpdateBox").TextChanged += delegate { SetVisible("UpdateMainPanel", false); };
            var list = Find<ListBox>("NewerList");
            list.SelectionChanged += delegate
            {
                if (list.SelectedItem is NewerRow row) { SetText("Update", row.Path); }
            };
        }

        private void ShowUpdate(SavedPackage package)
        {
            toUpdate = package;
            SetUse(package.Use);
            string app = (toUpdate.AppName + " " + toUpdate.AppVersion).Trim();
            Find<TextBlock>("UpdateIntro").Text = toUpdate.IsImported
                ? "These choices are for " + toUpdate.Name + ", made with " + app + ". Now choose the installer. It "
                    + "can be the same version or a newer one."
                : toUpdate.Name + " has " + app + " now. The choices of " + toUpdate.Origin + " stay. The rest, such "
                    + "as the version, is read from the new files."
                    + (toUpdate.NotUsed.Length > 0 ? " " + toUpdate.NotUsed : "");
            ShowWhereFrom(UpdatePage, toUpdate.Details);
            SetText("Update", "");
            ShowFieldProblem("Update", "");
            ShowAction(UpdatePage, toUpdate.IsImported ? "Choose the installer" : "Use a newer installer", "_Continue");
            FillNewer(toUpdate);
        }

        private async void FillNewer(SavedPackage package)
        {
            PackagesFolder folder = packages;
            SetVisible("NewerPanel", false);
            // A folder with scripts has no file whose name says its version.
            if (package.InstallerFile.Length == 0)
            {
                SetOptionalText("NewerText", "");
                return;
            }
            SetOptionalText("NewerText", "Looking for newer ones in Intake...");
            try
            {
                List<NewerRow> rows = await Task.Run(() =>
                    NewerInstaller.Find(folder, package).Select(found => new NewerRow(found)).ToList());
                // Another package may have been chosen in the meantime.
                if (toUpdate != package) { return; }
                Find<ListBox>("NewerList").ItemsSource = rows;
                SetVisible("NewerPanel", rows.Count > 0);
                SetOptionalText("NewerText", rows.Count > 0 ? ""
                    : "Intake has no newer file with a name like " + package.InstallerFile + ".");
            }
            catch (Exception error) when (IsExpected(error))
            {
                SetOptionalText("NewerText", "Intake could not be searched: " + error.Message);
            }
        }

        private async Task<WizardResult> DoUpdate()
        {
            if (await GiveInstaller(toUpdate, UpdatePage)) { ShowStep("Found"); }
            return null;
        }

        /// <summary>
        /// Reads the new installer and compares it with the package. When that doesn't work, it shows why.
        /// </summary>
        /// <param name="package">The package that gets it.</param>
        /// <param name="page">The page with the field for the installer.</param>
        private async Task<bool> GiveInstaller(SavedPackage package, string page)
        {
            toUpdate = package;
            string path = GetText(page).Trim('"');
            SetText(page, path);
            if (path.Length == 0) { return ShowFieldProblem(page, "Choose the new installer."); }
            string main = GetMainChoice(page);
            try
            {
                toUpdate = await Task.Run(() => Reserve(toUpdate));
            }
            catch (Exception error) when (IsExpected(error))
            {
                return ShowFieldProblem(page, error.Message);
            }
            if (!await Read(page, path, main, toUpdate.Use, () => { })) { return false; }
            if (MainSignature?.State == SignatureState.NotValid)
            {
                ShowPage(page);
                return ShowFieldProblem(page, "Its signature is not valid, so it may be damaged or changed. Get it "
                    + "again from its maker.");
            }
            PackageUpdate found = await Compare(page);
            if (found == null) { return false; }

            sourceKey = GetSourceKey(path, main) + "|" + toUpdate.Name;
            KeepOpened(toUpdate, Array.Empty<string>(), found);
            FillFound();
            return true;
        }

        /// <summary>Compares the new installer with the package. Returns null when that didn't work.</summary>
        private async Task<PackageUpdate> Compare(string page)
        {
            try
            {
                return await RunInBackground("Reading the files", "Comparing them with " + toUpdate.Name, false,
                    stop => plain == null ? PackageUpdate.Create(toUpdate, source)
                        : PackageUpdate.Create(toUpdate, plain));
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowPage(page);
                ShowFieldProblem(page, error.Message);
                return null;
            }
        }

        /// <summary>Says under the names of step 2 what they were.</summary>
        private void ShowOldNames()
        {
            if (GetText("AppName") != opened.AppName) { AddOld("AppName", opened.AppName); }
            if (GetText("AppVersion") != opened.AppVersion) { AddOld("AppVersion", opened.AppVersion); }
        }

        private void AddOld(string field, string value)
        {
            string hint = Find<TextBlock>(field + "Hint").Text;
            SetHint(field, hint + " It was " + (value.Length > 0 ? value : "empty") + ".");
        }

        /// <summary>Scripts of the opened choices that the packager has not added again.</summary>
        private IReadOnlyList<string> MissingScripts => update == null || plain != null ? new string[0]
            : PackageScript.FindNotReplaced(update.MissingScripts, PackageEntries.SplitLines(GetText("Scripts")));

        private string MissingText => "The package had these scripts, but they can't be found, so they won't "
            + "run: " + string.Join("; ", MissingScripts) + ". ";

        private void ShowMissingScripts()
        {
            SetOptionalText("ScriptsMissing", MissingScripts.Count == 0 ? "" : "Warning: " + MissingText
                + "Add them again here, or go on without them.");
        }

        private void ShowUpdateMessage()
        {
            if (update.Questions.Count > 0)
            {
                ShowPageMessage(ResultState.Warning, "Look at this before you go on",
                    string.Join(Environment.NewLine, update.Questions.Concat(update.Notes)));
            }
            else if (update.Notes.Count > 0)
            {
                ShowPageMessage(ResultState.Info, "Good to know", string.Join(Environment.NewLine, update.Notes));
            }
        }
    }
}
