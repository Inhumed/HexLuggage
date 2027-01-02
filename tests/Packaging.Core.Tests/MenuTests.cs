using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows;
using System;
using Packaging.Packages;
using Packaging.Plugins;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    public class MenuTests : TemporaryFolder
    {
        /// <summary>Makes the window without showing it. WPF needs a thread of its own kind for that.</summary>
        internal static void WithWindow(string root, Action<PackageWindow> check, PluginStore plugins = null)
        {
            AssignmentTests.OnScreen(() =>
            {
                using (var log = new ToolLog(Path.Combine(root, "Logs"), "wizard", "wizard"))
                using (var window = new PackageWindow(log, new UserSettings(root),
                    AppDomain.CurrentDomain.BaseDirectory, "", plugins))
                {
                    check(window);
                }
            });
        }

        private void WithWindow(Action<PackageWindow> check) => WithWindow(Root, check);

        /// <summary>Lets the window work until something that it does in the background is finished.</summary>
        internal static void Wait(Func<System.Threading.Tasks.Task> start)
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var frame = new DispatcherFrame();
            System.Threading.Tasks.Task work = start();
            work.ContinueWith(done => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            work.GetAwaiter().GetResult();
        }

        internal static IEnumerable<MenuEntry> ListAll(IEnumerable<MenuEntry> entries)
        {
            return entries.SelectMany(entry => new[] { entry }.Concat(
                entry.Children == null ? new MenuEntry[0] : ListAll(entry.Children())));
        }

        private static string[] FindTwice(IEnumerable<string> labels)
        {
            return labels.Where(label => label.Replace("__", "").Contains("_"))
                .Select(label => char.ToUpperInvariant(label[label.IndexOf('_') + 1])).GroupBy(letter => letter)
                .Where(group => group.Count() > 1).Select(group => group.Key.ToString()).ToArray();
        }

        /// <summary>High contrast can go on or off while the window stays in front.</summary>
        [Fact]
        public void Takes_the_colors_again_when_Windows_changes_them()
        {
            WithWindow(window =>
            {
                window.Resources["TextBrush"] = System.Windows.Media.Brushes.Red;
                window.OnWindowsThemeChanged(null, null);
                Wait(() => window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.SystemIdle).Task);
                Assert.NotSame(System.Windows.Media.Brushes.Red, window.Resources["TextBrush"]);
            });
        }

        [Fact]
        public void Gives_every_item_of_a_menu_its_own_letter()
        {
            WithWindow(window =>
            {
                foreach (MenuEntry menu in ListAll(window.Menus).Where(entry => entry.Children != null))
                {
                    string[] twice = FindTwice(menu.Children().Select(entry => entry.Label));
                    Assert.True(twice.Length == 0, menu.Id + ": " + string.Join(", ", twice));
                }
            });
        }

        [Fact]
        public void Has_a_field_behind_the_letter_of_every_label()
        {
            WithWindow(window =>
            {
                // The links between labels and fields are made when the window has nothing else to do.
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
                var labels = new List<Label>();
                var waiting = new Queue<object>(new[] { window.Content });
                while (waiting.Count > 0)
                {
                    object part = waiting.Dequeue();
                    if (part is Label label) { labels.Add(label); }
                    if (!(part is DependencyObject parent)) { continue; }
                    foreach (object child in LogicalTreeHelper.GetChildren(parent)) { waiting.Enqueue(child); }
                }
                Assert.True(labels.Count > 20, "The labels are made in another way now");
                Assert.Empty(labels.Where(label => label.Target == null).Select(label => label.Content));
            });
        }

        /// <summary>The labels in these parts. Leaves out what is on a tab, unless the tab itself is asked for.</summary>
        private static List<string> ListLabels(params object[] parts)
        {
            var labels = new List<string>();
            var waiting = new Queue<object>(parts);
            while (waiting.Count > 0)
            {
                object part = waiting.Dequeue();
                if (part is ContentControl control && control.Content is string text) { labels.Add(text); }
                if (!(part is DependencyObject parent) || part is TabControl) { continue; }
                foreach (object child in LogicalTreeHelper.GetChildren(parent)) { waiting.Enqueue(child); }
            }
            return labels;
        }

        [Theory]
        [InlineData("SourcePage")]
        [InlineData("FoundPage")]
        [InlineData("MethodPage")]
        [InlineData("ShortcutTab")]
        [InlineData("DetectionTab")]
        [InlineData("OpenTab")]
        [InlineData("SecretTab")]
        [InlineData("ExtraTab")]
        [InlineData("TimeTab")]
        [InlineData("UpdatesTab")]
        [InlineData("SettingsPage", "_Save")]
        [InlineData("PublishPage", "_Publish _Make")]
        [InlineData("StatusPage", "_Change")]
        [InlineData("HiddenPage", "_Hide")]
        [InlineData("DetailsPage", "_Save")]
        [InlineData("IntunePage", "_Make")]
        [InlineData("BmcPage", "_Make")]
        [InlineData("DefaultsPage", "_Save")]
        [InlineData("DefaultsFoldersTab", "_Save")]
        [InlineData("SaveTemplatePage", "_Save")]
        [InlineData("TemplatesPage", "_Use")]
        [InlineData("UpdatePage", "_Continue")]
        [InlineData("IntakePage", "_Copy")]
        [InlineData("SearchPage", "_Search")]
        [InlineData("HelpPage", "")]
        public void Gives_everything_on_a_page_its_own_letter(string page, string button = "_Next _Back")
        {
            WithWindow(window =>
            {
                List<string> labels = ListLabels(window.FindPart(page), window.FindPart("SettingsButton"));
                Assert.Empty(FindTwice(labels.Concat(button.Split(' '))));
            });
        }

        // A wrong name only shows when somebody opens the page, as an error that stops halfway.
        [Theory]
        [InlineData("SetText|GetText|Fill", "Box")]
        [InlineData("SetHint", "Hint")]
        [InlineData("ShowFieldProblem", "Error")]
        [InlineData(@"SetVisible|IsChecked|WhenChanged|CheckOnTab|Find<\w+>", "")]
        public void Has_every_part_of_the_window_that_the_code_names(string methods, string ending)
        {
            string folder = Path.Combine(SourceFolder.Path, "Packaging.Wizard");
            string window = File.ReadAllText(Path.Combine(folder, "Wizard.xaml"));
            string code = string.Join("\n", Directory.GetFiles(folder, "*.cs").Select(File.ReadAllText));
            string[] named = Regex.Matches(code, @"\b(" + methods + @")\(""(\w+)""[,)]").Cast<Match>()
                .Select(call => call.Groups[2].Value + ending).Distinct().ToArray();
            Assert.True(named.Length > 5, "Only " + named.Length + " calls were found.");
            Assert.Equal("", string.Join(", ", named.Where(name => !window.Contains("x:Name=\"" + name + "\""))));
        }

        [Fact]
        public void Gives_the_menus_and_the_list_different_letters()
        {
            WithWindow(window =>
            {
                List<string> labels = window.Menus.Select(menu => menu.Label).Concat(ListLabels(
                    window.FindPart("ListPage"), window.FindPart("SettingsButton"))).ToList();
                Assert.Contains("_New package...", labels);
                Assert.Empty(FindTwice(labels));
                Assert.Empty(FindTwice(window.Menus.Select(menu => menu.Label).Concat(ListLabels(
                    window.FindPart("ChecklistPage"), window.FindPart("SettingsButton")))));
            });
        }

        [Fact]
        public void Has_every_menu_of_the_design_and_no_key_twice()
        {
            WithWindow(window =>
            {
                Assert.Equal("File Edit View Package Tools Settings Plugins Help",
                    string.Join(" ", window.Menus.Select(menu => menu.Id)));
                string[] keys = ListAll(window.Menus).Where(entry => entry.Keys != null)
                    .Select(entry => entry.Keys.Modifiers + " " + entry.Keys.Key).ToArray();
                Assert.Equal(6, keys.Length);
                Assert.Equal(keys.Length, keys.Distinct().Count());
            });
        }
    }
}
