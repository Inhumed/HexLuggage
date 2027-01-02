using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>One package that can be ticked. Public, because WPF reads it.</summary>
    public sealed class SeveralRow
    {
        internal SeveralRow(UpdateOutcome outcome)
        {
            Installer = outcome.Installer;
            Package = Installer.Package;
            string version = Installer.Version.Length == 0 ? "a version it doesn't say" : Installer.Version;
            Title = Installer.Package.Name + ": " + Installer.Package.AppVersion + " to " + version;
            CanChoose = outcome.Problem.Length == 0;
            IsChosen = CanChoose && outcome.Reasons.Count == 0;
            string text = !CanChoose ? "Can't be built. " + outcome.Problem
                : outcome.Reasons.Count > 0 ? "Look first: " + string.Join(" ", outcome.Reasons)
                : "Nothing needs a look.";
            Details = string.Join(" ", new[] { text, "Choices from " + Package.Origin + "." }
                .Concat(CanChoose ? outcome.Notes : new string[0]));
        }

        internal SeveralRow(SavedPackage package, bool hasOtherWrapper, bool isChosen)
        {
            Package = package;
            Title = package.Name + ": " + (package.Published?.Id ?? package.AppVersion);
            CanChoose = true;
            IsChosen = isChosen;
            Details = (package.Published == null ? "The build in Generated. " : "The live version, as a new build. ")
                + (hasOtherWrapper ? "It has another version of the wrapper."
                    : "It already has the newest wrapper, so nothing would change.")
                + (package.NotUsed.Length > 0 ? " " + package.NotUsed : "");
        }

        internal SeveralRow(IntakeSwap swap)
        {
            Swap = swap;
            string date = swap.Id.Substring(0, 10);
            Title = string.Join(", ", swap.Packages.Select(name => name.Split('\\').Last())) + ", " + date;
            CanChoose = true;
            Details = swap.By + " put " + swap.Added + " in Intake. " + (swap.Old.Count == 0
                ? "Nothing made room for it." : "Goes back: " + string.Join(", ", swap.Old) + ".");
        }

        internal SavedPackage Package { get; }
        /// <summary>What can be undone. Null on the other pages.</summary>
        internal IntakeSwap Swap { get; }
        /// <summary>The newer installer. Null when the package is only built again.</summary>
        internal NewerInstaller Installer { get; }
        public string Title { get; }
        public string Details { get; }
        public bool CanChoose { get; }
        public bool IsChosen { get; set; }

        /// <summary>What a screen reader says.</summary>
        public override string ToString() => Title + ". " + Details;
    }

    /// <summary>Does the same with several packages: update, build again, publish, or change the status.</summary>
    internal sealed partial class PackageWindow
    {
        private const string SeveralPage = "Several";

        // What the button of the page does with the ticked ones.
        private Func<IReadOnlyList<SeveralRow>, Task<WizardResult>> doSeveral;

        private async Task ShowSeveral()
        {
            BulkUpdate bulk = CreateBulkUpdate();
            try
            {
                List<SeveralRow> rows = await RunInBackground("Looking for newer installers",
                    "Reading the files in Intake", true, stop => bulk.Find().Select(found =>
                    {
                        stop.ThrowIfCancellationRequested();
                        return new SeveralRow(bulk.Check(found, stop));
                    }).ToList());
                if (rows.Count > 0)
                {
                    ShowTicks("Update several packages", "Tick the ones to build. What you chose for them stays, and "
                        + "so do the live versions.", rows, UpdateSeveral);
                    return;
                }
                ShowHome();
                ShowPageMessage(ResultState.Info, "Intake has no newer installers",
                    "Put new ones there, with the same kind of file name as before.");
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

        private BulkUpdate CreateBulkUpdate()
        {
            return new BulkUpdate(packages, wrapper, settings.FindSevenZip(), scanner);
        }

        private async Task<WizardResult> DoSeveral()
        {
            List<SeveralRow> chosen = Find<ItemsControl>("SeveralList").Items.Cast<SeveralRow>()
                .Where(row => row.IsChosen).ToList();
            if (chosen.Count == 0)
            {
                ShowPageMessage(ResultState.Error, "Choose at least one package", "");
                return null;
            }
            builtFolder = "";
            SetVisible("OpenFolderButton", false);
            return await doSeveral(chosen);
        }

        private void ShowTicks(string title, string intro, IReadOnlyList<SeveralRow> rows,
            Func<IReadOnlyList<SeveralRow>, Task<WizardResult>> work, string label = "_Build")
        {
            doSeveral = work;
            Find<TextBlock>("SeveralIntro").Text = intro;
            Find<ItemsControl>("SeveralList").ItemsSource = rows;
            ShowAction(SeveralPage, title, label);
        }

        private Task<WizardResult> UpdateSeveral(IReadOnlyList<SeveralRow> chosen)
        {
            BulkUpdate bulk = CreateBulkUpdate();
            Dictionary<SavedPackage, NewerInstaller> installers = chosen.ToDictionary(row => row.Package,
                row => row.Installer);
            return RunSeveral("Building the packages", installers.Keys.ToList(), "built", AfterBuild, package =>
            {
                // Ticking one that needed a look means that it is all right.
                UpdateOutcome outcome = bulk.Build(installers[package], allowReasons: true, replace: true);
                if (outcome.Result == null) { throw new PackageException(outcome.Problem); }
                return AddWarnings("built with " + installers[package].Version + ".",
                    outcome.Result.Check.Warnings);
            });
        }

        // ----- Build again -----

        /// <param name="chosen">The ones to tick. Empty to tick those with another version of the wrapper.</param>
        private async Task ShowRebuildSeveral(IReadOnlyList<SavedPackage> chosen)
        {
            var names = new HashSet<string>(chosen.Select(package => package.Type + "|" + package.Name));
            List<SeveralRow> rows;
            try
            {
                rows = await Task.Run(() => Catalog.ListForRebuild(packages).Select(package =>
                {
                    bool isOther = package.HasOtherWrapper(wrapper);
                    return new SeveralRow(package, isOther, names.Count == 0 ? isOther
                        : names.Contains(package.Type + "|" + package.Name));
                }).ToList());
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The packages could not be checked", error);
                return;
            }
            if (rows.Count == 0)
            {
                ShowPageMessage(ResultState.Info, "No package has the wrapper", "Building the others again changes "
                    + "nothing.");
                return;
            }
            ShowRebuildTicks(rows);
        }

        private void ShowRebuildTicks(IReadOnlyList<SeveralRow> rows)
        {
            ShowTicks("Build several packages again", "The same installers and the same choices, with the wrapper of "
                + "this version of the tool. A build in Generated is replaced. The live versions don't change.", rows,
                ticked => RunSeveral("Building the packages", ticked.Select(row => row.Package).ToList(), "built",
                    AfterBuild, package =>
                    {
                        BuildResult result = new PackageBuilder(packages, wrapper, scanner).Rebuild(package, true);
                        return AddWarnings("built again.", result.Check.Warnings);
                    }));
        }

        // ----- Publish -----

        private void ShowPublishSeveral(IReadOnlyList<SavedPackage> chosen)
        {
            toPublish = chosen;
            Find<TextBlock>("PublishIntro").Text = "Nothing has changed yet. Only publish what you tested, because "
                + "everybody uses the live versions. The versions that are live now stay in Archive.";
            Find<ItemsControl>("PublishList").ItemsSource = chosen.Select(package => new Row(package.Type,
                package.Name + " " + package.AppVersion + ". Virus scan: " + VirusScan.Describe(package.Scan)))
                .ToList();
            SetText("Note", "");
            SetHint("Note", "It is saved with each of them.");
            ShowAction(PublishPage, "Publish " + chosen.Count + " builds", "_Publish");
        }

        private Task<WizardResult> PublishSeveral(IReadOnlyList<SavedPackage> chosen, string note)
        {
            SetVisible("OpenFolderButton", false);
            var publisher = new PackagePublisher(packages, new PackageChecker(wrapper), scanner) { Held = reserved };
            return RunSeveral("Publishing", chosen, "published", "Update " + systems.Names + " with these versions.",
                package =>
                {
                    PublishResult result = publisher.Publish(package.Type, package.Name, note);
                    return AddWarnings(result.Version.Id + " is live.", result.Warnings);
                });
        }

        // ----- All of them -----

        // One of the packages came with a warning, so the whole result is not a plain success.
        private bool hasWarnings;

        private const string AfterBuild = "Test each one on a test PC, then publish it.";

        /// <summary>Does the work for each package. One that fails doesn't stop the others.</summary>
        /// <param name="title">The title of the progress page.</param>
        /// <param name="chosen">The packages.</param>
        /// <param name="done">What happened to them, such as built.</param>
        /// <param name="nextStep">What to do after it.</param>
        /// <param name="work">Runs in the background. Returns what to say about the package.</param>
        private Task<WizardResult> RunSeveral(string title, IReadOnlyList<SavedPackage> chosen, string done,
            string nextStep, Func<SavedPackage, string> work)
        {
            return RunInBackground(title, "Working on " + chosen.Count + " packages", true, stop =>
            {
                hasWarnings = false;
                var lines = new List<string>();
                int finished = 0;
                foreach (SavedPackage package in chosen)
                {
                    string text;
                    if (stop.IsCancellationRequested) { text = "nothing was changed, because you stopped it"; }
                    else
                    {
                        ShowProgressLater("Working on " + package.Name + ", " + (lines.Count + 1) + " of "
                            + chosen.Count);
                        try
                        {
                            text = work(package);
                            finished++;
                        }
                        catch (Exception error) when (IsExpected(error)) { text = "failed. " + error.Message; }
                    }
                    lines.Add(package.Name + ": " + text);
                }
                return DescribeSeveral(finished, lines, done, nextStep, hasWarnings);
            });
        }

        private string AddWarnings(string text, IEnumerable<string> warnings)
        {
            string[] all = new[] { text }.Concat(warnings).ToArray();
            hasWarnings |= all.Length > 1;
            return string.Join(" ", all);
        }

        private static WizardResult DescribeSeveral(int finished, IReadOnlyList<string> lines, string done,
            string nextStep, bool hasWarnings = false)
        {
            ResultState state = finished == lines.Count && !hasWarnings ? ResultState.Success
                : finished > 0 ? ResultState.Warning : ResultState.Error;
            string noun = lines.Count == 1 ? " package was " : " packages were ";
            return new WizardResult(state, finished + " of " + lines.Count + noun + done,
                string.Join(Environment.NewLine, lines))
            {
                NextStep = finished > 0 ? nextStep : "Fix this and try again.",
                ExitCode = finished == lines.Count ? 0 : 2
            };
        }
    }
}
