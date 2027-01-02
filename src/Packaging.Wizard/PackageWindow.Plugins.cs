using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Packaging.Delivery;
using Packaging.Packages;
using Packaging.Plugins;

namespace Packaging.Wizard
{
    /// <summary>
    /// What approved plugins add: items in two menus, pages, and their settings. A plugin runs beside this window and
    /// only says what to show, so it can't break it.
    /// </summary>
    internal sealed partial class PackageWindow
    {
        private const string PluginsPage = "Plugins";
        private const string PluginPage = "Plugin";

        // Null when the wizard was started without plugins.
        private readonly PluginStore pluginStore;
        private PluginForm pluginForm;
        private PluginTableView pluginTable;
        // Checked when the window opens and by Manage plugins. Each one is checked again before it runs.
        private IReadOnlyList<Plugin> plugins = new Plugin[0];
        private readonly Dictionary<string, IReadOnlyList<MenuEntry>> pluginEntries =
            new Dictionary<string, IReadOnlyList<MenuEntry>>();
        // What the button on the plugin's page does.
        private Func<Task<WizardResult>> pluginWork;

        private void RegisterPlugins()
        {
            pluginForm = new PluginForm(Find<StackPanel>("PluginFields"));
            pluginTable = new PluginTableView(Find<FrameworkElement>);
            Find<Button>("PluginExportButton").Click += delegate { ExportPluginTable(); };
            FillPluginMenus(new HashSet<string>());
        }

        // ----- The menus -----

        /// <summary>The items of one menu. They stay the same until the list of plugins changes.</summary>
        private IReadOnlyList<MenuEntry> ListPluginEntries(string menu) => pluginEntries[menu];

        private void FillPluginMenus(ICollection<string> off)
        {
            MenuEntry manage = MenuEntry.Do("ManagePlugins", "_Manage plugins", () => Start(ShowPlugins),
                () => HasPackages);
            MenuEntry[] own = CreatePluginEntries(PluginAction.PluginsMenu, off);
            pluginEntries[PluginAction.PluginsMenu] = own.Length == 0 ? new[] { manage }
                : own.Concat(new[] { MenuEntry.Line(), manage }).ToArray();
            MenuEntry[] forPackage = CreatePluginEntries(PluginAction.PackageMenu, off);
            // Windows never opens an empty submenu again, also when a plugin comes later.
            pluginEntries[PluginAction.PackageMenu] = forPackage.Length > 0 ? forPackage : new[]
            {
                MenuEntry.Do("NoPlugins", "No plugin adds anything here", () => { }, () => false)
            };
        }

        private MenuEntry[] CreatePluginEntries(string menu, ICollection<string> off)
        {
            return plugins.Where(plugin => plugin.Problem.Length == 0 && !off.Contains(plugin.Id))
                .SelectMany(plugin => plugin.Manifest.Actions.Where(action => action.Menus.Contains(menu))
                    .Select(action => MenuEntry.Do("Plugin" + menu + plugin.Id.Replace(".", "") + action.Id,
                        // Without letters, because two plugins could want the same one.
                        action.Title.Replace("_", "__"), () => Start(() => StartPlugin(plugin.Id, action.Id)),
                        () => HasPackages && CanStart(action))))
                .ToArray();
        }

        private bool CanStart(PluginAction action)
        {
            if (!action.TakesSelection) { return true; }
            IReadOnlyList<SavedPackage> selected = GetPluginSelection();
            return action.Fits(selected.Count) && selected.All(package => package.Problem.Length == 0);
        }

        /// <summary>
        /// The version that was chosen under the list, or every selected line. On the checklist, the live version of
        /// each ticked package, or its build when none is live.
        /// </summary>
        private IReadOnlyList<SavedPackage> GetPluginSelection()
        {
            if (IsChecklist)
            {
                return checklist.Where(row => row.IsTicked).Select(row => row.Summary.Current).ToList();
            }
            SavedPackage one = Selected;
            return one == null ? SelectedPackages : new[] { one };
        }

