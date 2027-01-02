using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;
using Packaging.Files;
using Packaging.Packages;
using Packaging.Plugins;

namespace Packaging.Wizard
{
    /// <summary>The menu bar, the right-click menu, and the buttons above the list that do the same.</summary>
    internal sealed partial class PackageWindow
    {
        private readonly Dictionary<string, MenuEntry> entries = new Dictionary<string, MenuEntry>();

        private MenuEntry[] packageMenu;

        /// <summary>The menus from left to right.</summary>
        internal IReadOnlyList<MenuEntry> Menus { get; private set; }

        private bool HasPackages => IsHome && packages != null;
        private SavedPackage Selected => IsList ? GetSelected() : null;
        private bool HasSelected => Selected != null && Selected.Problem.Length == 0;
        private bool HasLive => HasSelected && Selected.Published?.IsLive == true;
        /// <summary>True when more than one line is selected, and all of them fit.</summary>
        private bool Several(Func<SavedPackage, bool> fits)
        {
            return IsList && packages != null && SelectedPackages.Count > 1
                && SelectedPackages.All(package => package.Problem.Length == 0 && fits(package));
        }
        private bool CanDeliver => HasLive && Selected.Use != PackageUse.Tool;
        private bool CanHelp => !IsBusy;
        private bool CanSettings => IsHome || IsStep;

        private void RegisterMenus()
        {
            packageMenu = CreatePackageMenu();
            Menus = new[]
            {
                MenuEntry.Menu("File", "_File", CreateFileMenu()), MenuEntry.Menu("Edit", "_Edit", CreateEditMenu()),
                MenuEntry.Menu("View", "_View", CreateViewMenu()), MenuEntry.Menu("Package", "_Package", packageMenu),
                MenuEntry.Menu("Tools", "_Tools", CreateToolsMenu()),
                MenuEntry.Menu("Settings", "_Settings", CreateSettingsMenu()),
                MenuEntry.Menu("Plugins", "P_lugins", () => ListPluginEntries(PluginAction.PluginsMenu)),
                MenuEntry.Menu("Help", "_Help", CreateHelpMenu())
            };
            foreach (MenuEntry entry in Menus.SelectMany(ListAll))
            {
                entry.Register(this);
                if (!entry.IsLine) { entries.Add(entry.Id, entry); }
            }
            var bar = Find<Menu>("MainMenu");
            foreach (MenuEntry menu in Menus) { bar.Items.Add(menu.CreateControl(this)); }
            Find<ListView>("SavedList").ContextMenu = new ContextMenu();
            foreach (string pair in new[] { "New New", "OpenSaved Edit", "Update Update", "Publish Publish",
                "MakeLive RollBack", "Intune Intune", "Bmc Bmc", "Checklist Checklist" })
            {
                string[] names = pair.Split(' ');
                entries[names[1] == "Edit" ? "EditPackage" : names[1]].Attach(Find<Button>(names[0] + "Button"));
            }
            ShowSystems();
        }

        private static IEnumerable<MenuEntry> ListAll(MenuEntry entry)
        {
            return new[] { entry }.Concat(entry.Children == null ? new MenuEntry[0]
                : entry.Children().SelectMany(ListAll));
        }

        /// <summary>
        /// Away from the list, the letters belong to the fields and buttons of the page. F10 still opens the menus.
        /// </summary>
        private void ShowMenuLetters()
        {
            var bar = Find<Menu>("MainMenu");
            for (int number = 0; number < Menus.Count; number++)
            {
                string label = Menus[number].Label;
                ((MenuItem)bar.Items[number]).Header = IsHome ? label : label.Replace("_", "");
            }
        }

        protected override void AfterPageShown()
        {
            ShowMenuLetters();
            CommandManager.InvalidateRequerySuggested();
        }

