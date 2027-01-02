using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>Templates: the box on the first step, and the pages that save one and choose the usual one.</summary>
    internal sealed partial class PackageWindow
    {
        private const string SaveTemplatePage = "SaveTemplate";
        private const string TemplatesPage = "Templates";

        // What a new package starts with. Null until the first step is done.
        private PackageTemplate template;
        // The list on the first step is read in the background.
        private Task templatesRead = Task.CompletedTask;
        private PackageTemplate unsaved;
        private string usualTemplate = "";

        private void RegisterTemplates()
        {
            Find<TextBox>("TemplateNameBox").TextChanged += delegate { ShowReplaceTemplate(); };
            Find<ComboBox>("TemplatesCombo").SelectionChanged += delegate { ShowTemplate(); };
            Find<Button>("OpenTemplatesButton").Click += delegate
            {
                OpenFolder(FileStore.Combine(packages.Path, PackageTemplate.FolderName));
            };
        }

        // ----- On the steps -----

        /// <summary>An existing package has its own choices, and without the wrapper there are none.</summary>
        private void ShowTemplateBox()
        {
            SetVisible("TemplatePanel", Existing == null && ChosenUse == PackageUse.Wrapper);
        }

        private void FillTemplates() => templatesRead = ReadTemplates("Template");

        /// <summary>Lists the templates in a box, and selects the one that new packages start with.</summary>
        private async Task ReadTemplates(string on)
        {
            PackagesFolder folder = packages;
            if (folder == null) { return; }
            var box = Find<ComboBox>(on + "Combo");
            box.ItemsSource = null;
            var problems = new List<string>();
            IReadOnlyList<PackageTemplate> all = new PackageTemplate[0];
            try
            {
                all = await Task.Run(() =>
                {
                    usualTemplate = PackageTemplate.GetUsual(folder);
                    return PackageTemplate.List(folder, problems);
                });
            }
            catch (Exception error) when (IsExpected(error))
            {
                problems.Add("The templates could not be listed: " + error.Message);
            }
            if (packages != folder) { return; }
            box.ItemsSource = all;
            PackageTemplate usual = all.FirstOrDefault(entry => IsSameName(entry.Name, usualTemplate));
            if (usual == null && all.Count > 0)
            {
                problems.Add("New packages should start with the template " + usualTemplate + ", but it isn't there.");
            }
            box.SelectedItem = usual ?? all.FirstOrDefault(entry => entry.Name == PackageTemplate.StandardName);
            SetHint(on, string.Join("\n", problems.DefaultIfEmpty(
                "Saved choices that fill in the next steps. You can still change all of them.")));
        }

        private static bool IsSameName(string one, string other)
        {
            return one.Equals(other, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Takes the chosen template for a new package. Steps 3 and 4 are then filled in again.</summary>
        private async Task UseTemplate()
        {
            await templatesRead;
            var chosen = (PackageTemplate)Find<ComboBox>("TemplateCombo").SelectedItem;
            if (ChosenUse != PackageUse.Wrapper || chosen == template) { return; }
            template = chosen;
            var filled = new PackageOptions();
            chosen?.ApplyTo(filled, true, null, key => key == "type");
            Find<ComboBox>("TypeCombo").SelectedItem = filled.Type;
        }

        /// <summary>Fills in steps 3 and 4 of a new package.</summary>
        private void ShowTemplateChoices()
        {
            if (opened != null) { return; }
            var filled = new PackageOptions
            {
                Start = new StartConditions { WaitMinutes = UsualWait }, Updater = UpdaterChoice.Suggest(updaterRule)
            };
            template?.ApplyTo(filled, PackageEntries.RunsMsi(source), updaterRule, key => true);
            ShowStart(filled.Start);
            ShowUpdater(filled.Updater);
            ShowSharedChoices(filled);
        }

        /// <summary>The package remembers the template's name, and its answers until it is published.</summary>
        private void KeepTemplate()
        {
            if (opened != null) { options.KeepTemplate(openedOptions); }
            else { template?.ApplyTo(options, true, null, key => false); }
        }

        // ----- Save as template -----

        private async Task ShowSaveTemplate()
        {
            SavedPackage package = Selected;
            PackagesFolder folder = packages;
            try
            {
                unsaved = await Task.Run(() => PackageTemplate.From(folder, package));
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError(package.Name + " can't be a template", error);
                return;
            }
            await ReadTemplates("Templates");
            SetText("TemplateName", "");
            ShowFieldProblem("TemplateName", "");
            Find<CheckBox>("UsualTemplateCheck").IsChecked = false;
            Find<ItemsControl>("TemplateLineList").ItemsSource = unsaved.Lines.Where(IsLineShown).Select(line =>
                new TickRow(line.Key, line.Title + ": " + line.Value, true)).ToList();
            Find<TextBlock>("SaveTemplateIntro").Text = "These choices of " + package.Name + " fit other apps too. "
                + "Untick what you don't want in the template. Names, versions, files and the detection are never in it.";
            SetVisible("TemplateScriptsText", unsaved.Lines.Any(line => line.Key == "scripts"));
            ShowAction(SaveTemplatePage, "Save as template", "_Save");
            Find<TextBox>("TemplateNameBox").Focus();
        }

        private void ShowReplaceTemplate()
        {
            string name = GetText("TemplateName");
            bool exists = Find<ComboBox>("TemplatesCombo").Items.Cast<PackageTemplate>()
                .Any(entry => entry.IsSaved && IsSameName(entry.Name, name));
            SetVisible("ReplaceTemplateCheck", exists);
            Find<CheckBox>("ReplaceTemplateCheck").IsChecked = false;
        }

        /// <returns>Always null, because the first page says that it was saved.</returns>
        private async Task<WizardResult> SaveTemplate()
        {
            string name = GetText("TemplateName");
            if (!ShowFieldProblem("TemplateName", PackageTemplate.GetNameProblem(name))) { return null; }
            bool replaces = IsChecked("ReplaceTemplateCheck");
            bool isUsual = IsChecked("UsualTemplateCheck");
            string[] without = Find<ItemsControl>("TemplateLineList").Items.Cast<TickRow>()
                .Where(row => !row.IsChosen).Select(row => row.Key).ToArray();
            PackagesFolder folder = packages;
            try
            {
                await Task.Run(() =>
                {
                    unsaved.Without(without).Save(folder, name, replaces);
                    if (isUsual) { PackageTemplate.SetUsual(folder, name); }
                });
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The template was not saved", error);
                return null;
            }
            ShowHome();
            ShowPageMessage(ResultState.Success, "Template saved", isUsual
                ? "New packages start with " + name + " from now on."
                : "Choose " + name + " on the first step of a new package.");
            return null;
        }

        // ----- All templates -----

        private async Task ShowTemplates()
        {
            await ReadTemplates("Templates");
            // The folder is there once somebody has saved one.
            Find<Button>("OpenTemplatesButton").IsEnabled = Find<ComboBox>("TemplatesCombo").Items
                .Cast<PackageTemplate>().Any(entry => entry.IsSaved);
            ShowAction(TemplatesPage, "Templates", "_Use for new packages");
        }

        private void ShowTemplate()
        {
            var chosen = (PackageTemplate)Find<ComboBox>("TemplatesCombo").SelectedItem;
            Find<ItemsControl>("TemplatesList").ItemsSource = chosen?.Lines.Where(IsLineShown).Select(line =>
                new Row(line.Title, line.Value)).ToList();
            SetOptionalText("TemplatesUsualText", chosen == null || !IsSameName(chosen.Name, usualTemplate) ? ""
                : "New packages start with this one.");
        }

        /// <returns>Always null, because the first page says that it was saved.</returns>
        private async Task<WizardResult> SaveUsualTemplate()
        {
            var chosen = (PackageTemplate)Find<ComboBox>("TemplatesCombo").SelectedItem;
            if (chosen == null) { return null; }
            PackagesFolder folder = packages;
            try
            {
                await Task.Run(() => PackageTemplate.SetUsual(folder, chosen.Name));
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The choice was not saved", error);
                return null;
            }
            ShowHome();
            ShowPageMessage(ResultState.Success, "Saved", "New packages start with " + chosen.Name + " from now on.");
            return null;
        }
    }
}
