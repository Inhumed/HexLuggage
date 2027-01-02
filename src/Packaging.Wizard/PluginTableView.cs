using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using Packaging.Files;
using Packaging.Plugins;

namespace Packaging.Wizard
{
    /// <summary>A line of a plugin's table. Public, because WPF reads it.</summary>
    public sealed class PluginTableLine
    {
        private readonly PluginTable table;

        internal PluginTableLine(PluginTable table, PluginTableRow row)
        {
            this.table = table;
            Row = row;
            Enum.TryParse(row.State, true, out ResultState state);
            State = state.ToString();
            IconShape = WizardTheme.GetIconShape(state);
            IconMark = WizardTheme.GetIconMark(state);
        }

        public PluginTableRow Row { get; }
        public string State { get; }
        public string IconShape { get; }
        public string IconMark { get; }
        /// <summary>The first column, which has the icon beside it.</summary>
        public string Status => Row[table.Columns[0].Key];

        /// <summary>What a screen reader says. The empty columns are left out.</summary>
        public string Spoken => State + ": " + string.Join(", ", table.Columns
            .Where(column => Row[column.Key].Length > 0)
            .Select((column, number) => number == 0 ? Row[column.Key] : column.Title + " " + Row[column.Key]));

        public override string ToString() => Spoken;
    }

    /// <summary>
    /// Draws the numbers and the table of a plugin's page. Searching, sorting and saving work without the plugin, which
    /// has ended by then.
    /// </summary>
    internal sealed class PluginTableView
    {
        private const double TileWidth = 180;

        private readonly FrameworkElement area;
        private readonly Panel numbers;
        private readonly ListView list;
        private readonly TextBox find;
        private readonly ComboBox sort;
        private readonly CheckBox isDown;
        private readonly Button showAll;
        private readonly TextBlock count;
        private readonly TextBlock detail;
        private readonly PluginChartView charts;
        private PluginTable table;
        // The tag of the number that was chosen on top. Empty for every row.
        private string tag = "";
        // What the chosen number or bar is called.
        private string tagName = "";
        private bool isFilling;

        /// <param name="find">Finds a control of the page by its name.</param>
        public PluginTableView(Func<string, FrameworkElement> find)
        {
            area = find("PluginTableArea");
            numbers = (Panel)find("PluginNumbers");
            list = (ListView)find("PluginTable");
            this.find = (TextBox)find("PluginFindBox");
            sort = (ComboBox)find("PluginSortCombo");
            isDown = (CheckBox)find("PluginSortDownCheck");
            showAll = (Button)find("PluginShowAllButton");
            count = (TextBlock)find("PluginCountText");
            detail = (TextBlock)find("PluginRowText");
            charts = new PluginChartView((Panel)find("PluginCharts"), Choose);
            this.find.TextChanged += delegate { Fill(); };
            sort.SelectionChanged += delegate { Fill(); };
            isDown.Checked += delegate { Fill(); };
            isDown.Unchecked += delegate { Fill(); };
            showAll.Click += delegate
            {
                tag = "";
                this.find.Text = "";
                Fill();
                list.Focus();
            };
            list.SelectionChanged += delegate { ShowDetail(); };
        }

        /// <summary>The rows on screen, in their order.</summary>
        public IReadOnlyList<PluginTableRow> Shown => list.Items.Cast<PluginTableLine>().Select(line => line.Row)
            .ToList();

        /// <param name="shown">The numbers on top.</param>
        /// <param name="drawn">The charts below them.</param>
        /// <param name="rows">The table. Null hides it.</param>
        public void Show(IReadOnlyList<PluginNumber> shown, IReadOnlyList<PluginChart> drawn, PluginTable rows)
        {
            charts.Show(drawn);
            table = rows;
            tag = "";
            numbers.Children.Clear();
            foreach (PluginNumber number in shown) { numbers.Children.Add(DrawNumber(number)); }
            numbers.Visibility = shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            area.Visibility = rows != null ? Visibility.Visible : Visibility.Collapsed;
            if (rows == null)
            {
                list.ItemsSource = null;
                return;
            }
            isFilling = true;
            find.Text = "";
            isDown.IsChecked = false;
            sort.ItemsSource = new[] { "As the plugin gave them" }.Concat(rows.Columns.Select(column => column.Title));
            sort.SelectedIndex = 0;
            isFilling = false;
            list.View = DrawColumns(rows);
            Fill();
        }