        private MenuEntry[] CreateFileMenu()
        {
            return new[]
            {
                MenuEntry.Do("New", "_New package...", ShowNew, () => HasPackages, Key.N),
                MenuEntry.Do("Open", "_Open package", OpenSelected, () => HasSelected, Key.O),
                MenuEntry.Do("Save", "_Save", SavePage, () => FindSaveButton() != null, Key.S),
                MenuEntry.Line(),
                MenuEntry.Do("Import", "_Import choices...", () => Start(Import), () => HasPackages),
                MenuEntry.Do("Export", "_Export choices...", () => Start(Export), () => HasSelected),
                MenuEntry.Line(),
                MenuEntry.Do("AddToIntake", "_Add to Intake...", ShowAddToIntake, () => HasPackages),
                MenuEntry.Do("OpenPackages", "Open _Packages folder", () => OpenFolder(packages.Path),
                    () => packages != null),
                MenuEntry.Line(),
                MenuEntry.Menu("Recent", "_Recent packages", ListRecent),
                MenuEntry.Line(),
                MenuEntry.Do("Exit", "E_xit", Close)
            };
        }

        private MenuEntry[] CreateEditMenu()
        {
            return new[]
            {
                MenuEntry.Windows("_Undo", ApplicationCommands.Undo),
                MenuEntry.Windows("_Redo", ApplicationCommands.Redo),
                MenuEntry.Line(),
                MenuEntry.Windows("Cu_t", ApplicationCommands.Cut),
                MenuEntry.Windows("_Copy", ApplicationCommands.Copy),
                MenuEntry.Windows("_Paste", ApplicationCommands.Paste),
                MenuEntry.Windows("Select _all", ApplicationCommands.SelectAll),
                MenuEntry.Line(),
                MenuEntry.Do("Find", "_Find package",
                    () => Find<TextBox>(IsChecklist ? "TickFindBox" : "FindBox").Focus(),
                    () => HasPackages, Key.F)
            };
        }

        private MenuEntry[] CreateViewMenu()
        {
            return new[]
            {
                Choose(MenuEntry.Do("Checklist", "Chec_klist", ShowChecklist, () => HasPackages), () => IsChecklist),
                Choose(MenuEntry.Do("PackageList", "_List", ShowList, () => HasPackages), () => IsList),
                MenuEntry.Line(),
                MenuEntry.Do("Intake", "Open _Intake folder", () => OpenFolder(packages.Intake),
                    () => packages != null),
                CreateChoice("Generated", "_Generated", "ShowCombo", CatalogEntry.NotPublished),
                CreateChoice("Built", "_Built", "ShowCombo", OnlyLive),
                CreateChoice("Attention", "_Needs attention", "ShowCombo", OnlyAttention),
                CreateChoice("Everything", "_Everything", "ShowCombo", Everything),
                MenuEntry.Line(),
                MenuEntry.Menu("FilterType", "Filter by _type", CreateChoices("ShowTypeCombo", TypeChoices)),
                MenuEntry.Menu("FilterStatus", "Filter by _status", CreateChoices("ShowCombo", StatusChoices)),
                MenuEntry.Menu("SortBy", "S_ort by", SortOrders.Keys.Select((name, number) =>
                    Choose(MenuEntry.Do("Sort" + number, name == "Name" ? "N_ame" : "_" + name,
                        () => SortBy(name), () => HasPackages),
                        () => sortOrder == name)).ToArray()),
                Choose(MenuEntry.Do("ShowPast", "Show _past versions", TogglePast, () => HasPackages),
                    () => showsPast),
                MenuEntry.Line(),
                MenuEntry.Do("Refresh", "_Refresh", ReadAgain, () => HasPackages, Key.F5)
            };
        }

