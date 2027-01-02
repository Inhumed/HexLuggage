using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Packaging.Wizard
{
    /// <summary>The help page: a search, the pages that fit, and the one that is chosen.</summary>
    internal sealed partial class PackageWindow
    {
        private const string HelpPage = "Help";
        private const string AllHelp = "All of it";

        /// <summary>What F1 opens on each page.</summary>
        private static readonly Dictionary<string, string> PageHelp = new Dictionary<string, string>
        {
            [ListPage] = "The list", [ChecklistPage] = "The checklist",
            ["Settings"] = "Settings", [IntunePage] = "Intune", [BmcPage] = "BMC",
            [PublishPage] = "Publish, and go back", [DetailsPage] = "Notes, export and import",
            [UpdatePage] = "Use a newer installer", [SeveralPage] = "Use a newer installer",
            [IntakePage] = "Add to Intake", [SearchPage] = "Use a newer installer",
            [StatusPage] = "The list", [HiddenPage] = "Hidden values", [DefaultsPage] = "Organization defaults",
            [SaveTemplatePage] = "Templates", [TemplatesPage] = "Templates",
            [PluginsPage] = "Plugins", [PluginPage] = "Plugins", ["Result"] = "Test it"
        };

        // The message that F1 was pressed for, and its page. The page itself has … where a message differs each time.
        private string askedMessage = "";
        private HelpTopic askedTopic;

        private void RegisterHelp()
        {
            var groups = Find<ComboBox>("HelpGroupCombo");
            groups.ItemsSource = new[] { AllHelp }.Concat(HelpLibrary.Groups);
            groups.SelectedIndex = 0;
            groups.SelectionChanged += delegate { FilterHelp(null); };
            Find<TextBox>("HelpFindBox").TextChanged += delegate { FilterHelp(null); };
            var list = Find<ListBox>("HelpList");
            list.SelectionChanged += delegate { ShowTopic(list.SelectedItem as HelpTopic); };
        }

        /// <summary>Opens the help about the message on the screen, or else about the page.</summary>
        private void ShowPageHelp()
        {
            // A field says more than the bar at the top, which only names its tab.
            string message = FieldProblem;
            HelpTopic topic = message.Length > 0 ? HelpLibrary.FindMessage(message) : null;
            if (topic == null && Find<Border>("MessageBar").Visibility == Visibility.Visible)
            {
                message = Find<TextBlock>("MessageHeading").Text;
                topic = HelpLibrary.FindMessage(message + " " + Find<TextBlock>("MessageText").Text);
            }
            else if (CurrentPage == "Result")
            {
                message = Find<TextBlock>("ResultHeading").Text;
                topic = HelpLibrary.FindMessage(message);
            }
            string page = PageHelp.TryGetValue(CurrentPage, out string title) ? title : "Steps";
            ShowHelp("", topic ?? HelpLibrary.FindPage(page), topic == null ? "" : message);
        }

        /// <param name="group">The group to show, or an empty text for all.</param>
        /// <param name="topic">The page to open. Null for the first one.</param>
        /// <param name="message">The message on the screen that the page is about.</param>
        private void ShowHelp(string group, HelpTopic topic = null, string message = "")
        {
            askedTopic = topic;
            askedMessage = message;
            SetText("HelpFind", "");
            Find<ComboBox>("HelpGroupCombo").SelectedItem = group.Length == 0 ? AllHelp : group;
            FilterHelp(topic);
            ShowAside(HelpPage, "Help", "HelpFindBox");
            var list = Find<ListBox>("HelpList");
            if (list.SelectedItem != null) { list.ScrollIntoView(list.SelectedItem); }
        }

        private void FilterHelp(HelpTopic wanted)
        {
            var group = (string)Find<ComboBox>("HelpGroupCombo").SelectedItem;
            var list = Find<ListBox>("HelpList");
            IReadOnlyList<HelpTopic> found = HelpLibrary.Search(GetText("HelpFind"), group == AllHelp ? "" : group);
            list.ItemsSource = found;
            list.SelectedItem = wanted ?? found.FirstOrDefault();
            SetOptionalText("HelpCount", found.Count == 0 ? "Nothing has all of these words. Try fewer."
                : found.Count == 1 ? "1 page" : found.Count + " pages");
        }

        private void ShowTopic(HelpTopic topic)
        {
            var panel = Find<StackPanel>("HelpText");
            panel.Children.Clear();
            if (topic == null) { return; }
            var title = new TextBlock
            {
                Text = topic == askedTopic && askedMessage.Length > 0 ? askedMessage : topic.Title,
                FontWeight = FontWeights.SemiBold, FontSize = 16, TextWrapping = TextWrapping.Wrap
            };
            panel.Children.Add(title);
            var kind = new TextBlock { Text = topic.Group, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
            kind.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            panel.Children.Add(kind);
            foreach (string line in topic.Lines.Where(text => text.Length > 0))
            {
                panel.Children.Add(CreateText(line));
            }
        }

        /// <summary>Draws one paragraph or one item of a list.</summary>
        private static UIElement CreateText(string line)
        {
            Match item = Regex.Match(line, @"^(\s*)([-*]|\d+\.) (.*)$");
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
            string content = item.Success ? item.Groups[3].Value : line;
            // The odd parts were between ** or `.
            string[] parts = Regex.Split(content, @"\*\*(.+?)\*\*");
            for (int number = 0; number < parts.Length; number++)
            {
                Inline part = CreateInline(parts[number]);
                text.Inlines.Add(number % 2 == 1 ? new Bold(part) : part);
            }
            var row = new DockPanel { Margin = new Thickness(item.Groups[1].Length * 8, 4, 0, 4) };
            if (item.Success)
            {
                string sign = item.Groups[2].Value.EndsWith(".", StringComparison.Ordinal) ? item.Groups[2].Value
                    : "\u2022";
                row.Children.Add(new TextBlock { Text = sign, Width = 20 });
            }
            row.Children.Add(text);
            return row;
        }

        private static Inline CreateInline(string text)
        {
            var all = new Span();
            string[] parts = text.Split('`');
            for (int number = 0; number < parts.Length; number++)
            {
                var run = new Run(parts[number]);
                if (number % 2 == 1) { run.FontFamily = new FontFamily("Consolas"); }
                all.Inlines.Add(run);
            }
            return all;
        }
    }
}
