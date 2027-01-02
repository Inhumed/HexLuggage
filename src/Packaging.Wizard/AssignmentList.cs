using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Packaging.Delivery;

namespace Packaging.Wizard
{
    /// <summary>
    /// The groups of one kind of assignment, each with the settings that Intune keeps for a group. A group shows its
    /// settings only when somebody asks for them, because most groups need none.
    /// </summary>
    internal sealed class AssignmentList
    {
        private const string Include = "Gets it";
        private const string Exclude = "Is left out";

        private readonly string id;
        private readonly string title;
        private readonly bool isAvailable;
        private readonly StackPanel rows = new StackPanel();
        private readonly List<Row> groups = new List<Row>();
        private int made;

        /// <param name="field">The kind of assignment.</param>
        /// <param name="value">The groups as they were saved.</param>
        /// <param name="id">What the names of the controls start with.</param>
        public AssignmentList(DeliveryField field, string value, string id)
        {
            this.id = id;
            title = field.Title;
            isAvailable = field.Key == "assignAvailable";
            AddButton = new Button
            {
                Name = id + "AddButton", Content = "Add a group", HorizontalAlignment = HorizontalAlignment.Left
            };
            AutomationProperties.SetName(AddButton, "Add a group: " + title);
            AddButton.Click += delegate { Add(null).Name.Focus(); };
            View = new StackPanel();
            View.Children.Add(rows);
            View.Children.Add(AddButton);
            foreach (IntuneAssignment one in IntuneAssignment.Read(value)) { Add(one); }
        }

        public StackPanel View { get; }
        public Button AddButton { get; }

        /// <summary>The groups and their settings, as they are saved. A row without a name doesn't count.</summary>
        public string Read()
        {
            return string.Join(";", groups.Where(group => group.Name.Text.Trim().Length > 0 || group.HasSettings())
                .Select(group => group.Read()));
        }

        /// <summary>Finds what can't be saved at all, because it would be read as something else.</summary>
        public string GetProblem()
        {
            foreach (Row group in groups)
            {
                string name = group.Name.Text.Trim();
                if (name.Length == 0 && group.HasSettings()) { return "Enter the name of the group, or remove it."; }
                if (group.NeedsFilter() && group.Filter.Text.Trim().Length == 0)
                {
                    return "Enter the name of the filter for " + name + ".";
                }
                if (name.IndexOfAny(new[] { ';', '=' }) >= 0 || group.Filter.Text.Contains(";"))
                {
                    return "The name of a group can't have ; or = here, and the name of a filter no ;.";
                }
            }
            return "";
        }

        /// <summary>The controls of one group.</summary>
        private sealed class Row
        {
            public readonly Dictionary<string, Func<string>> Settings = new Dictionary<string, Func<string>>();
            public TextBox Name;
            public ComboBox Mode;
            public TextBox Filter;
            public Func<bool> NeedsFilter;

            public bool IsExcluded => (string)Mode.SelectedItem == Exclude;

            public bool HasSettings() => Settings.Values.Any(read => read().Trim().Length > 0);

            public string Read()
            {
                return IsExcluded ? Name.Text.Trim() + "=" + IntuneAssignment.Exclude
                    : IntuneAssignment.Write(Name.Text, Settings.Select(setting =>
                        new KeyValuePair<string, string>(setting.Key, setting.Value())));
            }
        }

