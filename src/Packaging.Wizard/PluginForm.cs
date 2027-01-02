using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Packaging.Plugins;

namespace Packaging.Wizard
{
    /// <summary>Draws the fields that a plugin asks for. The plugin only says what they are.</summary>
    internal sealed class PluginForm
    {
        private const double LongTextHeight = 64;

        private readonly Panel panel;
        private readonly List<Entry> entries = new List<Entry>();

        public PluginForm(Panel panel)
        {
            this.panel = panel;
        }

        private sealed class Entry
        {
            public PluginField Field;
            public Control Control;
            public TextBlock Error;
            public Func<string> Read;
        }

        /// <summary>Makes the fields again.</summary>
        /// <param name="fields">What to ask.</param>
        /// <param name="values">What they hold. A field that is not in it holds its own value.</param>
        public void Show(IReadOnlyList<PluginField> fields, IReadOnlyDictionary<string, string> values)
        {
            panel.Children.Clear();
            entries.Clear();
            foreach (PluginField field in fields)
            {
                Add(field, values.TryGetValue(field.Key, out string value) ? value : field.Value);
            }
        }

        public IReadOnlyDictionary<string, string> Read()
        {
            return entries.ToDictionary(entry => entry.Field.Key, entry => entry.Read().Trim());
        }

        /// <summary>Shows what is wrong under each field, and moves the focus to the first one.</summary>
        public void ShowProblems(IReadOnlyDictionary<string, string> problems)
        {
            foreach (Entry entry in entries)
            {
                DeliveryForm.ShowProblem(entry.Control, entry.Error,
                    problems.TryGetValue(entry.Field.Key, out string problem) ? problem : "");
            }
            Entry first = entries.FirstOrDefault(entry => entry.Error.Text.Length > 0);
            if (first == null) { return; }
            panel.UpdateLayout();
            first.Control.Focus();
            first.Error.BringIntoView();
        }

        private void Add(PluginField field, string value)
        {
            var entry = new Entry { Field = field };
            entries.Add(entry);
            // A single underscore would make a letter of it.
            string title = field.Title.Replace("_", "__");
            var space = new Thickness(0, panel.Children.Count == 0 ? 0 : 16, 0, 4);
            FrameworkElement shown = MakeControl(entry, value, title);
            entry.Control.Name = "Plugin" + char.ToUpperInvariant(field.Key[0]) + field.Key.Substring(1);
            AutomationProperties.SetName(entry.Control, field.Title);
            if (field.Kind == PluginField.YesNo) { shown.Margin = space; }
            else
            {
                var label = new Label { Content = title, Margin = space, Target = entry.Control };
                label.SetResourceReference(FrameworkElement.StyleProperty, "FieldLabel");
                panel.Children.Add(label);
            }
            panel.Children.Add(shown);
            entry.Error = DeliveryForm.AddText(panel, "FieldError", "");
            string hint = (field.Hint
                + (field.IsForEveryone ? " Everybody who uses this Packages folder gets it." : "")).Trim();
            if (hint.Length > 0) { DeliveryForm.AddText(panel, "Hint", hint); }
        }

        /// <returns>What goes on the page: the control itself, or a row with a button beside it.</returns>
        private static FrameworkElement MakeControl(Entry entry, string value, string title)
        {
            PluginField field = entry.Field;
            if (field.Kind == PluginField.YesNo)
            {
                var check = new CheckBox { Content = title, IsChecked = value == "yes" };
                entry.Control = check;
                entry.Read = () => check.IsChecked == true ? "yes" : "no";
                return check;
            }
            if (field.Kind == PluginField.Choice)
            {
                var list = new ComboBox { ItemsSource = field.Choices, SelectedItem = value };
                entry.Control = list;
                entry.Read = () => (string)list.SelectedItem ?? "";
                return list;
            }
            var box = new TextBox { Text = value };
            entry.Control = box;
            entry.Read = () => box.Text;
            if (field.Kind == PluginField.LongText)
            {
                box.AcceptsReturn = true;
                box.TextWrapping = TextWrapping.Wrap;
                box.VerticalContentAlignment = VerticalAlignment.Top;
                box.MinHeight = LongTextHeight;
                box.MaxHeight = 2 * LongTextHeight;
                box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            }
            bool isFolder = field.Kind == PluginField.Folder;
            return isFolder || field.Kind == PluginField.File ? AddBrowse(field, box, isFolder) : box;
        }

        private static FrameworkElement AddBrowse(PluginField field, TextBox box, bool isFolder)
        {
            var button = new Button { Content = "Browse..." };
            AutomationProperties.SetName(button, "Browse for " + field.Title);
            button.Click += delegate
            {
                if (isFolder) { Browse.ForFolder(box); }
                else { Browse.ForAnyFile(box, field.Title); }
            };
            DockPanel.SetDock(button, Dock.Right);
            var row = new DockPanel();
            row.Children.Add(button);
            row.Children.Add(box);
            ReadingOrder.Set(row);
            return row;
        }
    }
}
