using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Packaging.Packages;
using Packaging.Plugins;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>Tab goes from left to right, also where a panel needs its parts in another order.</summary>
    public class ReadingOrderTests : TemporaryFolder
    {
        /// <summary>Presses Tab through a part of a window, and returns what had the focus.</summary>
        private static IReadOnlyList<object> TabThrough(UIElement part, int presses)
        {
            var window = new Window { Content = part, ShowInTaskbar = false, Width = 400, Height = 200 };
            window.Show();
            try
            {
                window.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                var order = new List<object> { FocusManager.GetFocusedElement(window) };
                while (order.Count < presses)
                {
                    ((UIElement)order.Last()).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                    order.Add(FocusManager.GetFocusedElement(window));
                }
                return order;
            }
            finally
            {
                window.Content = null;
                window.Close();
            }
        }

        [Fact]
        public void Goes_through_a_row_from_left_to_right()
        {
            AssignmentTests.OnScreen(() =>
            {
                var last = new Button { Content = "Folder" };
                var second = new Button { Content = "File" };
                var first = new TextBox();
                var row = new DockPanel();
                foreach (Button button in new[] { last, second }) { DockPanel.SetDock(button, Dock.Right); }
                foreach (UIElement part in new UIElement[] { last, second, first }) { row.Children.Add(part); }
                var after = new CheckBox();
                ReadingOrder.Set(row);
                var rows = new StackPanel();
                rows.Children.Add(row);
                rows.Children.Add(after);
                Assert.Equal(new object[] { first, second, last, after }, TabThrough(rows, 4));
            });
        }

        [Fact]
        public void Goes_to_a_field_before_its_buttons_on_every_page()
        {
            MenuTests.WithWindow(Root, window =>
            {
                string[] names = { "SourceBox", "BrowseFileButton", "BrowseFolderButton" };
                int[] places = names.Select(name => KeyboardNavigation.GetTabIndex((DependencyObject)window.FindName(name))).ToArray();
                Assert.Equal(new[] { 0, 1, 2 }, places);
            });
        }

        [Fact]
        public void Goes_to_the_tick_of_a_plugin_before_its_settings()
        {
            var store = new PluginStore(Path.Combine(Root, "Approved"), new PluginTests.TestGuard { IsAdmin = true });
            Plugin plugin = Plugin.Read(PluginTests.Make(Root, PluginTests.Describe("form")));
            store.Approve(plugin.Folder, plugin.GetFingerprint());
            new UserSettings(Root).SetPackagesFolder(PackagesFolder.Create(Path.Combine(Root, "Packages")).Path);
            MenuTests.WithWindow(Root, window =>
            {
                MenuTests.Wait(window.Start);
                MenuTests.Wait(window.ShowPlugins);
                var list = (StackPanel)window.FindName("PluginList");
                var row = (DockPanel)Assert.Single(list.Children);
                list.Children.Clear();
                IReadOnlyList<object> order = TabThrough(row, 2);
                Assert.IsType<CheckBox>(order[0]);
                Assert.Equal("Settings of " + plugin.Name, AutomationProperties.GetName((Button)order[1]));
            }, store);
        }
    }
}
