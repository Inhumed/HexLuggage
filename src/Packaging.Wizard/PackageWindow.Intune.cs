using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>The page with everything that Intune wants to know about a published package.</summary>
    internal sealed partial class PackageWindow
    {
        private const string IntunePage = "Intune";

        private DeliveryForm intuneForm;
        // The live version that the page is about.
        private SavedPackage forIntune;
        private DeliveryChoices intuneChoices;
        private DeliveryDefaults intuneDefaults;

        private void RegisterIntune()
        {
            intuneForm = new DeliveryForm(Find<TabControl>("IntuneTabs"), false, "Intune");
            Find<Button>("SaveIntuneButton").Click += async delegate
            {
                if (!await SaveIntune()) { return; }
                ShowHome();
                ShowPageMessage(ResultState.Success, "Answers for Intune saved", "They belong to " + forIntune.Name
                    + " and its next versions. No files were made.");
            };
        }

        private async Task ShowIntune()
        {
            SavedPackage selected = GetSelected();
            PackagesFolder folder = packages;
            IReadOnlyList<PackingTool> tools = null;
            try
            {
                await Task.Run(() =>
                {
                    // Read again, because somebody may have published another version.
                    forIntune = DeliveryFiles.FindLive(folder, selected.Type, selected.Name);
                    intuneChoices = DeliveryChoices.Read(folder, selected.Type, selected.Name);
                    intuneDefaults = DeliveryDefaults.Read(folder);
                    tools = PackingTool.List(folder);
                });
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError(selected.Name + " can't be prepared for Intune", error);
                return;
            }
            Find<TextBlock>("IntuneIntro").Text = "For " + forIntune.Name + " " + forIntune.Published.Id
                + ". Most of it comes from the package, and nothing here changes it. Your answers stay for the next "
                + "version.";
            var combo = Find<ComboBox>("PackingToolCombo");
            combo.ItemsSource = tools.Select(tool => tool.Name).ToList();
            combo.SelectedIndex = tools.Count == 0 ? -1 : 0;
            SetVisible("PackingToolPanel", tools.Count > 1);
            intuneForm.Show(forIntune.Use, new DeliveryAnswers(forIntune, intuneChoices, intuneDefaults));
            ShowAction(IntunePage, "Prepare for Intune", "_Make files");
            if (tools.Count == 0)
            {
                ShowPageMessage(ResultState.Warning, "Microsoft's packing tool is missing",
                    "You can fill this in and save it. To make the files, first get " + PackingTool.ProgramName
                        + " from " + PackingTool.Address + ", package it as a tool for packagers and publish it.");
            }
        }

        private Task<bool> SaveIntune() => SaveChoices(intuneForm, forIntune, intuneChoices, intuneDefaults);

        /// <summary>Returns false when something has to be corrected first. The page then says what.</summary>
        private async Task<bool> SaveChoices(DeliveryForm form, SavedPackage package, DeliveryChoices choices,
            DeliveryDefaults defaults)
        {
            if (!form.Read(new DeliveryAnswers(package, choices, defaults))) { return false; }
            PackagesFolder folder = packages;
            try
            {
                await Task.Run(() =>
                {
                    choices.Save(folder, package.Type, package.Name);
                    defaults.Save(folder);
                });
                return true;
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The answers were not saved", error);
                return false;
            }
        }

        private async Task<WizardResult> DoIntune()
        {
            if (!await SaveIntune()) { return null; }
            string tool = (string)Find<ComboBox>("PackingToolCombo").SelectedItem ?? "";
            PackagesFolder folder = packages;
            try
            {
                IntuneResult result = await RunInBackground("Making the files for Intune",
                    "Packing " + forIntune.Name + ". This can take a few minutes.", false,
                    stop => new IntuneBuilder(folder, wrapper).Build(forIntune.Type, forIntune.Name, tool));
                builtFolder = result.Folder;
                SetVisible("OpenFolderButton", true);
                return DescribeIntune(result);
            }
            catch (Exception error) when (IsExpected(error))
            {
                // Back to the answers, because most problems are solved there.
                ShowPage(IntunePage);
                ShowError("The files were not made, but your answers are saved", error);
                return null;
            }
        }

        private WizardResult DescribeIntune(IntuneResult result)
        {
            var lines = new List<string>(result.Warnings)
            {
                "They are in " + result.Folder + ".", "",
                "Install command:", result.InstallCommand, "", "Uninstall command:", result.UninstallCommand
            };
            return new WizardResult(result.Warnings.Count == 0 ? ResultState.Success : ResultState.Warning,
                "The files for " + forIntune.Name + " " + result.Version + " are ready",
                string.Join(Environment.NewLine, lines))
            {
                NextStep = "Add the app in Intune with the .intunewin file and the values in "
                    + IntuneBuilder.SettingsName + ". Compare both commands there before you save."
            };
        }
    }
}