        private MenuEntry[] CreatePackageMenu()
        {
            return new[]
            {
                MenuEntry.Do("EditPackage", "_Edit", OpenSelected, () => HasSelected),
                MenuEntry.Do("Update", "_Update with a new installer...", () => ShowUpdate(Selected),
                    () => HasSelected),
                MenuEntry.Do("Rebuild", "Re_build...", () => Start(ShowRebuild),
                    () => HasSelected && Selected.Use == PackageUse.Wrapper
                        || Several(package => package.Use == PackageUse.Wrapper)),
                MenuEntry.Line(),
                MenuEntry.Do("Test", "_Test...", ShowTest, () => HasSelected && Selected.Use == PackageUse.Wrapper),
                MenuEntry.Do("Publish", "_Publish...", () => Start(ShowPublish),
                    () => HasSelected && Selected.Published == null || Several(package => package.Published == null)),
                MenuEntry.Do("Intune", "Files for _Intune...", () => Start(ShowIntune), () => CanDeliver)
                    .ShowWhen(() => systems.UsesIntune),
                MenuEntry.Do("Bmc", "Rules for B_MC...", () => Start(ShowBmc), () => CanDeliver)
                    .ShowWhen(() => systems.UsesBmc),
                MenuEntry.Line(),
                MenuEntry.Do("Status", "Change _status...", ShowStatus,
                    () => HasLive || Several(package => package.Published?.IsLive == true)),
                MenuEntry.Do("RollBack", "_Roll back to this version...", () => Start(ShowPublish),
                    () => HasSelected && Selected.Published?.IsLive == false),
                MenuEntry.Line(),
                MenuEntry.Do("Details", "_Notes...", () => Start(ShowDetails),
                    () => Described?.Problem.Length == 0),
                MenuEntry.Do("SaveTemplate", "S_ave as template...", () => Start(ShowSaveTemplate),
                    () => HasSelected && Selected.Use == PackageUse.Wrapper),
                MenuEntry.Do("OpenPackage", "Open _folder", () => OpenFolder(Selected.GetFolder(packages)),
                    () => Selected != null),
                MenuEntry.Do("CopyCommands", "_Copy commands", CopyCommands,
                    () => HasSelected && Selected.Use == PackageUse.Wrapper),
                MenuEntry.Line(),
                MenuEntry.Menu("PackagePlugins", "Plu_gins", () => ListPluginEntries(PluginAction.PackageMenu))
            };
        }

        private MenuEntry[] CreateToolsMenu()
        {
            return new[]
            {
                MenuEntry.Do("Inspect", "_Inspect an installer...", () => Start(() => Inspect(false)),
                    () => HasPackages),
                MenuEntry.Do("Arguments", "Find _arguments...", () => Start(() => Inspect(true)), () => HasPackages),
                MenuEntry.Do("AskHelp", "Ask an installer for its _help...", ShowAskHelp, () => HasPackages),
                MenuEntry.Line(),
                MenuEntry.Do("Several", "Find _newer installers in Intake...", () => Start(ShowSeveral),
                    () => HasPackages),
                MenuEntry.Do("Search", "_Find newer installers in a folder...", ShowSearch, () => HasPackages),
                MenuEntry.Do("PutBack", "_Put older installers back...", () => Start(ShowPutBack), () => HasPackages),
                MenuEntry.Do("Damage", "_Check packages for damage", () => Start(ShowDamage), () => HasPackages),
                MenuEntry.Do("RebuildSeveral", "_Rebuild several...",
                    () => Start(() => ShowRebuildSeveral(new SavedPackage[0])), () => HasPackages),
                MenuEntry.Line(),
                MenuEntry.Do("Templates", "_Templates...", () => Start(ShowTemplates), () => HasPackages),
                MenuEntry.Do("SecretFiles", "_Secret files...", ShowHidden, () => HasPackages),
                MenuEntry.Line(),
                MenuEntry.Do("Activity", "Activity _log", () => Start(ShowActivity), () => HasPackages)
            };
        }

        private MenuEntry[] CreateSettingsMenu()
        {
            string[] themes = { "System", "Light", "Dark" };
            return new[]
            {
                MenuEntry.Do("PackagesFolder", "_Packages folder...", ShowSettings, () => CanSettings),
                MenuEntry.Do("OrganizationDefaults", "_Organization defaults...", () => Start(ShowDefaults),
                    () => HasPackages).ShowWhen(() => systems.HasAny),
                MenuEntry.Do("DeploymentSystems", "_Deployment systems...", () => Start(ShowPlugins),
                    () => HasPackages),
                MenuEntry.Do("BuildTools", "_Build tools...", () => ShowSettings("SevenZipCheck"), () => CanSettings),
                MenuEntry.Menu("Theme", "_Theme", themes.Select(name =>
                    Choose(MenuEntry.Do("Menu" + name, "_" + name,
                        () => Find<RadioButton>("Theme" + name).IsChecked = true,
                        () => Find<RadioButton>("Theme" + name).IsEnabled),
                        () => IsChecked("Theme" + name))).ToArray())
            };
        }

