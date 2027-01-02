using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Input;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>The page with a tick for every package, and one button for each thing to do with the ticked.</summary>
    internal sealed partial class PackageWindow
    {
        private const string ChecklistPage = "Checklist";
        private const string WithoutIntune = "Without Intune files";
        private const string WithoutBmc = "Without BMC rules";

        private static readonly Dictionary<string, Func<ChecklistRow, bool>> ChecklistChoices =
            new Dictionary<string, Func<ChecklistRow, bool>>
            {
                [Everything] = row => true,
                [OnlyAttention] = row => row.Summary.Attention.Count > 0,
                ["Newer installer"] = row => row.HasNewer,
                ["Ready to publish"] = row => ChecklistAction.All["TickedPublish"].Fits(row.Summary),
                [WithoutIntune] = row => row.Summary.CanDeliver && !row.Summary.HasIntuneFiles,
                [WithoutBmc] = row => row.Summary.CanDeliver && !row.Summary.HasBmcRules,
                ["No download address"] = row => row.Summary.Current.Details.Address.Length == 0,
                ["Ticked"] = row => row.IsTicked
            };

        private IReadOnlyList<ChecklistRow> checklist = new ChecklistRow[0];
        // The keys of the ticked packages, which stay ticked when the list is read again.
        private readonly HashSet<string> ticked = new HashSet<string>();
        // Reading an installer takes long, so each one is read once for the version that it is compared with.
        private readonly Dictionary<string, FoundInstaller> foundInIntake = new Dictionary<string, FoundInstaller>();
        // True while the window itself changes ticks, so it doesn't answer to its own change.
        private bool isTicking;

        /// <summary>What was found for one version of a package.</summary>
        private sealed class FoundInstaller
        {
            public string ComparedWith { get; set; }
            /// <summary>Null when Intake has none.</summary>
            public NewerInstaller Newer { get; set; }
            /// <summary>True when somebody chose this file, so a search must not replace it.</summary>
            public bool IsGiven { get; set; }
        }

        private void RegisterChecklist()
        {
            AddHome(ChecklistPage, "Checklist", "Checklist");
            Find<ComboBox>("TickShowCombo").ItemsSource = ChecklistChoices.Keys.ToArray();
            Find<ComboBox>("TickTypeCombo").ItemsSource = TypeChoices;
            foreach (string name in new[] { "TickShowCombo", "TickTypeCombo" })
            {
                Find<ComboBox>(name).SelectedIndex = 0;
                Find<ComboBox>(name).SelectionChanged += delegate { FilterChecklist(); };
            }
            Find<TextBox>("TickFindBox").TextChanged += delegate { FilterChecklist(); };
            Find<Button>("ToListButton").Click += delegate { ShowList(); };
            var all = Find<CheckBox>("TickAllCheck");
            // Not Click, because a screen reader changes the tick without one.
            all.Checked += delegate { TickShown(true); };
            all.Unchecked += delegate { TickShown(false); };
            var list = Find<ListView>("Checklist");
            list.SelectionChanged += delegate { ShowTickedDetails(); };
            // The preview event, because the list itself uses the space bar to select.
            list.PreviewKeyDown += (sender, e) =>
            {
                if (e.Key != Key.Space || list.SelectedItems.Count == 0) { return; }
                e.Handled = true;
                TickSelected(list.SelectedItems.Cast<ChecklistRow>().ToList());
            };
            var work = new Dictionary<string, Func<IReadOnlyList<PackageSummary>, Task>>
            {
                ["TickedUpdate"] = UpdateTicked, ["TickedRebuild"] = RebuildTicked, ["TickedPublish"] = PublishTicked,
                ["TickedIntune"] = PrepareTickedForIntune, ["TickedBmc"] = PrepareTickedForBmc,
                ["TickedStatus"] = ChangeTickedStatus, ["TickedExport"] = ExportTicked
            };
            foreach (KeyValuePair<string, Func<IReadOnlyList<PackageSummary>, Task>> entry in work)
            {
                Find<Button>(entry.Key + "Button").Click += delegate { Start(() => DoTicked(entry.Key, entry.Value)); };
            }
            ShowTicked();
            ShowTickedDetails();
        }

        private bool IsChecklist => CurrentPage == ChecklistPage;

        private void ShowChecklist()
        {
            if (!IsChecklist) { UseHome(ChecklistPage); }
        }

        /// <summary>
        /// Opens the checklist with exactly these packages ticked. Each one is updated with the installer given here,
        /// also when its file has another name than the package's own installer.
        /// </summary>
        internal void ShowAllPackages(IReadOnlyList<NewerInstaller> found)
        {
            ticked.Clear();
            foreach (NewerInstaller installer in found)
            {
                string key = PackageSummary.GetKey(installer.Package);
                ticked.Add(key);
                foundInIntake[key] = new FoundInstaller
                {
                    ComparedWith = GetVersionKey(installer.Package), Newer = installer, IsGiven = true
                };
            }
            SetText("TickFind", "");
            Find<ComboBox>("TickTypeCombo").SelectedIndex = 0;
            Find<ComboBox>("TickShowCombo").SelectedIndex = 0;
            UseHome(ChecklistPage);
        }

        // ----- The list -----

        private async void FillChecklist()
        {
            PackagesFolder folder = packages;
            DeploymentSystems shown = systems;
            if (folder == null)
            {
                SetOptionalText("TickEmptyText", "Choose your Packages folder in Settings first.");
                return;
            }
            if (checklist.Count == 0) { SetOptionalText("TickEmptyText", "Loading"); }
            try
            {
                IReadOnlyList<PackageSummary> all = await Task.Run(() => PackageOverview.List(folder, shown));
                // Another folder may have been chosen in the meantime.
                if (packages != folder || systems != shown) { return; }
                List<ChecklistRow> rows = all.Select(summary => new ChecklistRow(summary,
                    ticked.Contains(summary.Key))).ToList();
                // A package that is gone can't stay ticked.
                ticked.IntersectWith(all.Select(summary => summary.Key));
                foreach (ChecklistRow row in rows) { row.PropertyChanged += delegate { KeepTick(row); }; }
                checklist = rows;
                FilterChecklist();
                await FindNewerFor(folder, rows);
            }
            catch (Exception error) when (IsExpected(error))
            {
                if (IsChecklist) { ShowError("Your packages could not be listed", error); }
                if (checklist.Count == 0) { SetOptionalText("TickEmptyText", "The list could not be loaded."); }
            }
        }

        /// <summary>Looks in Intake for each package. The list is there already, and fills up line by line.</summary>
        private async Task FindNewerFor(PackagesFolder folder, IReadOnlyList<ChecklistRow> rows)
        {
            bool canLook = true;
            foreach (ChecklistRow row in rows)
            {
                string key = row.Summary.Key;
                SavedPackage newest = row.Summary.Latest;
                string version = GetVersionKey(newest);
                if (!foundInIntake.TryGetValue(key, out FoundInstaller found) || found.ComparedWith != version)
                {
                    found = new FoundInstaller { ComparedWith = version };
                    try
                    {
                        if (canLook) { found.Newer = await Task.Run(() => NewerInstaller.FindNewest(folder, newest)); }
                    }
                    catch (Exception error) when (IsExpected(error))
                    {
                        canLook = false;
                        if (IsChecklist) { ShowError("Intake could not be searched", error); }
                    }
                    // The list was read again in the meantime, so somebody else is looking now.
                    if (checklist != rows) { return; }
                    if (canLook) { foundInIntake[key] = found; }
                }
                row.SetNewer(found.Newer);
            }
            // Only now is it known which packages have one.
            if ((string)Find<ComboBox>("TickShowCombo").SelectedItem == "Newer installer") { FilterChecklist(); }
            ShowTicked();
        }

        /// <summary>Makes the next look at the list search Intake again.</summary>
        private void ForgetIntake()
        {
            foreach (string key in foundInIntake.Where(pair => !pair.Value.IsGiven).Select(pair => pair.Key).ToList())
            {
                foundInIntake.Remove(key);
            }
        }

        private static string GetVersionKey(SavedPackage package)
        {
            return package.Published?.Id ?? package.MadeAt.Ticks.ToString();
        }

        /// <summary>Shows the lines that fit the search. A tick stays, also on a line that is hidden.</summary>
        private void FilterChecklist()
        {
            if (checklist.Count == 0)
            {
                ShowTicked();
                if (packages != null)
                {
                    SetOptionalText("TickEmptyText", "There are no packages yet. New package in the menu File makes "
                        + "the first one.");
                }
                return;
            }
            var list = Find<ListView>("Checklist");
            string selected = (list.SelectedItem as ChecklistRow)?.Summary.Key;
            var type = (string)Find<ComboBox>("TickTypeCombo").SelectedItem;
            var words = new CatalogFilter { Text = GetText("TickFind"), Type = type == AnyType ? "" : type };
            Func<ChecklistRow, bool> fits = ChecklistChoices[(string)Find<ComboBox>("TickShowCombo").SelectedItem];
            List<ChecklistRow> rows = checklist.Where(row => fits(row) && row.Summary.Matches(words)).ToList();
            list.ItemsSource = rows;
            list.SelectedItem = rows.FirstOrDefault(row => row.Summary.Key == selected);
            FocusSelected(list);
            SetOptionalText("TickEmptyText", rows.Count > 0 ? ""
                : "Nothing fits. Change the search, or choose " + Everything + ".");
            ShowTicked();
        }

        // ----- Ticks -----

        private void KeepTick(ChecklistRow row)
        {
            bool isChanged = row.IsTicked ? ticked.Add(row.Summary.Key) : ticked.Remove(row.Summary.Key);
            if (isChanged && !isTicking) { ShowTicked(); }
        }

        private void TickShown(bool isTicked)
        {
            if (!isTicking) { Tick(Find<ListView>("Checklist").Items.Cast<ChecklistRow>(), isTicked); }
        }

        /// <summary>Ticks the selected lines. When all of them have a tick, it takes the ticks away.</summary>
        private void TickSelected(IReadOnlyList<ChecklistRow> rows) => Tick(rows, !rows.All(row => row.IsTicked));

        private void Tick(IEnumerable<ChecklistRow> rows, bool isTicked)
        {
            isTicking = true;
            foreach (ChecklistRow row in rows.ToList()) { row.IsTicked = isTicked; }
            isTicking = false;
            ShowTicked();
        }

        /// <summary>Says how many are ticked, and on each button how many of them it works for.</summary>
        private void ShowTicked()
        {
            List<ChecklistRow> chosen = checklist.Where(row => row.IsTicked).ToList();
            foreach (KeyValuePair<string, ChecklistAction> action in ChecklistAction.All)
            {
                int fitting = chosen.Count(row => action.Value.Fits(row.Summary));
                var button = Find<Button>(action.Key + "Button");
                button.Content = action.Value.Label + (fitting > 0 ? " (" + fitting + ")" : "");
                button.IsEnabled = fitting > 0;
            }
            List<ChecklistRow> shown = Find<ListView>("Checklist").Items.Cast<ChecklistRow>().ToList();
            int hidden = chosen.Except(shown).Count();
            isTicking = true;
            Find<CheckBox>("TickAllCheck").IsChecked = shown.Count > 0 && shown.All(row => row.IsTicked);
            isTicking = false;
            Find<TextBlock>("TickCountText").Text = chosen.Count + " of " + checklist.Count + " ticked"
                + (hidden == 0 ? "" : ", " + hidden + " of them hidden by the search");
        }

        /// <summary>Says under the list what the selected package needs.</summary>
        private void ShowTickedDetails()
        {
            var list = Find<ListView>("Checklist");
            PackageSummary summary = list.SelectedItems.Count == 1 ? ((ChecklistRow)list.SelectedItem).Summary : null;
            var lines = new List<string>();
            if (summary == null)
            {
                lines.Add("Tick the packages, then choose what to do with them. Each button says for how many of them "
                    + "it works, and shows what it will do before it starts.");
            }
            else
            {
                lines.Add(summary.Name + ": " + (summary.Current.AppName + " " + summary.Current.AppVersion).Trim()
                    + ".");
                lines.AddRange(summary.Attention);
                if (summary.Checksum != null) { lines.Add("BMC: " + summary.Checksum.Text); }
                string address = summary.Current.Details.Address;
                lines.Add(address.Length > 0 ? "Get it from: " + address
                    : "No download address is saved yet. Notes, in the menu Package, keeps it.");
                if (summary.Current.Details.Note.Length > 0) { lines.Add("Notes: " + summary.Current.Details.Note); }
            }
            Find<TextBlock>("TickSelectedText").Text = string.Join(Environment.NewLine, lines);
        }

        // ----- What the buttons do -----

        /// <summary>Starts an action with the ticked packages that fit, and says which ones it leaves out.</summary>
        private async Task DoTicked(string name, Func<IReadOnlyList<PackageSummary>, Task> work)
        {
            ChecklistAction action = ChecklistAction.All[name];
            List<PackageSummary> chosen = checklist.Where(row => row.IsTicked).Select(row => row.Summary).ToList();
            List<PackageSummary> leftOut = chosen.Where(summary => !action.Fits(summary)).ToList();
            await work(chosen.Where(action.Fits).ToList());
            // An action that ended on this page has said what happened. A message of its own goes first too.
            if (leftOut.Count == 0 || IsHome || CurrentPage == "Result"
                || Find<Border>("MessageBar").Visibility == System.Windows.Visibility.Visible)
            {
                return;
            }
            // Many can have the same reason, so each reason is there once.
            ShowPageMessage(ResultState.Info, leftOut.Count == 1 ? "1 ticked package is left out"
                : leftOut.Count + " ticked packages are left out", string.Join(Environment.NewLine,
                    leftOut.GroupBy(action.FindReason).Select(group => group.Key + ": "
                        + string.Join(", ", group.Select(summary => summary.Name)) + ".")));
        }

        private async Task UpdateTicked(IReadOnlyList<PackageSummary> chosen)
        {
            BulkUpdate bulk = CreateBulkUpdate();
            try
            {
                List<SeveralRow> rows = await RunInBackground("Looking at the new installers",
                    "Comparing them with the packages", true, stop => chosen.Select(summary =>
                    {
                        stop.ThrowIfCancellationRequested();
                        return new SeveralRow(bulk.Check(summary.Newer, stop));
                    }).ToList());
                ShowTicks("Update the ticked packages", "These are built in Generated. What you chose for them stays, "
                    + "and so do the live versions. One that needs a look first has no tick here.", rows,
                    UpdateSeveral);
            }
            catch (OperationCanceledException)
            {
                ShowHome();
                ShowPageMessage(ResultState.Info, "You stopped it", "Nothing was changed.");
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowHome();
                ShowError("Intake could not be searched", error);
            }
        }

        private async Task RebuildTicked(IReadOnlyList<PackageSummary> chosen)
        {
            try
            {
                ShowRebuildTicks(await Task.Run(() => chosen.Select(summary => new SeveralRow(summary.Latest,
                    summary.Latest.HasOtherWrapper(wrapper), true)).ToList()));
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The packages could not be checked", error);
            }
        }

        private async Task PublishTicked(IReadOnlyList<PackageSummary> chosen)
        {
            if (chosen.Count == 1) { await ShowPublish(chosen[0].Build); }
            else { ShowPublishSeveral(chosen.Select(summary => summary.Build).ToList()); }
        }

        private Task ChangeTickedStatus(IReadOnlyList<PackageSummary> chosen)
        {
            ShowStatus(chosen.Select(summary => summary.Live).ToList());
            return Task.CompletedTask;
        }

        private async Task PrepareTickedForIntune(IReadOnlyList<PackageSummary> chosen)
        {
            PackagesFolder folder = packages;
            IReadOnlyList<PackingTool> tools;
            try { tools = await Task.Run(() => PackingTool.List(folder)); }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The files for Intune can't be made", error);
                return;
            }
            if (tools.Count == 0)
            {
                ShowPageMessage(ResultState.Warning, "Microsoft's packing tool is missing", "Get "
                    + PackingTool.ProgramName + " from " + PackingTool.Address + ", package it as a tool for packagers "
                    + "and publish it.");
                return;
            }
            string tool = tools[0].Name;
            List<SavedPackage> live = chosen.Select(summary => summary.Live).ToList();
            ShowConfirm("Make the files for Intune", "_Make files", "Each package uses the answers that are saved for "
                + "it and the organization defaults. To look at them first, select the package in the list and choose "
                + "Intune. The packing tool is " + tool + ".", chosen.Select(summary => new Row(summary.Name,
                    summary.Live.Published.Id + (summary.HasIntuneFiles ? ". Its files are made again" : ""))).ToList(),
                () => RunSeveral("Making the files for Intune", live, "prepared for Intune",
                    "Add or update the apps in Intune with the .intunewin files and the values in "
                        + IntuneBuilder.SettingsName + ". When an answer is missing, select the package in the list "
                        + "and choose Intune.", package =>
                    {
                        IntuneResult result = new IntuneBuilder(folder, wrapper)
                            .Build(package.Type, package.Name, tool);
                        return AddWarnings("in " + result.Folder + ".", result.Warnings);
                    }));
        }

        private async Task PrepareTickedForBmc(IReadOnlyList<PackageSummary> chosen)
        {
            PackagesFolder folder = packages;
            string problem;
            try
            {
                problem = await Task.Run(() => new BmcChecksums(BmcSettings.Read(folder)).GetScriptProblem());
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The checksum could not be looked up", error);
                return;
            }
            List<SavedPackage> live = chosen.Select(summary => summary.Live).ToList();
            ShowConfirm("Prepare for BMC", "_Make rules", "The rules need the checksum of what BMC packed. Where it is "
                + "not known yet, this asks the script for it. Each package uses the answers that are saved for it. "
                + problem,
                chosen.Select(summary => new Row(summary.Name, summary.Live.Published.Id + ". "
                    + (summary.Checksum.State == ChecksumState.Current ? "Makes the rules"
                        : "Asks for the checksum. " + summary.Checksum.Text))).ToList(),
                () => RunSeveral("Preparing for BMC", live, "prepared for BMC", "Import the rules in BMC. Where the "
                    + "checksum was asked for, publish the package in BMC first, then do this again. When an answer "
                    + "is missing, select the package in the list and choose BMC.", package =>
                    {
                        BmcResult result = new BmcBuilder(folder).Build(package.Type, package.Name);
                        string links = result.Links.Count == 0 ? "" : "Add on the rule's Dependencies tab: "
                            + string.Join("; ", result.Links) + ".";
                        return string.Join(" ", new[] { result.IsMade ? "rules in " + result.Folder + "."
                            : "the checksum was asked for.", links }.Concat(result.Warnings)
                            // It is about the script, not about one package, and was said before.
                            .Where(text => text.Length > 0 && text != problem));
                    }));
        }

        private async Task ExportTicked(IReadOnlyList<PackageSummary> chosen)
        {
            string target = Browse.ForFolder("");
            if (target == null) { return; }
            ShowResult(await RunSeveral("Saving the choices", chosen.Select(summary => summary.Latest).ToList(),
                "exported", "", package =>
                {
                    string file = FileStore.Combine(target, package.Name + " " + package.AppVersion + ".json");
                    if (FileStore.FileExists(file))
                    {
                        throw new PackageException("This file is already there: " + file);
                    }
                    FileStore.WriteText(file, package.Export());
                    return "saved as " + file;
                }));
        }
    }
}
