using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Input;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>A line in the list of packages. Public, because WPF reads it.</summary>
    public sealed class PackageRow
    {
        internal PackageRow(CatalogEntry entry)
        {
            Entry = entry;
            string made = Package.MadeAt.ToString("g", CultureInfo.CurrentCulture);
            Made = Package.Published == null ? made : made + " by " + Package.Published.PublishedBy;
            Files = string.Join(", ", new[] { entry.HasIntuneFiles ? "Intune" : "", entry.HasBmcRules ? "BMC" : "" }
                .Where(name => name.Length > 0));
        }

        internal CatalogEntry Entry { get; }
        internal SavedPackage Package => Entry.Package;
        /// <summary>The same for the live version before and after a publish, so the row stays selected.</summary>
        internal string Key => string.Join("|", Package.Type, Name, Entry.Status == CatalogEntry.Past
            ? Package.Published.Id : Package.Published == null ? "" : "live");

        public string Name => Package.Name;
        /// <summary>A published version also shows which build it is.</summary>
        public string Version => Package.Published?.Id ?? Package.AppVersion;
        public string Type => Package.Type;
        public string Status => Package.Problem.Length > 0 ? "Can't be opened" : Entry.Status;
        public string Made { get; }
        public string Files { get; }

        /// <summary>The kind of icon. The word beside it says more, so nothing rests on the color.</summary>
        public string State => GetState().ToString();
        public string IconShape => WizardTheme.GetIconShape(GetState());
        public string IconMark => WizardTheme.GetIconMark(GetState());

        /// <summary>What a screen reader says.</summary>
        public string Spoken => string.Join(", ", new[] { Name, Package.AppName + " " + Package.AppVersion, Type, Status,
            Made, Files.Length > 0 ? "Files for " + Files : "" }.Concat(Entry.Attention).Where(text => text.Length > 0));

        public override string ToString() => Spoken;

        private ResultState GetState()
        {
            return Package.Problem.Length > 0 ? ResultState.Error
                : Entry.Attention.Count > 0 ? ResultState.Warning
                : Status == "Validated" || Status == "Deployed" ? ResultState.Success : ResultState.Info;
        }
    }

    /// <summary>The main page: every package, what it still needs, and a search.</summary>
    internal sealed partial class PackageWindow
    {
        private const string ListPage = "List";
        private const string Everything = "Everything";
        private const string OnlyAttention = "Needs attention";
        private const string OnlyLive = "Live, any status";
        private const string AnyType = "Every type";

        private static readonly string[] StatusChoices =
        {
            CatalogEntry.NotPublished, "Published", "Validated", "Deployed", "Legacy"
        };
        private static readonly string[] TypeChoices = new[] { AnyType }.Concat(PackagesFolder.Types).ToArray();

        private static readonly Dictionary<string, Func<IEnumerable<PackageRow>, IEnumerable<PackageRow>>> SortOrders =
            new Dictionary<string, Func<IEnumerable<PackageRow>, IEnumerable<PackageRow>>>
            {
                ["Newest first"] = rows => rows,
                ["Name"] = rows => rows.OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase),
                ["Type"] = rows => rows.OrderBy(row => row.Type),
                ["Status"] = rows => rows.OrderBy(row => row.Status)
            };

        private IReadOnlyList<PackageRow> allRows;
        private string sortOrder = "Newest first";
        private bool showsPast;

        private void RegisterList()
        {
            Find<ComboBox>("ShowCombo").ItemsSource = new[] { Everything, OnlyAttention, OnlyLive }
                .Concat(StatusChoices);
            Find<ComboBox>("ShowTypeCombo").ItemsSource = TypeChoices;
            foreach (string name in new[] { "ShowCombo", "ShowTypeCombo" })
            {
                Find<ComboBox>(name).SelectedIndex = 0;
                Find<ComboBox>(name).SelectionChanged += delegate { FilterList(); };
            }
            ShowSelected(null);
            Find<TextBox>("FindBox").TextChanged += delegate { FilterList(); };
            var list = Find<ListView>("SavedList");
            list.SelectionChanged += delegate { ShowVersions(OnlyRow?.Package); };
            list.MouseDoubleClick += delegate { OpenSelected(); };
            list.KeyDown += (sender, e) =>
            {
                if (e.Key != Key.Return) { return; }
                e.Handled = true;
                OpenSelected();
            };
        }

        protected override void EnterHome()
        {
            ResetEntries();
            Refresh();
        }

        private bool IsList => CurrentPage == ListPage;

        private void Refresh()
        {
            if (Home == ChecklistPage) { FillChecklist(); }
            else { FillSaved(); }
        }

        /// <summary>Reads everything again, Intake too.</summary>
        private void ReadAgain()
        {
            ForgetIntake();
            Refresh();
        }

        private void ShowList()
        {
            if (!IsList) { UseHome(ListPage); }
        }

        /// <summary>The version that was chosen under the list, or else the selected line.</summary>
        private SavedPackage GetSelected()
        {
            return (Find<ComboBox>("VersionCombo").SelectedItem as VersionRow)?.Package
                ?? OnlyRow?.Package;
        }

        /// <summary>The selected line, or null when there is none or more than one.</summary>
        private PackageRow OnlyRow
        {
            get
            {
                var list = Find<ListView>("SavedList");
                return list.SelectedItems.Count == 1 ? (PackageRow)list.SelectedItem : null;
            }
        }

        /// <summary>Every selected package. One that can't be opened is in it too.</summary>
        private IReadOnlyList<SavedPackage> SelectedPackages =>
            Find<ListView>("SavedList").SelectedItems.Cast<PackageRow>().Select(row => row.Package).ToList();

        private async void FillSaved()
        {
            if (packages == null)
            {
                SetOptionalText("EmptyText", "Choose your Packages folder in Settings first.");
                return;
            }
            PackagesFolder folder = packages;
            bool withPast = showsPast;
            DeploymentSystems shown = systems;
            if (allRows == null) { SetOptionalText("EmptyText", "Loading"); }
            try
            {
                List<PackageRow> rows = await Task.Run(() =>
                    Catalog.List(folder, withPast, shown).Select(entry => new PackageRow(entry)).ToList());
                // Another folder may have been chosen in the meantime.
                if (packages != folder || showsPast != withPast || systems != shown) { return; }
                allRows = rows;
                FilterList();
            }
            catch (Exception error) when (IsExpected(error))
            {
                if (IsHome) { ShowError("Your packages could not be listed", error); }
                if (allRows == null) { SetOptionalText("EmptyText", "The list could not be loaded."); }
            }
        }

        /// <summary>Shows the lines that fit the search, in the chosen order. What is selected stays so.</summary>
        private void FilterList()
        {
            if (allRows == null) { return; }
            var list = Find<ListView>("SavedList");
            var selected = new HashSet<string>(list.SelectedItems.Cast<PackageRow>().Select(row => row.Key));
            CatalogFilter filter = ReadFilter();
            bool onlyLive = (string)Find<ComboBox>("ShowCombo").SelectedItem == OnlyLive;
            List<PackageRow> rows = SortOrders[sortOrder](allRows.Where(row => filter.Matches(row.Entry)
                && (!onlyLive || row.Package.Published?.IsLive == true))).ToList();
            list.ItemsSource = rows;
            foreach (PackageRow row in rows.Where(row => selected.Contains(row.Key))) { list.SelectedItems.Add(row); }
            FocusSelected(list);
            int waiting = allRows.Count(row => row.Entry.Attention.Count > 0);
            string shown = rows.Count == allRows.Count ? rows.Count + (rows.Count == 1 ? " line" : " lines")
                : rows.Count + " of " + allRows.Count + " lines";
            SetOptionalText("CountText", shown + (waiting == 0 ? ""
                : ", " + waiting + (waiting == 1 ? " needs" : " need") + " attention"));
            SetOptionalText("EmptyText", rows.Count > 0 ? "" : allRows.Count == 0
                ? "There are no packages yet. New package makes the first one."
                : "Nothing fits. Change the search, or choose " + Everything + ".");
        }

        /// <summary>Puts the focus on the selected line, so the arrow keys go on from there.</summary>
        private static void FocusSelected(ListView list)
        {
            if (list.SelectedItem == null || !list.IsKeyboardFocusWithin) { return; }
            list.ScrollIntoView(list.SelectedItem);
            list.UpdateLayout();
            (list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as ListViewItem)?.Focus();
        }

        private CatalogFilter ReadFilter()
        {
            var show = (string)Find<ComboBox>("ShowCombo").SelectedItem;
            var type = (string)Find<ComboBox>("ShowTypeCombo").SelectedItem;
            return new CatalogFilter
            {
                Text = GetText("Find"), Type = type == AnyType ? "" : type, OnlyAttention = show == OnlyAttention,
                Status = StatusChoices.Contains(show) ? show : ""
            };
        }

        private void SortBy(string order)
        {
            ShowList();
            sortOrder = order;
            FilterList();
        }

        private void TogglePast()
        {
            ShowList();
            showsPast = !showsPast;
            FillSaved();
        }

        /// <summary>Selects a package from the list of recent ones, also when a search hides it.</summary>
        private void SelectPackage(string typeAndName)
        {
            ShowList();
            SetText("Find", "");
            Find<ComboBox>("ShowCombo").SelectedIndex = 0;
            Find<ComboBox>("ShowTypeCombo").SelectedIndex = 0;
            var list = Find<ListView>("SavedList");
            PackageRow row = list.Items.Cast<PackageRow>().FirstOrDefault(item => item.Type + "\\" + item.Name
                == typeAndName);
            if (row == null)
            {
                ShowPageMessage(ResultState.Info, "This package is not here any more", typeAndName);
                return;
            }
            list.SelectedItem = row;
            list.Focus();
            FocusSelected(list);
        }

        private void ShowNew()
        {
            ShowStep("Source");
            FillExisting();
            FillTemplates();
        }

        /// <summary>Opens the selected package on the steps, to change it and build it again.</summary>
        private async void OpenSelected()
        {
            SavedPackage saved = Selected;
            if (saved == null) { return; }
            if (saved.Problem.Length > 0)
            {
                ShowPageMessage(ResultState.Error, saved.Name + " can't be opened", saved.Problem);
                return;
            }
            if (await Open(saved, ListPage)) { ShowStep("Found"); }
        }

        /// <summary>Reads a package and its installer. When that doesn't work, it shows why.</summary>
        /// <param name="saved">The package.</param>
        /// <param name="askedBy">The list, or the first step.</param>
        private async Task<bool> Open(SavedPackage saved, string askedBy)
        {
            try
            {
                saved = await Task.Run(() => Reserve(saved));
            }
            catch (Exception error) when (IsExpected(error))
            {
                if (askedBy != ListPage) { return ShowFieldProblem(askedBy, error.Message); }
                ShowHome();
                ShowError(saved.Name + " can't be opened", error);
                return false;
            }
            SetUse(saved.Use);
            string path = saved.SourcePath;
            string main = saved.Use != PackageUse.Wrapper || path.EndsWith(saved.MainFile, StringComparison.Ordinal)
                ? "" : saved.MainFile;
            IReadOnlyList<string> changes = Array.Empty<string>();
            if (!await Read(askedBy, path, main, saved.Use, () => changes = saved.FindChangedFiles()))
            {
                return false;
            }
            sourceKey = path + "|" + saved.MadeAt.Ticks;
            KeepOpened(saved, changes);
            settings.AddRecent(saved.Type, saved.Name);
            FillFound();
            return true;
        }

        /// <summary>Says under the list what the selected package needs, and what it is for.</summary>
        private void ShowSelected(CatalogEntry entry)
        {
            if (entry == null)
            {
                int count = Find<ListView>("SavedList").SelectedItems.Count;
                Find<TextBlock>("SelectedText").Text = count > 1
                    ? count + " lines are selected. The Package menu can publish them, build them again or change their "
                    + "status, when that fits all of them."
                    : "Select a package to see more about it. The Package menu and the right mouse button have "
                    + "everything you can do with it. Hold Ctrl or Shift to select more than one.";
                return;
            }
            var lines = new List<string> { entry.Package.Name + ": " + (entry.Package.AppName + " "
                + entry.Package.AppVersion).Trim() + "." };
            lines.AddRange(entry.Attention);
            if (entry.Needs.Count > 0) { lines.Add("Needs first: " + string.Join(", ", entry.Needs) + "."); }
            if (entry.Package.Details.Note.Length > 0) { lines.Add("Notes: " + entry.Package.Details.Note); }
            Find<TextBlock>("SelectedText").Text = string.Join(Environment.NewLine, lines);
        }
    }
}