        /// <summary>Saves the rows on screen for Excel.</summary>
        public void Export(string file)
        {
            // Excel needs the mark at the start to read letters such as é.
            FileStore.WriteText(file, "\ufeff" + table.Export(Shown));
        }

        private void Fill()
        {
            if (isFilling || table == null) { return; }
            IReadOnlyList<PluginTableRow> rows = table.Find(tag, find.Text);
            bool isSorted = sort.SelectedIndex > 0;
            if (isSorted)
            {
                rows = PluginTable.Sort(rows, table.Columns[sort.SelectedIndex - 1], isDown.IsChecked == true);
            }
            isDown.IsEnabled = isSorted;
            PluginTableRow selected = (list.SelectedItem as PluginTableLine)?.Row;
            List<PluginTableLine> lines = rows.Select(row => new PluginTableLine(table, row)).ToList();
            list.ItemsSource = lines;
            list.SelectedItem = lines.FirstOrDefault(line => line.Row == selected);
            showAll.IsEnabled = rows.Count < table.Rows.Count;
            count.Text = rows.Count + " of " + table.Rows.Count + " shown"
                + (tag.Length == 0 ? "" : ", only for " + tagName);
            ShowDetail();
        }

        private void ShowDetail()
        {
            detail.Text = (list.SelectedItem as PluginTableLine)?.Row.Detail ?? "";
        }

        private FrameworkElement DrawNumber(PluginNumber number)
        {
            var text = new StackPanel { Width = TileWidth };
            DeliveryForm.AddText(text, "Hint", number.Title).Margin = new Thickness(0);
            text.Children.Add(new TextBlock
            {
                Text = number.Value, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
                // A word such as "Not known" is longer than a number.
                FontSize = number.Value.Length > 6 ? 18 : 28
            });
            DeliveryForm.AddText(text, "Hint", number.Text);
            if (number.Tag.Length == 0)
            {
                var frame = new Border
                {
                    Child = text, Padding = new Thickness(13, 9, 13, 9), Margin = new Thickness(0, 0, 8, 8)
                };
                AutomationProperties.SetName(frame, number.Title);
                return frame;
            }
            var button = new Button
            {
                Content = text, Tag = number.Tag, Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 8, 8), ToolTip = "Show only these"
            };
            AutomationProperties.SetName(button, number.Title + ": " + number.Value);
            AutomationProperties.SetHelpText(button, number.Text);
            button.Click += delegate { Choose(number.Tag, number.Title + ": " + number.Value); };
            return button;
        }

        private void Choose(string chosen, string name)
        {
            tag = chosen;
            tagName = name;
            find.Text = "";
            Fill();
        }

        private GridView DrawColumns(PluginTable rows)
        {
            const double narrow = 104;
            const double first = 220;
            const double normal = 225;
            var view = new GridView { AllowsColumnReorder = false };
            foreach (PluginColumn column in rows.Columns)
            {
                bool isFirst = view.Columns.Count == 0;
                view.Columns.Add(new GridViewColumn
                {
                    Header = column.Title,
                    Width = isFirst ? first : column.Kind == PluginColumn.Text ? normal : narrow,
                    CellTemplate = isFirst ? (DataTemplate)list.FindResource("StatusCell") : DrawCell(column)
                });
            }
            return view;
        }

        private static DataTemplate DrawCell(PluginColumn column)
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            // A key has only letters and digits, so it can't change what the path means.
            var content = new Binding("Row[" + column.Key + "]") { Mode = BindingMode.OneWay };
            text.SetBinding(TextBlock.TextProperty, content);
            text.SetResourceReference(FrameworkElement.StyleProperty, "CellText");
            return new DataTemplate { VisualTree = text };
        }
    }
}
