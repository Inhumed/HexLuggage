using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>Brings installers into Intake: a new one, or newer ones for the packages that are there.</summary>
    internal sealed partial class PackageWindow
    {
        private const string IntakePage = "Intake";
        private const string SearchPage = "Search";

        // The folder that the ticked installers were found in.
        private string searched = "";

        private void RegisterIntake()
        {
            var box = Find<TextBox>("IntakeBox");
            Find<Button>("IntakeFileButton").Click += delegate { Browse.ForInstaller(box); };
            Find<Button>("IntakeFolderButton").Click += delegate { Browse.ForFolder(box); };
            box.TextChanged += delegate { SuggestIntakeName(); };
            Find<Button>("SearchFolderButton").Click += delegate { Browse.ForFolder(Find<TextBox>("SearchBox")); };
        }

        // ----- Add to Intake -----

        private void ShowAddToIntake()
        {
            SetText("Intake", "");
            SetText("IntakeName", "");
            ShowFieldProblem("Intake", "");
            ShowFieldProblem("IntakeName", "");
            ShowAction(IntakePage, "Add an installer to Intake", "_Copy to Intake");
        }

        /// <summary>Fills in a name, unless there is one already or somebody goes on typing.</summary>
        private async void SuggestIntakeName()
        {
            string GetPath() => GetText("Intake").Trim('"').TrimEnd('\\');
            string path = GetPath();
            if (GetText("IntakeName").Length > 0 || !Directory.Exists(path) && !File.Exists(path)) { return; }
            string name = Directory.Exists(path) ? Path.GetFileName(path)
                : await Task.Run(() => IntakeFiles.SuggestName(path));
            if (GetText("IntakeName").Length == 0 && GetPath() == path) { SetText("IntakeName", name); }
        }

        private async Task<WizardResult> AddToIntake()
        {
            var intake = new IntakeFiles(packages);
            string path = GetText("Intake").Trim('"');
            string name = GetText("IntakeName");
            bool isRight = ShowFieldProblem("Intake", intake.GetSourceProblem(path));
            isRight &= ShowFieldProblem("IntakeName", intake.GetNameProblem(name));
            if (!isRight) { return null; }
            string added;
            string left = "";
            try
            {
                added = await RunInBackground("Adding to Intake", "Copying and checking " + Path.GetFileName(path),
                    false, stop =>
                    {
                        string copy = intake.Add(path, name);
                        left = settings.Prepared.Delete(path);
                        return copy;
                    });
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowPage(IntakePage);
                ShowError("It was not added to Intake", error);
                return null;
            }
            ForgetIntake();
            if (left.Length > 0) { Log.Write("Warning", left); }
            string original = Directory.Exists(path) || File.Exists(path) ? "The original is still where it was."
                : "The copy that the plugin made is deleted, and your own files are still where they were.";
            ShowConfirm("Make a package from it now?", "_New package", "It is in Intake. " + original
                + " Cancel leaves it in Intake for later.", new List<Row>
                {
                    new Row("In Intake", added.Substring(packages.Intake.Length + 1)), new Row("From", path)
                }, () =>
                {
                    ShowNew();
                    SetText("Source", added);
                    return Task.FromResult<WizardResult>(null);
                });
            return null;
        }

        // ----- Newer installers in a folder -----

        private void ShowSearch()
        {
            SetText("Search", settings.GetSearchFolder());
            ShowFieldProblem("Search", "");
            ShowAction(SearchPage, "Find newer installers", "_Search");
        }

        private async Task<WizardResult> DoSearch()
        {
            string folder = GetText("Search").Trim('"');
            string problem = new IntakeFiles(packages).GetSearchProblem(folder);
            if (!ShowFieldProblem("Search", problem)) { return null; }
            BulkUpdate bulk = CreateBulkUpdate();
            List<SeveralRow> rows;
            int waiting = 0;
            try
            {
                rows = await RunInBackground("Looking for newer installers", "Reading the files in " + folder, true,
                    stop =>
                    {
                        ILookup<bool, NewerInstaller> all = bulk.FindIn(folder).ToLookup(found => found.IsInIntake);
                        waiting = all[true].Count();
                        return all[false].Select(found =>
                        {
                            stop.ThrowIfCancellationRequested();
                            return new SeveralRow(bulk.Check(found, stop));
                        }).ToList();
                    });
                settings.SetSearchFolder(folder);
            }
            catch (OperationCanceledException)
            {
                ShowPage(SearchPage);
                ShowPageMessage(ResultState.Info, "You stopped it", "Nothing was changed.");
                return null;
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowPage(SearchPage);
                ShowError("The folder could not be searched", error);
                return null;
            }
            string left = waiting == 0 ? "" : " Not listed, because Intake has the same installer already: " + waiting
                + ". To build with that, choose Find newer installers in Intake in the Tools menu.";
            if (rows.Count == 0 && waiting > 0)
            {
                ShowPage(SearchPage);
                ShowPageMessage(ResultState.Info, "There is nothing new to copy", left.Trim());
                return null;
            }
            if (rows.Count == 0)
            {
                ShowPage(SearchPage);
                ShowPageMessage(ResultState.Info, "This folder has no newer installers", "A file counts when it is "
                    + "named like the installer that a package has now, with any version. For another name, select the "
                    + "package and choose Update.");
                return null;
            }
            searched = folder;
            ShowTicks("Newer installers", "Found in " + folder + ". Tick the ones to use. They are copied to Intake, "
                + "and the older installers of these packages move to Intake Replaced. Nothing is built yet." + left,
                rows, CopyFound, "_Copy to Intake");
            return null;
        }

        /// <summary>Copies them, and then asks whether to update the packages.</summary>
        private async Task<WizardResult> CopyFound(IReadOnlyList<SeveralRow> chosen)
        {
            var intake = new IntakeFiles(packages);
            var moved = new List<NewerInstaller>();
            var failed = new List<string>();
            await RunInBackground("Copying to Intake", "Copying and checking the installers", false, stop =>
            {
                // Two packages can be made from the same installer.
                foreach (IGrouping<string, NewerInstaller> same in chosen.Select(row => row.Installer)
                    .GroupBy(installer => installer.Path, StringComparer.OrdinalIgnoreCase))
                {
                    try { moved.AddRange(intake.Replace(same.ToList())); }
                    catch (Exception error) when (IsExpected(error))
                    {
                        failed.Add(string.Join(", ", same.Select(entry => entry.Package.Name)) + ": " + error.Message);
                    }
                }
                return true;
            });
            ForgetIntake();
            if (moved.Count == 0)
            {
                return new WizardResult(ResultState.Error, "No installer was copied",
                    string.Join(Environment.NewLine, failed)) { NextStep = "Fix this and try again.", ExitCode = 2 };
            }
            ShowConfirm("Update these packages now?", "_Update", "The new installers are in Intake. The ones in "
                + searched + " are still there. Update opens the checklist with these packages ticked, and shows what "
                + "would change before it builds. Cancel leaves them in Intake for later.",
                moved.Select(entry => new Row(entry.Package.Name, entry.Package.AppVersion + " to "
                    + (entry.Version.Length == 0 ? "a version it doesn't say" : entry.Version))).ToList(), () =>
                {
                    ShowAllPackages(moved);
                    return Task.FromResult<WizardResult>(null);
                });
            if (failed.Count > 0)
            {
                ShowPageMessage(ResultState.Warning, "Some installers were not copied",
                    string.Join(Environment.NewLine, failed));
            }
            return null;
        }

        // ----- Put back -----

        private async Task ShowPutBack()
        {
            PackagesFolder folder = packages;
            try
            {
                var problems = new List<string>();
                List<SeveralRow> rows = await Task.Run(() => IntakeSwap.List(folder, problems).Select(swap =>
                    new SeveralRow(swap)).ToList());
                if (rows.Count == 0 && problems.Count == 0)
                {
                    ShowPageMessage(ResultState.Info, "There is nothing to put back", "Intake Replaced has no older "
                        + "installers.");
                    return;
                }
                if (rows.Count > 0)
                {
                    ShowTicks("Put older installers back", "Tick what to undo. The older installers go back to Intake, "
                        + "and the newer ones move to Intake Replaced. Packages don't change. To free space, delete "
                        + "folders in Intake Replaced yourself.", rows, PutBack, "_Put back");
                }
                if (problems.Count > 0)
                {
                    ShowPageMessage(ResultState.Warning, "Some older installers can't be put back here",
                        string.Join(Environment.NewLine, problems));
                }
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("Intake Replaced could not be read", error);
            }
        }

        private async Task<WizardResult> PutBack(IReadOnlyList<SeveralRow> chosen)
        {
            // The last one first, because an earlier one may need its place.
            WizardResult result = await RunInBackground("Putting back", "Moving the installers", false, stop =>
            {
                var lines = new List<string>();
                int finished = 0;
                foreach (IntakeSwap swap in chosen.Select(row => row.Swap))
                {
                    string text = "put back";
                    try
                    {
                        swap.PutBack();
                        finished++;
                    }
                    catch (Exception error) when (IsExpected(error)) { text = "failed. " + error.Message; }
                    lines.Add(string.Join(", ", swap.Packages) + ": " + text);
                }
                return DescribeSeveral(finished, lines, "put back in Intake", "");
            });
            foreach (string key in chosen.SelectMany(row => row.Swap.Packages)) { foundInIntake.Remove(key); }
            return result;
        }
    }
}