        internal async Task LoadPlugins()
        {
            if (pluginStore == null) { return; }
            // Each file of each plugin is read, to see that nothing changed.
            plugins = await Task.Run(() => pluginStore.List());
            foreach (Plugin plugin in plugins.Where(plugin => plugin.Problem.Length > 0))
            {
                Log.Write("Warning", "Plugin " + plugin.Id + ": " + plugin.Problem);
            }
            FillPluginMenus(plugins.Select(plugin => plugin.Id).Where(id => !IsPluginOn(id)).ToList());
        }

        /// <summary>The menus come first. When this fails, Manage plugins shows why.</summary>
        private async Task LoadPluginsQuietly()
        {
            try { await LoadPlugins(); }
            catch (Exception error) when (IsExpected(error))
            {
                Log.Write("Warning", "The plugins could not be listed. " + error.Message);
            }
        }

        /// <summary>Large copies that a plugin made, and that nobody put in Intake.</summary>
        private async Task DeleteOldPrepared()
        {
            try
            {
                foreach (string problem in await Task.Run(() => settings.Prepared.DeleteOld()))
                {
                    Log.Write("Warning", problem);
                }
            }
            catch (Exception error) when (IsExpected(error))
            {
                Log.Write("Warning", "Old prepared copies could not be listed. " + error.Message);
            }
        }

        private bool IsPluginOn(string id)
        {
            // The settings page is the place that reports a damaged file.
            try { return PluginSettings.IsOn(settings, id); }
            catch (PackageException) { return true; }
        }

        // ----- Manage plugins -----

        internal async Task ShowPlugins()
        {
            PackagesFolder folder = packages;
            try
            {
                Dictionary<string, string[]> described = await Task.Run(() => DescribeSystems(folder));
                await LoadPlugins();
                FillSystemList(described);
                Find<TextBlock>("PluginsIntro").Text = pluginStore == null
                    ? "This window was opened without plugins."
                    : plugins.Count == 0 ? "No plugin was approved on this PC. An administrator does that with the "
                        + "command packager plugin."
                    : "An administrator of this PC approved these. A tick shows a plugin in your own menus.";
                FillPluginList();
                ShowAction(PluginsPage, "Plugins and deployment systems", "");
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The plugins could not be listed", error);
            }
        }

        private void FillPluginList()
        {
            var list = Find<StackPanel>("PluginList");
            list.Children.Clear();
            foreach (Plugin plugin in plugins) { list.Children.Add(DrawPlugin(plugin)); }
        }

        private UIElement DrawPlugin(Plugin plugin)
        {
            var text = new StackPanel();
            bool canUse = plugin.Problem.Length == 0;
            text.Children.Add(new TextBlock
            {
                Text = plugin.Name + (canUse ? " " + plugin.Manifest.Version : ""), FontWeight = FontWeights.SemiBold
            });
            if (canUse)
            {
                PluginManifest manifest = plugin.Manifest;
                DeliveryForm.AddText(text, "Hint", manifest.Description);
                DeliveryForm.AddText(text, "Hint", "From " + manifest.Maker + ". Approved by " + plugin.ApprovedBy
                    + " on " + plugin.ApprovedAt.ToString("d", CultureInfo.CurrentCulture) + ". "
                    + (manifest.ConnectsTo.Count == 0 ? "It says that it connects to nothing."
                        : "It says that it connects to " + string.Join(", ", manifest.ConnectsTo) + "."));
                string data = manifest.GetDataText();
                if (data.Length > 0) { DeliveryForm.AddText(text, "Hint", data); }
            }
            else { DeliveryForm.AddText(text, "FieldError", plugin.Problem).Visibility = Visibility.Visible; }

            var use = new CheckBox { Content = text, IsChecked = canUse && IsPluginOn(plugin.Id), IsEnabled = canUse };
            AutomationProperties.SetName(use, plugin.Name);
            RoutedEventHandler change = delegate { TurnPluginOn(plugin, use.IsChecked == true); };
            use.Checked += change;
            use.Unchecked += change;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
            if (canUse && plugin.Manifest.Settings.Count > 0)
            {
                var button = new Button { Content = "Settings...", VerticalAlignment = VerticalAlignment.Top };
                AutomationProperties.SetName(button, "Settings of " + plugin.Name);
                button.Click += delegate { ShowPluginSettings(plugin); };
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
            }
            row.Children.Add(use);
            ReadingOrder.Set(row);
            return row;
        }