        private Row Add(IntuneAssignment saved)
        {
            string start = id + ++made;
            var row = new Row
            {
                Name = new TextBox { Name = start + "NameBox", Text = saved?.Group ?? "" },
                Mode = MakeList(start + "ModeCombo", "What happens to this group", saved?.IsExcluded == true ? 1 : 0,
                    Include, Exclude)
            };
            AutomationProperties.SetName(row.Name, "Name of the group: " + title);
            var settings = new StackPanel { Name = start + "Settings", Margin = new Thickness(24, 0, 0, 0) };
            AddSettings(row, settings, saved, start);
            settings.Visibility = Visibility.Collapsed;
            var more = new Button { Name = start + "SettingsButton", Margin = new Thickness(8, 0, 0, 0) };
            var remove = new Button
            {
                Name = start + "RemoveButton", Content = "Remove", Margin = new Thickness(8, 0, 0, 0)
            };
            var whole = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var line = new DockPanel();
            foreach (FrameworkElement control in new FrameworkElement[] { remove, more, row.Mode })
            {
                DockPanel.SetDock(control, Dock.Right);
                line.Children.Add(control);
            }
            row.Mode.Margin = new Thickness(8, 0, 0, 0);
            row.Mode.MinWidth = 120;
            line.Children.Add(row.Name);
            ReadingOrder.Set(line);
            whole.Children.Add(line);
            TextBlock summary = DeliveryForm.AddText(whole, "Hint", "");
            whole.Children.Add(settings);
            rows.Children.Add(whole);
            groups.Add(row);

            Action refresh = () =>
            {
                string name = row.Name.Text.Trim().Length > 0 ? row.Name.Text.Trim() : "the new group";
                AutomationProperties.SetName(more, "Settings for " + name);
                AutomationProperties.SetName(remove, "Remove " + name);
                // Intune has no settings for a group that is left out.
                more.IsEnabled = !row.IsExcluded;
                if (row.IsExcluded) { settings.Visibility = Visibility.Collapsed; }
                more.Content = settings.Visibility == Visibility.Visible ? "Hide settings" : "Settings";
                int count = row.IsExcluded ? 0 : row.Settings.Values.Count(read => read().Trim().Length > 0);
                summary.Text = count == 0 ? "" : count == 1 ? "1 setting" : count + " settings";
                summary.Visibility = count == 0 || settings.Visibility == Visibility.Visible ? Visibility.Collapsed
                    : Visibility.Visible;
            };
            more.Click += delegate
            {
                settings.Visibility = settings.Visibility == Visibility.Visible ? Visibility.Collapsed
                    : Visibility.Visible;
                refresh();
            };
            remove.Click += delegate
            {
                rows.Children.Remove(whole);
                groups.Remove(row);
                AddButton.Focus();
            };
            row.Name.TextChanged += delegate { refresh(); };
            row.Mode.SelectionChanged += delegate { refresh(); };
            refresh();
            return row;
        }

        /// <summary>The same settings as Intune's own page for a group. What nobody touches stays out.</summary>
        private void AddSettings(Row row, Panel panel, IntuneAssignment saved, string start)
        {
            Func<string, string> get = key => saved?[key] ?? "";
            string only = get("only");
            string except = get("except");
            int chosen = only.Length > 0 ? 1 : except.Length > 0 ? 2 : 0;
            ComboBox way = AddChoice(panel, start + "FilterCombo", "Filter", chosen,
                "No filter", "Only PCs that the filter finds", "All but the PCs that the filter finds");
            row.Filter = AddBox(panel, start + "FilterBox", "Name of the filter", only + except,
                "The filter must exist in Intune.");
            ShowWith(way, row.Filter, () => way.SelectedIndex > 0);
            row.NeedsFilter = () => way.SelectedIndex > 0 && !row.IsExcluded;
            row.Settings["only"] = () => way.SelectedIndex == 1 ? row.Filter.Text : "";
            row.Settings["except"] = () => way.SelectedIndex == 2 ? row.Filter.Text : "";

            AddSettingChoice(row, panel, "notify", start + "NotifyCombo", "Messages on the PC", get("notify"),
                "all=Show all", "restarts=Only about restarts", "none=Show none");
            AddSettingChoice(row, panel, "priority", start + "PriorityCombo", "Download", get("priority"),
                "background=In the background", "foreground=In the foreground, which is faster");

            TextBox begin = AddBox(panel, start + "StartBox", isAvailable ? "Offered from" : "Downloaded from",
                get("start"), "Such as 2027-01-31 18:00. Empty means as soon as possible.");
            row.Settings["start"] = () => begin.Text;
            if (!isAvailable)
            {
                TextBox end = AddBox(panel, start + "DeadlineBox", "Deadline", get("deadline"),
                    "From then on the PC does it. Empty means as soon as possible.");
                row.Settings["deadline"] = () => end.Text;
            }
            AddSettingChoice(row, panel, "time", start + "TimeCombo", "These times are", get("time"),
                "pc=The PC's own time", "utc=UTC");
            AddRestart(row, panel, saved, start);
            if (!isAvailable) { return; }
            CheckBox update = AddCheck(panel, start + "UpdateCheck",
                "Update the older app by itself for people who chose it", get("update") == "yes");
            row.Settings["update"] = () => update.IsChecked == true ? "yes" : "";
        }

        private static void AddRestart(Row row, Panel panel, IntuneAssignment saved, string start)
        {
            CheckBox warn = AddCheck(panel, start + "GraceCheck", "Give people time before a restart",
                saved?.Grace != null);
            int minutes = saved?.Grace ?? IntuneAssignment.UsualGrace;
            TextBox grace = AddBox(panel, start + "GraceBox", "Minutes before the restart", minutes.ToString(),
                "At most 20160, which is two weeks.");
            TextBox countdown = AddBox(panel, start + "CountdownBox", "Minutes that a countdown shows before it",
                GetUsual(saved?.Countdown, IntuneAssignment.UsualCountdown, minutes), "");
            TextBox snooze = AddBox(panel, start + "SnoozeBox", "Minutes that people can put the message off",
                GetUsual(saved?.Snooze, IntuneAssignment.UsualSnooze, minutes), "0 means that they can't.");
            Follow(grace, countdown, IntuneAssignment.UsualCountdown);
            Follow(grace, snooze, IntuneAssignment.UsualSnooze);
            foreach (TextBox box in new[] { grace, countdown, snooze })
            {
                ShowWith(warn, box, () => warn.IsChecked == true);
            }
            // An empty box would quietly get the usual value, so it is saved as a mistake to correct.
            row.Settings["grace"] = () => warn.IsChecked == true ? GetEntered(grace) : "";
            row.Settings["countdown"] = () => warn.IsChecked == true ? GetEntered(countdown) : "";
            row.Settings["snooze"] = () => warn.IsChecked == true ? GetEntered(snooze) : "";
        }