        private MenuEntry[] CreateHelpMenu()
        {
            return new[]
            {
                MenuEntry.Do("HelpPages", "_Help", ShowPageHelp, () => CanHelp && CurrentPage != HelpPage, Key.F1),
                MenuEntry.Do("ExitCodes", "_Exit codes", () => ShowHelp(HelpLibrary.ExitCodes), () => CanHelp),
                MenuEntry.Do("Messages", "_Messages and fixes", () => ShowHelp(HelpLibrary.Messages), () => CanHelp),
                MenuEntry.Do("Glossary", "_Glossary", () => ShowHelp(HelpLibrary.Glossary), () => CanHelp),
                MenuEntry.Do("LogFolder", "Open _log folder", () => OpenFolder(Path.GetDirectoryName(Log.FilePath))),
                MenuEntry.Line(),
                MenuEntry.Do("About", "_About", ShowAbout, () => IsHome)
            };
        }

        // ----- Items with a tick -----

        private static MenuEntry Choose(MenuEntry entry, Func<bool> isChosen)
        {
            entry.IsChosen = isChosen;
            return entry;
        }

        /// <summary>An item that chooses the same as a list on the page, so both always agree.</summary>
        private MenuEntry CreateChoice(string id, string label, string list, string value)
        {
            var combo = Find<ComboBox>(list);
            return Choose(MenuEntry.Do(id, label, () =>
                {
                    ShowList();
                    combo.SelectedItem = value;
                }, () => HasPackages), () => IsList && (string)combo.SelectedItem == value);
        }

        private MenuEntry[] CreateChoices(string list, IEnumerable<string> values)
        {
            // Without letters, because several of them start with the same one. The arrow keys choose.
            return values.Select((value, number) =>
                CreateChoice(list.Replace("Combo", "") + number, value, list, value)).ToArray();
        }

        private IReadOnlyList<MenuEntry> ListRecent()
        {
            IReadOnlyList<string> recent;
            // The settings page is the place that reports a damaged file.
            try { recent = settings.GetRecent(); }
            catch (PackageException) { recent = new string[0]; }
            return recent.Select((name, number) => MenuEntry.Do("Recent" + number, name.Replace("_", "__"),
                () => SelectPackage(name), () => HasPackages)).ToList();
        }

        // ----- Small items -----

        /// <summary>Starts something that takes a while. An error goes to the window's own handler.</summary>
        private static async void Start(Func<System.Threading.Tasks.Task> work) => await work();

        private void OpenFolder(string folder)
        {
            if (FileStore.FolderExists(folder))
            {
                Process.Start("explorer.exe", Quote(folder));
                return;
            }
            ShowPageMessage(ResultState.Error, "The folder is not there any more", folder);
        }

        /// <summary>The button that saves the page that is open, or null.</summary>
        private Button FindSaveButton()
        {
            return CurrentPage == IntunePage ? Find<Button>("SaveIntuneButton")
                : CurrentPage == BmcPage ? Find<Button>("SaveBmcButton")
                : CurrentPage == DetailsPage || CurrentPage == DefaultsPage || CurrentPage == SaveTemplatePage
                    || CurrentPage == "Settings"
                    ? Find<Button>("NextButton") : null;
        }

        private void SavePage()
        {
            FindSaveButton().RaiseEvent(new System.Windows.RoutedEventArgs(
                System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }

        private void ShowAbout()
        {
            ShowPageMessage(ResultState.Info, "Packager " + ToolInfo.Version,
                "Turns installers into packages for " + systems.Names + ". Your packages are in "
                    + (packages == null ? "no folder yet" : packages.Path) + ".");
        }
    }
}