        private void TurnPluginOn(Plugin plugin, bool isOn)
        {
            PluginSettings.TurnOn(settings, plugin.Id, isOn);
            Log.Write("Info", plugin.Id + (isOn ? " turned on" : " turned off"));
            FillPluginMenus(plugins.Select(entry => entry.Id).Where(id => !IsPluginOn(id)).ToList());
        }

        private void ShowPluginSettings(Plugin plugin)
        {
            var saved = new PluginSettings(packages, settings);
            try
            {
                pluginForm.Show(plugin.Manifest.Settings, saved.Read(plugin));
                ShowPluginPage(plugin, "Settings of " + plugin.Name, "", new Row[0], "_Save");
                pluginWork = () => Task.FromResult(SavePluginSettings(plugin, saved));
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The plugin's settings could not be read", error);
            }
        }

        private WizardResult SavePluginSettings(Plugin plugin, PluginSettings saved)
        {
            IReadOnlyDictionary<string, string> entered = pluginForm.Read();
            Dictionary<string, string> problems = plugin.Manifest.Settings
                .Select(field => new KeyValuePair<string, string>(field.Key, field.GetProblem(entered[field.Key])))
                .Where(pair => pair.Value.Length > 0).ToDictionary(pair => pair.Key, pair => pair.Value);
            pluginForm.ShowProblems(problems);
            if (problems.Count > 0) { return null; }
            try
            {
                saved.Save(plugin, entered);
                ShowHome();
                ShowPageMessage(ResultState.Success, "Settings saved", plugin.Name + " uses them the next time.");
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The plugin's settings could not be saved", error);
            }
            return null;
        }

        // ----- One action of a plugin -----

        private void ShowPluginPage(Plugin plugin, string title, string intro, IReadOnlyList<Row> rows, string button,
            PluginAnswer page = null)
        {
            SetOptionalText("PluginIntro", intro);
            Find<ItemsControl>("PluginRows").ItemsSource = rows;
            pluginTable.Show(page?.Numbers ?? new PluginNumber[0], page?.Charts ?? new PluginChart[0],
                page?.Table);
            Find<TextBlock>("PluginMaker").Text = "This page is from the plugin " + plugin.Name + " "
                + plugin.Manifest.Version + ", made by " + plugin.Manifest.Maker + ".";
            ShowAction(PluginPage, title, button);
        }

        internal async Task StartPlugin(string id, string actionId)
        {
            PackagesFolder folder = packages;
            IReadOnlyList<SavedPackage> selected = GetPluginSelection();
            Plugin plugin = null;
            PluginRun run = null;
            try
            {
                run = await RunInBackground("Starting the plugin", "Checking that it is the approved one", true, stop =>
                {
                    plugin = pluginStore.Open(id);
                    PluginAction action = plugin.Manifest.FindAction(actionId);
                    return new PluginRun(folder, settings, plugin, action,
                        PluginRun.ListChosen(folder, action, selected, DeploymentSystems.Read(settings)),
                        pluginStore.Guard, Log.Write);
                });
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowHome();
                ShowError("The plugin can't be used", error);
                return;
            }
            Log.Write("Info", "Plugin " + plugin.Id + " " + plugin.Manifest.Version + ", " + actionId + " started");
            WizardResult result = await ContinuePlugin(plugin, run, new Dictionary<string, string>());
            if (result != null) { ShowResult(result); }
        }

