using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Packaging.Delivery;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>
    /// The tabs with every setting of a package for Intune, or the few that BMC rules use. They are made from the list
    /// in DeliveryField, so a new setting only has to be added there.
    /// </summary>
    internal sealed class DeliveryForm
    {
        private const double LongTextHeight = 64;
        private const string GroupsHint = "All users and All devices work too. Start with a test group.";

        private static readonly string[] shortPages = { "Dependencies", "Supersedence", "Scope tags", "Assignments" };

        private readonly TabControl tabs;
        // The tabs that the window already had. They come last.
        private readonly TabItem[] fixedTabs;
        private readonly bool isForBmc;
        private readonly string prefix;
        private readonly string lastTab;
        private readonly List<Entry> entries = new List<Entry>();

        public DeliveryForm(TabControl tabs, bool isForBmc, string prefix)
        {
            this.tabs = tabs;
            this.isForBmc = isForBmc;
            this.prefix = prefix;
            fixedTabs = tabs.Items.Cast<TabItem>().ToArray();
            lastTab = isForBmc ? "Other packages" : "Apps and groups";
        }

        /// <summary>Somebody ticked or cleared a box, or the page was made again.</summary>
        public event Action Ticked;

        /// <summary>One setting on the screen.</summary>
        private sealed class Entry
        {
            public DeliveryField Field;
            public TabItem Tab;
            public FrameworkElement Control;
            public TextBlock Error;
            public Func<string> Read;
            /// <summary>Finds what the field itself can't see in the text.</summary>
            public Func<string> GetProblem = () => "";
            /// <summary>True when it is the value for all packages, and not for this one.</summary>
            public bool IsForAll;
            public string Shown;
            public bool WasEntered;
        }

        /// <summary>Makes the tabs again for a package.</summary>
        public void Show(PackageUse use, DeliveryAnswers answers)
        {
            tabs.Items.Clear();
            entries.Clear();
            IEnumerable<DeliveryField> fields = DeliveryField.All.Where(field => field.IsFor(use)
                && field.IsForTarget(isForBmc));
            foreach (IGrouping<string, DeliveryField> page in fields.GroupBy(field =>
                shortPages.Contains(field.Page) ? lastTab : field.Page))
            {
                var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
                var tab = new TabItem
                {
                    Name = prefix + page.Key.Replace(" ", "") + "Tab", Header = page.Key, Content = panel
                };
                tabs.Items.Add(tab);
                foreach (DeliveryField field in page) { AddField(tab, panel, field, answers, false); }
            }
            if (!isForBmc) { AddSharedTab("All packages", answers); }
            foreach (TabItem tab in fixedTabs) { tabs.Items.Add(tab); }
            tabs.SelectedIndex = 0;
        }

        /// <summary>Says whether a question with yes or no is answered with yes now.</summary>
        public bool IsTicked(string key) => entries.Any(entry => entry.Field.Key == key && entry.Read() == "yes");

        /// <summary>Makes only the tab with the values for all packages, or none without them.</summary>
        public void ShowForAll(DeliveryDefaults defaults)
        {
            tabs.Items.Clear();
            entries.Clear();
            if (defaults != null) { AddSharedTab("Intune", DeliveryAnswers.ForAll(defaults)); }
            foreach (TabItem tab in fixedTabs) { tabs.Items.Add(tab); }
            tabs.SelectedIndex = 0;
        }

        /// <summary>
        /// Moves what was entered into the answers. With a problem it shows the first one, and changes nothing.
        /// </summary>
        public bool Read(DeliveryAnswers answers)
        {
            Entry wrong = null;
            foreach (Entry entry in entries)
            {
                string value = entry.Read().Trim();
                string problem = GetProblem(entry, value);
                ShowProblem(entry.Control, entry.Error, problem);
                if (problem.Length > 0) { wrong = wrong ?? entry; }
            }
            if (wrong != null)
            {
                tabs.SelectedItem = wrong.Tab;
                // The controls of a tab are only there after it was drawn.
                tabs.UpdateLayout();
                wrong.Control.Focus();
                return false;
            }
            // The ones for all packages come last. Until then, an entry can be compared with the old ones.
            foreach (Entry entry in entries.OrderBy(entry => entry.IsForAll)) { Keep(entry, answers); }
            return true;
        }

        private string GetProblem(Entry entry, string value)
        {
            if (entry.Field.IsMany && value.Length == 0) { return "Choose at least one."; }
            string problem = entry.GetProblem();
            if (problem.Length == 0) { problem = entry.Field.GetProblem(value); }
            return problem.Length > 0 || !entry.Field.IsGroups ? problem : IntuneAssignment.GetMismatch(value, key =>
                entries.First(other => other.Field.Key == key && !other.IsForAll).Read());
        }

        private static void Keep(Entry entry, DeliveryAnswers answers)
        {
            string value = entry.Read();
            if (entry.IsForAll)
            {
                answers.EnterForAll(entry.Field.Key, value);
                return;
            }
            // A default that nobody touched stays a default, also when it was just changed for all packages.
            answers.Enter(entry.Field.Key, value == entry.Shown && !entry.WasEntered ? "" : value);
        }

        /// <summary>The few settings that can have one value for all packages.</summary>
        private void AddSharedTab(string title, DeliveryAnswers answers)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var tab = new TabItem { Name = prefix + "SharedTab", Header = title, Content = panel };
            tabs.Items.Add(tab);
            AddText(panel, "Hint", "Every package uses these when it has no value of its own, and so does every "
                + "packager.");
            foreach (DeliveryField field in DeliveryDefaults.Fields) { AddField(tab, panel, field, answers, true); }
        }

        private void AddField(TabItem tab, Panel panel, DeliveryField field, DeliveryAnswers answers, bool isForAll)
        {
            string value = isForAll ? answers.GetDefault(field.Key) : answers[field.Key];
            var entry = new Entry
            {
                Field = field, Tab = tab, IsForAll = isForAll, WasEntered = answers.IsEntered(field.Key)
            };
            entries.Add(entry);
            string id = prefix + (isForAll ? "All" : "") + char.ToUpperInvariant(field.Key[0]) + field.Key.Substring(1);
            Thickness space = new Thickness(0, panel.Children.Count == 0 ? 0 : 16, 0, 4);
            if (field.IsYesNo)
            {
                var box = new CheckBox { Content = field.Title, IsChecked = value == "yes", Margin = space };
                Use(entry, box, () => box.IsChecked == true ? "yes" : "no");
                // Not Click: a screen reader changes the box without one.
                box.Checked += delegate { Ticked?.Invoke(); };
                box.Unchecked += delegate { Ticked?.Invoke(); };
                if (field.Key == "closedFolder")
                {
                    entry.GetProblem = () => box.IsChecked == true ? answers.GetUserStepProblem() : "";
                }
                panel.Children.Add(box);
            }
            else
            {
                Control control = field.IsMany || field.IsGroups ? null
                    : field.Allowed.Count > 0 ? MakeList(entry, value) : MakeText(entry, value);
                var label = new Label { Content = field.Title, Margin = space, Target = control };
                label.SetResourceReference(FrameworkElement.StyleProperty, "FieldLabel");
                panel.Children.Add(label);
                panel.Children.Add(field.IsFile ? AddBrowse(entry, id)
                    : field.IsGroups ? AddGroups(entry, value, id) : control ?? (UIElement)MakeTicks(entry, value, id));
            }
            if (!field.IsMany && !field.IsGroups)
            {
                entry.Control.Name = id + (entry.Control is TextBox ? "Box" : entry.Control is ComboBox ? "Combo"
                    : "Check");
                AutomationProperties.SetName(entry.Control, field.Title + (isForAll ? ", for all packages" : ""));
            }
            entry.Shown = entry.Read();

            entry.Error = AddText(panel, "FieldError", "");
            string source = isForAll ? "" : GetSource(entry, answers);
            string gap = field.Hint.Length == 0 || source.Length == 0 ? "" : field.Hint.EndsWith(".") ? " " : ". ";
            // The hint for groups is about how to write them on the command line.
            string hint = field.IsGroups ? GroupsHint : field.Hint + gap + source;
            if (hint.Length > 0) { AddText(panel, "Hint", hint); }
        }

        /// <summary>Says where a value comes from, when that isn't the package.</summary>
        private static string GetSource(Entry entry, DeliveryAnswers answers)
        {
            string key = entry.Field.Key;
            string other = answers.GetDefault(key);
            if (!entry.WasEntered) { return answers.IsForAll(key) ? "Set for all packages." : ""; }
            if (!(entry.Control is TextBox) || other.Length == 0) { return ""; }
            return (answers.IsForAll(key) ? "All packages use: " : "The package says: ") + other
                + ". Empty this to use it.";
        }

        private static void Use(Entry entry, FrameworkElement control, Func<string> read)
        {
            entry.Control = control;
            entry.Read = read;
        }

        private static Control MakeText(Entry entry, string value)
        {
            var box = new TextBox { Text = value };
            if (entry.Field.IsLong)
            {
                box.AcceptsReturn = true;
                box.TextWrapping = TextWrapping.Wrap;
                box.VerticalContentAlignment = VerticalAlignment.Top;
                box.MinHeight = LongTextHeight;
                box.MaxHeight = 2 * LongTextHeight;
                box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            }
            Use(entry, box, () => box.Text);
            return box;
        }

        /// <summary>Puts a button to pick a file beside the text box.</summary>
        private static Panel AddBrowse(Entry entry, string id)
        {
            var box = (TextBox)entry.Control;
            var button = new Button { Name = id + "Button", Content = "Browse..." };
            AutomationProperties.SetName(button, "Browse for " + entry.Field.Title);
            button.Click += delegate { Browse.ForFile(box, entry.Field.Title, entry.Field.Extensions); };
            DockPanel.SetDock(button, Dock.Right);
            var row = new DockPanel();
            row.Children.Add(button);
            row.Children.Add(box);
            ReadingOrder.Set(row);
            return row;
        }

        private static Control MakeList(Entry entry, string value)
        {
            DeliveryField field = entry.Field;
            int chosen = field.Allowed.ToList().IndexOf(value);
            var list = new ComboBox { ItemsSource = field.AllowedTitles, SelectedIndex = chosen };
            Use(entry, list, () => field.Allowed[list.SelectedIndex]);
            return list;
        }

        private static Panel AddGroups(Entry entry, string value, string id)
        {
            var list = new AssignmentList(entry.Field, value, id);
            Use(entry, list.AddButton, list.Read);
            entry.GetProblem = list.GetProblem;
            return list.View;
        }

        /// <summary>A row of check boxes, for a setting that takes several values.</summary>
        private static Panel MakeTicks(Entry entry, string value, string id)
        {
            string[] chosen = value.Split(';').Select(part => part.Trim()).ToArray();
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            AutomationProperties.SetName(row, entry.Field.Title);
            var boxes = new List<KeyValuePair<string, CheckBox>>();
            for (int index = 0; index < entry.Field.Allowed.Count; index++)
            {
                string name = entry.Field.Allowed[index];
                var box = new CheckBox
                {
                    Name = id + name, Content = entry.Field.AllowedTitles[index], Margin = new Thickness(0, 0, 24, 0),
                    IsChecked = chosen.Contains(name, StringComparer.OrdinalIgnoreCase)
                };
                row.Children.Add(box);
                boxes.Add(new KeyValuePair<string, CheckBox>(name, box));
            }
            Use(entry, boxes[0].Value, () => string.Join(";", boxes.Where(box => box.Value.IsChecked == true)
                .Select(box => box.Key)));
            return row;
        }

        internal static TextBlock AddText(Panel panel, string style, string text)
        {
            var block = new TextBlock { Text = text };
            block.SetResourceReference(FrameworkElement.StyleProperty, style);
            panel.Children.Add(block);
            return block;
        }

        /// <summary>The same look as WizardWindow.ShowFieldProblem.</summary>
        internal static void ShowProblem(FrameworkElement control, TextBlock error, string problem)
        {
            string text = problem.Length == 0 ? "" : "Error: " + problem;
            error.Text = text;
            error.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            AutomationProperties.SetHelpText(control, text);
            if (!(control is TextBox box)) { return; }
            box.SetResourceReference(Control.BorderBrushProperty,
                text.Length == 0 ? "ControlBorderBrush" : "ErrorBrush");
            box.Tag = text.Length == 0 ? null : "Problem";
        }
    }
}