        /// <summary>What was saved, or the usual minutes, but not more than the time before the restart.</summary>
        private static string GetUsual(int? saved, int usual, int grace)
        {
            return (saved ?? Math.Min(usual, grace)).ToString();
        }

        /// <summary>
        /// Keeps the usual minutes within the time before the restart while that is typed. A number that somebody
        /// entered stays.
        /// </summary>
        private static void Follow(TextBox grace, TextBox box, int usual)
        {
            int last = int.Parse(grace.Text);
            grace.TextChanged += delegate
            {
                if (!int.TryParse(grace.Text, out int minutes) || minutes < 1) { return; }
                if (box.Text == GetUsual(null, usual, last)) { box.Text = GetUsual(null, usual, minutes); }
                last = minutes;
            };
        }

        private static string GetEntered(TextBox box) => box.Text.Trim().Length > 0 ? box.Text : "?";

        /// <param name="row">The group.</param>
        /// <param name="panel">Where it goes.</param>
        /// <param name="key">The name of the setting.</param>
        /// <param name="name">The name of the control.</param>
        /// <param name="label">What the screen calls it.</param>
        /// <param name="value">What was saved.</param>
        /// <param name="choices">Each value and its title. The first one is what Intune does anyway.</param>
        private static void AddSettingChoice(Row row, Panel panel, string key, string name, string label, string value,
            params string[] choices)
        {
            string[][] entries = choices.Select(choice => choice.Split('=')).ToArray();
            int chosen = Math.Max(0, Array.FindIndex(entries, entry =>
                entry[0].Equals(value, StringComparison.OrdinalIgnoreCase)));
            ComboBox list = AddChoice(panel, name, label, chosen, entries.Select(entry => entry[1]).ToArray());
            row.Settings[key] = () => list.SelectedIndex == 0 ? "" : entries[list.SelectedIndex][0];
        }

        private static ComboBox AddChoice(Panel panel, string name, string label, int chosen, params string[] titles)
        {
            ComboBox list = MakeList(name, label, chosen, titles);
            AddLabel(panel, label, list);
            panel.Children.Add(list);
            return list;
        }

        private static ComboBox MakeList(string name, string label, int chosen, params string[] titles)
        {
            var list = new ComboBox { Name = name, ItemsSource = titles, SelectedIndex = chosen };
            AutomationProperties.SetName(list, label);
            return list;
        }

        /// <summary>A text box with its label and hint in one panel, so they can be hidden together.</summary>
        private static TextBox AddBox(Panel panel, string name, string label, string value, string hint)
        {
            var box = new TextBox { Name = name, Text = value };
            AutomationProperties.SetName(box, label);
            var part = new StackPanel();
            AddLabel(part, label, box);
            part.Children.Add(box);
            if (hint.Length > 0) { DeliveryForm.AddText(part, "Hint", hint); }
            panel.Children.Add(part);
            return box;
        }

        private static CheckBox AddCheck(Panel panel, string name, string label, bool isChecked)
        {
            var box = new CheckBox
            {
                Name = name, Content = label, IsChecked = isChecked, Margin = new Thickness(0, 12, 0, 4)
            };
            panel.Children.Add(box);
            return box;
        }

        private static void AddLabel(Panel panel, string text, Control target)
        {
            var label = new Label { Content = text, Margin = new Thickness(0, 12, 0, 4), Target = target };
            label.SetResourceReference(FrameworkElement.StyleProperty, "FieldLabel");
            panel.Children.Add(label);
        }

        /// <summary>Shows a text box only while another control asks for it.</summary>
        private static void ShowWith(Control other, TextBox box, Func<bool> isNeeded)
        {
            Action refresh = () => ((FrameworkElement)box.Parent).Visibility = isNeeded() ? Visibility.Visible
                : Visibility.Collapsed;
            if (other is ComboBox list) { list.SelectionChanged += delegate { refresh(); }; }
            if (other is CheckBox check)
            {
                check.Checked += delegate { refresh(); };
                check.Unchecked += delegate { refresh(); };
            }
            refresh();
        }
    }
}