        /// <summary>Lets the plugin go on, and shows what it answers.</summary>
        /// <returns>The result, or null when a page is on screen.</returns>
        private async Task<WizardResult> ContinuePlugin(Plugin plugin, PluginRun run,
            IReadOnlyDictionary<string, string> answers)
        {
            PluginAnswer answer;
            try
            {
                answer = await RunInBackground(plugin.Name, "Working", true, stop => run.Continue(answers,
                    ShowProgressLater, stop));
            }
            catch (OperationCanceledException)
            {
                ShowHome();
                ShowPageMessage(ResultState.Info, "You stopped it", plugin.Name + " was ended. What it already did "
                    + "stays." + run.LeftWindow);
                return null;
            }
            catch (Exception error) when (IsExpected(error))
            {
                if (run.Page == null) { ShowHome(); }
                else { ShowPluginAnswer(plugin, run, answers); }
                ShowError("The plugin did not finish", error);
                return null;
            }
            if (answer.Kind == PluginAnswerKind.Done && answer.IntakeName.Length > 0 && answer.Result != "error")
            {
                ShowForIntake(answer);
                return null;
            }
            if (answer.Kind == PluginAnswerKind.Done && answer.NewPackage.Length > 0 && answer.Result != "error")
            {
                await ShowForNewPackage(answer);
                return null;
            }
            if (answer.Kind == PluginAnswerKind.Done) { return ReadResult(plugin, answer); }
            ShowPluginAnswer(plugin, run,
                answer.Kind == PluginAnswerKind.Page ? new Dictionary<string, string>() : answers);
            if (answer.Kind == PluginAnswerKind.Problems)
            {
                pluginForm.ShowProblems(answer.Problems);
                if (answer.Text.Length > 0)
                {
                    ShowPageMessage(ResultState.Error, "Something has to change", answer.Text);
                }
            }
            return null;
        }

        private void ExportPluginTable()
        {
            string file = Browse.ForNewTable(Find<TextBlock>("PageTitleText").Text);
            if (file == null) { return; }
            try
            {
                pluginTable.Export(file);
                ShowPageMessage(ResultState.Success, "Saved", "The rows on screen are in " + file);
            }
            catch (Exception error) when (IsExpected(error)) { ShowError("The table could not be saved", error); }
        }

        private void ShowPluginAnswer(Plugin plugin, PluginRun run, IReadOnlyDictionary<string, string> entered)
        {
            PluginAnswer page = run.Page;
            pluginForm.Show(page.Fields, entered);
            ShowPluginPage(plugin, page.Title, page.Text,
                page.Rows.Select(row => new Row(row.Key, row.Value)).ToList(),
                page.IsLast ? "" : page.Button.Length == 0 ? "_Continue" : page.Button, page);
            pluginWork = async () =>
            {
                IReadOnlyDictionary<string, string> answers = pluginForm.Read();
                IReadOnlyDictionary<string, string> problems = run.FindProblems(answers);
                pluginForm.ShowProblems(problems);
                return problems.Count > 0 ? null : await ContinuePlugin(plugin, run, answers);
            };
        }

        /// <summary>The plugin only suggests. The person sees the folder and its name, and then the wizard copies.</summary>
        internal void ShowForIntake(PluginAnswer answer)
        {
            ShowAddToIntake();
            SetText("IntakeName", answer.IntakeName);
            SetText("Intake", answer.Folder);
            ShowPageMessage(answer.Result == "warning" ? ResultState.Warning : ResultState.Success, answer.Title,
                answer.Text);
        }

        /// <summary>The plugin only read the choices. The person picks the installer and looks at every step.</summary>
        internal async Task ShowForNewPackage(PluginAnswer answer)
        {
            try
            {
                SavedPackage imported = await Task.Run(() => SavedPackage.Import(answer.NewPackage));
                Log.Write("Info", "Choices for " + imported.Name + " read from " + answer.NewPackage);
                ShowUpdate(imported);
                ShowPageMessage(answer.Result == "warning" ? ResultState.Warning : ResultState.Success, answer.Title,
                    answer.Text);
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowHome();
                ShowError("The choices that the plugin made can't be used", error);
            }
        }

        private WizardResult ReadResult(Plugin plugin, PluginAnswer answer)
        {
            // An old folder must not open with this result.
            builtFolder = answer.Folder.Length > 0 && Files.FileStore.FolderExists(answer.Folder) ? answer.Folder : "";
            SetVisible("OpenFolderButton", builtFolder.Length > 0);
            Enum.TryParse(answer.Result, true, out ResultState state);
            return new WizardResult(state, answer.Title, answer.Text)
            {
                NextStep = answer.Next,
                ExitCode = state == ResultState.Error ? 2 : state == ResultState.Warning ? 1 : 0
            };
        }
    }
}
