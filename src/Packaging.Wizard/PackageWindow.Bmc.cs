using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>The page that makes the rules for BMC, once the checksum of a published package is known.</summary>
    internal sealed partial class PackageWindow
    {
        private const string BmcPage = "Bmc";

        private DeliveryForm bmcForm;
        // The live version that the page is about.
        private SavedPackage forBmc;
        private DeliveryChoices bmcChoices;
        private DeliveryDefaults bmcDefaults;

        private void RegisterBmc()
        {
            bmcForm = new DeliveryForm(Find<TabControl>("BmcTabs"), true, "Bmc");
            Find<Button>("CheckChecksumButton").Click += async delegate { await ShowChecksum(); };
            Find<Button>("BrowseChecksumButton").Click += delegate
            {
                Browse.ForFolder(Find<TextBox>("BmcChecksumFolderBox"));
            };
            Find<TextBox>("BmcInstallFolderBox").TextChanged += delegate { ShowBmcTarget(); };
            Find<TextBox>("BmcClosedFolderBox").TextChanged += delegate { ShowBmcTarget(); };
            bmcForm.Ticked += ShowBmcTarget;
            Find<Button>("SaveBmcButton").Click += async delegate
            {
                if (!await SaveBmc()) { return; }
                ShowHome();
                ShowPageMessage(ResultState.Success, "Answers for BMC saved", "They belong to " + forBmc.Name
                    + " and its next versions. No rules were made.");
            };
        }

        private async Task ShowBmc()
        {
            SavedPackage selected = GetSelected();
            PackagesFolder folder = packages;
            BmcSettings settings = null;
            try
            {
                await Task.Run(() =>
                {
                    // Read again, because somebody may have published another version.
                    forBmc = DeliveryFiles.FindLive(folder, selected.Type, selected.Name);
                    bmcChoices = DeliveryChoices.Read(folder, selected.Type, selected.Name);
                    bmcDefaults = DeliveryDefaults.Read(folder);
                    settings = BmcSettings.Read(folder);
                });
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError(selected.Name + " can't be prepared for BMC", error);
                return;
            }
            Find<TextBlock>("BmcIntro").Text = "For " + forBmc.Name + " " + forBmc.Published.Id + ". BMC packs the "
                + "package itself. The rules start it, and they need the checksum of what BMC packed.";
            bmcForm.Show(forBmc.Use, new DeliveryAnswers(forBmc, bmcChoices, bmcDefaults));
            ShowBmcFolders("Bmc", settings);
            ShowBmcTarget();
            ShowAction(BmcPage, "Prepare for BMC", "_Make rules");
            await ShowChecksum();
        }

        private void ShowBmcTarget()
        {
            if (forBmc == null) { return; }
            bool isClosed = bmcForm.IsTicked("closedFolder");
            string target = "This package goes to " + string.Join("\\", GetText(isClosed ? "BmcClosedFolder"
                : "BmcInstallFolder").TrimEnd('\\'), forBmc.Type, forBmc.Name)
                + ". Set the same destination path for it in BMC.";
            SetHint("BmcInstallFolder", isClosed ? "Not for this package." : target);
            SetHint("BmcClosedFolder", isClosed ? target : "For packages that hold a secret. Not for this package.");
        }

        /// <summary>Shows how far the checksum is. What was typed on the page stays.</summary>
        private async Task ShowChecksum()
        {
            PackagesFolder folder = packages;
            SavedPackage package = forBmc;
            BmcChecksum checksum;
            string problem;
            try
            {
                checksum = await Task.Run(() => new BmcBuilder(folder).FindChecksum(package.Type, package.Name));
                problem = await Task.Run(() => new BmcChecksums(BmcSettings.Read(folder)).GetScriptProblem());
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The checksum could not be looked up", error);
                return;
            }
            bool isKnown = checksum.State == ChecksumState.Current;
            Find<TextBlock>("BmcChecksum").Text = checksum.Text;
            SetVisible("CheckChecksumButton", !isKnown);
            if (isKnown)
            {
                SetVisible("MessageBar", false);
                return;
            }
            ShowPageMessage(problem.Length > 0 ? ResultState.Warning : ResultState.Info, "The rules can't be made yet",
                "Make rules asks for the checksum. Then publish the package in BMC and come back here. "
                    + problem);
        }

        /// <summary>Returns false when something has to be corrected first. The page then says what.</summary>
        private async Task<bool> SaveBmc()
        {
            return CheckBmcFolders("Bmc") && await SaveChoices(bmcForm, forBmc, bmcChoices, bmcDefaults)
                && await SaveBmcFolders("Bmc");
        }

        // ----- The folders for all packages. They are here and on the page Organization defaults -----

        private void ShowBmcFolders(string page, BmcSettings settings)
        {
            SetText(page + "InstallFolder", settings.InstallFolder);
            SetText(page + "ClosedFolder", settings.ClosedFolder);
            SetText(page + "ChecksumFolder", settings.ChecksumFolder);
            ShowFieldProblem(page + "InstallFolder", "");
            ShowFieldProblem(page + "ClosedFolder", "");
            ShowFieldProblem(page + "ChecksumFolder", "");
        }

        private string GetBmcFolder(string field) => GetText(field).Trim().TrimEnd('\\');

        private bool CheckBmcFolders(string page)
        {
            string install = page + "InstallFolder";
            string closed = page + "ClosedFolder";
            string checksum = page + "ChecksumFolder";
            bool isFine = ShowFieldProblem(install, BmcSettings.GetInstallFolderProblem(GetBmcFolder(install)));
            isFine &= ShowFieldProblem(closed,
                BmcSettings.GetClosedFolderProblem(GetBmcFolder(closed), GetBmcFolder(install)));
            isFine &= ShowFieldProblem(checksum, BmcSettings.GetChecksumFolderProblem(GetBmcFolder(checksum)));
            if (!isFine) { Find<TabControl>(page + "Tabs").SelectedItem = Find<TabItem>(page + "FoldersTab"); }
            return isFine;
        }

        private async Task<bool> SaveBmcFolders(string page)
        {
            string installFolder = GetBmcFolder(page + "InstallFolder");
            string closedFolder = GetBmcFolder(page + "ClosedFolder");
            string checksumFolder = GetBmcFolder(page + "ChecksumFolder");
            PackagesFolder folder = packages;
            try
            {
                await Task.Run(() =>
                {
                    BmcSettings settings = BmcSettings.Read(folder);
                    bool isSame = settings.InstallFolder == installFolder && settings.ClosedFolder == closedFolder
                        && settings.ChecksumFolder == checksumFolder;
                    if (!isSame) { settings.Save(installFolder, closedFolder, checksumFolder); }
                });
                return true;
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The folders were not saved", error);
                return false;
            }
        }

        private async Task<WizardResult> DoBmc()
        {
            if (!await SaveBmc()) { return null; }
            PackagesFolder folder = packages;
            try
            {
                BmcResult result = await RunInBackground("Making the rules for BMC", "Checking " + forBmc.Name, false,
                    stop => new BmcBuilder(folder).Build(forBmc.Type, forBmc.Name));
                builtFolder = result.Folder;
                SetVisible("OpenFolderButton", result.IsMade);
                return result.IsMade ? DescribeBmc(result) : DescribeWaiting(result);
            }
            catch (Exception error) when (IsExpected(error))
            {
                // Back to the answers, because most problems are solved there.
                ShowPage(BmcPage);
                ShowError("The rules were not made, but your answers are saved", error);
                return null;
            }
        }

        private WizardResult DescribeWaiting(BmcResult result)
        {
            return new WizardResult(result.Warnings.Count == 0 ? ResultState.Info : ResultState.Warning,
                "The checksum of " + forBmc.Name + " " + result.Version + " was asked for", string.Join(
                    Environment.NewLine, new[] { "No rules were made yet, because they need it." }
                        .Concat(result.Warnings)))
            {
                NextStep = "Publish " + forBmc.Name + ".cst in BMC, from the live package's folder. Come back when the "
                    + "script has found the checksum, and press Make rules again."
            };
        }

        private WizardResult DescribeBmc(BmcResult result)
        {
            var lines = new List<string>(result.Warnings) { "They are in " + result.Folder + "." };
            foreach (BmcRule rule in result.Rules)
            {
                lines.AddRange(new[] { "", rule.Name + ", success with " + string.Join(", ", rule.Codes) + ":",
                    rule.Command });
            }
            string links = result.Links.Count == 0 ? "" : " Then add on the rule's Dependencies tab: "
                + string.Join("; ", result.Links) + ".";
            string schedule = result.Schedule.Length == 0 ? "" : " In the rule's schedule: " + result.Schedule + ".";
            return new WizardResult(result.Warnings.Count == 0 ? ResultState.Success : ResultState.Warning,
                "The rules for " + forBmc.Name + " " + result.Version + " are ready",
                string.Join(Environment.NewLine, lines))
            {
                NextStep = "Import them in BMC. Tick \"update operational rule\" only, never \"update package\". "
                    + "The package's destination path there must be " + result.Target + "."
                    + links + schedule
            };
        }
    }
}
