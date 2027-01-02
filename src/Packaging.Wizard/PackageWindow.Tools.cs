using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>What the menus do that needs no steps: status, rebuild, checks, a look inside an installer.</summary>
    internal sealed partial class PackageWindow
    {
        private const string ConfirmPage = "Confirm";
        private const string StatusPage = "Status";

        private static readonly Dictionary<string, string> StatusMeanings = new Dictionary<string, string>
        {
            ["Published"] = "It is live, but nobody approved it, or somebody took the approval back.",
            ["Validated"] = "Somebody tested it and approves it.",
            ["Deployed"] = "Your deployment tool gives it to PCs.",
            ["Legacy"] = "It stays for the PCs that have it, but nobody should install it any more."
        };

        // What the button of the confirm page does.
        private Func<Task<WizardResult>> confirmed;
        private IReadOnlyList<SavedPackage> toChange;

        private void RegisterStatus()
        {
            var combo = Find<ComboBox>("StatusCombo");
            combo.SelectionChanged += delegate
            {
                SetHint("Status", combo.SelectedItem == null ? "" : StatusMeanings[(string)combo.SelectedItem]);
            };
        }

        private void ShowConfirm(string title, string label, string intro, IReadOnlyList<Row> rows,
            Func<Task<WizardResult>> work)
        {
            confirmed = work;
            Find<TextBlock>("ConfirmIntro").Text = intro;
            Find<ItemsControl>("ConfirmList").ItemsSource = rows;
            ShowAction(ConfirmPage, title, label);
        }

        // ----- Status -----

        private void ShowStatus() => ShowStatus(Selected == null ? SelectedPackages : new[] { Selected });

        /// <param name="live">The live versions that get another status.</param>
        private void ShowStatus(IReadOnlyList<SavedPackage> live)
        {
            toChange = live;
            string[] now = toChange.Select(package => package.Published.Status).Distinct().ToArray();
            // Only what every one of them can become.
            string[] next = toChange.Select(package => PackageRecord.GetNextStatuses(package.Published))
                .Aggregate((all, others) => all.Intersect(others).ToArray()).ToArray();
            if (next.Length == 0)
            {
                ShowPageMessage(ResultState.Error, "There is no status that fits all of them",
                    "They are " + string.Join(" and ", now) + " now. Change them in smaller groups.");
                return;
            }
            string which = toChange.Count == 1 ? toChange[0].Name + " " + toChange[0].Published.Id + " is "
                : string.Join(", ", toChange.Select(package => package.Name)) + " are ";
            Find<TextBlock>("StatusIntro").Text = which + string.Join(" and ", now)
                + " now. This changes only what the list says, not the package.";
            var combo = Find<ComboBox>("StatusCombo");
            combo.ItemsSource = next;
            combo.SelectedIndex = 0;
            SetText("StatusNote", "");
            ShowAction(StatusPage, "Change the status", "_Change status");
        }

        /// <returns>Null for one package, because the list says that it was changed.</returns>
        private async Task<WizardResult> SaveStatus()
        {
            var status = (string)Find<ComboBox>("StatusCombo").SelectedItem;
            string note = GetText("StatusNote");
            if (toChange.Count > 1)
            {
                return await RunSeveral("Changing the status", toChange, "changed", "", package =>
                {
                    SetStatus(package, status, note);
                    return status;
                });
            }
            SavedPackage only = toChange[0];
            try { await Task.Run(() => SetStatus(only, status, note)); }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The status was not changed", error);
                return null;
            }
            ShowHome();
            ShowPageMessage(ResultState.Success, only.Name + " is " + status + " now", "");
            return null;
        }

        // Runs in the background, so it must not touch the window.
        private void SetStatus(SavedPackage package, string status, string note)
        {
            // The page was about this version, and not about one that somebody published since.
            string live = PackageRecord.Open(packages.GetBuilt(package.Type, package.Name))?.Live?.Id;
            if (live != package.Published.Id)
            {
                throw new PackageException("Version " + live + " is live now. Look at that one first.");
            }
            var publisher = new PackagePublisher(packages, new PackageChecker(wrapper), scanner);
            publisher.SetStatus(package.Type, package.Name, status, note);
        }

        // ----- Rebuild -----

        private async Task ShowRebuild()
        {
            SavedPackage package = Selected;
            if (package == null)
            {
                await ShowRebuildSeveral(SelectedPackages);
                return;
            }
            string build = packages.GetGenerated(package.Type, package.Name);
            bool replaces = await Task.Run(() => FileStore.FolderExists(FileStore.Combine(build, "Build")));
            ShowConfirm("Build it again", "Re_build", "The same installer and the same choices, with the wrapper of "
                + "this version of the tool. The live version doesn't change.", new List<Row>
                {
                    new Row("Package", package.Name + ", in " + package.Type),
                    new Row("App", package.AppName + " " + package.AppVersion),
                    new Row("Started from", DescribeOrigin(package)),
                    new Row("Is made in", build),
                    new Row("Earlier build", replaces ? "There is one. It will be replaced" : "None")
                }, () => RunInBackground("Building the package", "Copying and checking " + package.Name, false,
                    stop => Rebuild(package, replaces)));
        }

        // Runs in the background, so it must not touch the window.
        private WizardResult Rebuild(SavedPackage package, bool replaces)
        {
            try
            {
                BuildResult result = new PackageBuilder(packages, wrapper, scanner).Rebuild(package, replaces);
                builtFolder = result.PackageFolder;
                string text = string.Join(" ", new[] { result.Check.FileCount + " files in " + builtFolder + "." }
                    .Concat(result.Check.Warnings));
                return new WizardResult(result.Check.Warnings.Count == 0 ? ResultState.Success : ResultState.Warning,
                    package.Name + " was built again", text) { NextStep = "Test it on a test PC, then publish it." };
            }
            catch (Exception error) when (IsExpected(error))
            {
                return new WizardResult(ResultState.Error, package.Name + " wasn't built", error.Message)
                {
                    NextStep = "Fix this and try again. An earlier build is still there.",
                    Code = ErrorCodes.Get(error), ExitCode = 2
                };
            }
        }

        // ----- Tools -----

        private async Task ShowDamage()
        {
            try
            {
                IReadOnlyList<string> problems = await RunInBackground("Checking the packages",
                    "Comparing every file with what was built", true, stop => Catalog.FindDamage(packages, stop));
                ShowHome();
                ShowPageMessage(problems.Count == 0 ? ResultState.Success : ResultState.Warning,
                    problems.Count == 0 ? "No package is damaged" : "Files changed or are missing",
                    problems.Count == 0 ? "Every file is the same as when it was built, past versions included."
                        : string.Join(Environment.NewLine, problems));
            }
            catch (OperationCanceledException)
            {
                ShowHome();
                ShowPageMessage(ResultState.Info, "You stopped it", "Not every package was checked.");
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowHome();
                ShowError("The packages could not be checked", error);
            }
        }

        private async Task ShowActivity()
        {
            const int most = 200;
            try
            {
                IReadOnlyList<KeyValuePair<string, HistoryEntry>> history =
                    await Task.Run(() => Catalog.ListHistory(packages));
                List<Row> rows = history.Take(most).Select(pair => new Row(
                    pair.Value.At.ToString("g", CultureInfo.CurrentCulture), pair.Key + " " + pair.Value.Version + ": "
                        + pair.Value.Action + ", by " + pair.Value.By
                        + (pair.Value.Note.Length > 0 ? ". " + pair.Value.Note : ""))).ToList();
                ShowConfirm("Activity log", "", rows.Count == 0 ? "Nothing was published yet." : rows.Count == most
                    ? "The last " + most + " things that were done with published packages."
                    : "What everybody did with the published packages, the newest first.", rows, null);
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The activity could not be read", error);
            }
        }

        /// <summary>Shows what is in an installer without making a package.</summary>
        private async Task Inspect(bool onlyArguments)
        {
            string path = Browse.ForInstallers(onlyOne: true).FirstOrDefault();
            if (path == null || !await Read(ListPage, path, "", PackageUse.Wrapper, () => { })) { return; }
            List<Row> rows;
            if (onlyArguments)
            {
                InstallerInfo main = source.Main;
                IReadOnlyList<ArgumentEntry> found = await Task.Run(() => ArgumentFinder.Find(main));
                rows = found.Select(entry => new Row(entry.Text, string.Join(" ", new[] { entry.Meaning,
                    "From: " + entry.Source + (entry.IsCertain ? "." : ", possible but not proven.") }).Trim()))
                    .ToList();
            }
            else
            {
                rows = new[] { new Row("App", OrNotFound((source.AppName.Value + " " + source.Version.Value).Trim())) }
                    .Concat(DescribeSource()).Concat(source.Inner.Select(info => new Row("Holds", info.FileName)))
                    .Concat(source.Notes.Select(note => new Row("Note", note))).ToList();
            }
            string name = Path.GetFileName(path);
            ShowConfirm(onlyArguments ? "Arguments of an installer" : "Inside an installer", "_Make a package",
                rows.Count == 0 ? "None found in " + name + ". It may still accept some."
                    : name + " was only read, not run. Nothing was made.", rows, () =>
                    {
                        ShowHome();
                        ShowNew();
                        SetText("Source", path);
                        return Task.FromResult<WizardResult>(null);
                    });
        }

        private void CopyCommands()
        {
            SavedPackage selected = Selected;
            try
            {
                Clipboard.SetText(PackageCommands.GetText(packages, selected, systems));
                ShowPageMessage(ResultState.Success, "Commands copied",
                    "The commands of " + selected.Name + " for " + systems.Names + ". Paste them where you need them.");
            }
            // Another program can hold the clipboard for a moment.
            catch (System.Runtime.InteropServices.ExternalException error)
            {
                ShowError("The commands were not copied. Try again", error);
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The commands were not copied", error);
            }
        }
    }
}
