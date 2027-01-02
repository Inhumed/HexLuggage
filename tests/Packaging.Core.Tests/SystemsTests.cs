using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Packages;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>Hiding BMC or Intune for somebody who doesn't use it.</summary>
    public class SystemsTests : TemporaryFolder
    {
        private readonly PackagesFolder packages;
        private readonly UserSettings settings;

        public SystemsTests()
        {
            packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            settings = new UserSettings(Root);
            settings.SetPackagesFolder(packages.Path);
        }

        /// <summary>Opens the wizard with the Packages folder and these systems hidden.</summary>
        private void WithWindow(string hidden, Action<PackageWindow, Func<string, FrameworkElement>> check)
        {
            foreach (string system in hidden.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                DeploymentSystems.Show(settings, system, false);
            }
            MenuTests.WithWindow(Root, window =>
            {
                MenuTests.Wait(window.Start);
                check(window, name => (FrameworkElement)window.FindName(name));
            });
        }

        private static string[] ListMenu(PackageWindow window, string id)
        {
            var bar = (Menu)window.FindName("MainMenu");
            int place = window.Menus.Select(entry => entry.Id).ToList().IndexOf(id);
            var menu = (MenuItem)bar.Items[place];
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, menu));
            return ListHeaders(menu.Items);
        }

        private static string[] ListHeaders(ItemCollection items)
        {
            return items.OfType<MenuItem>().Select(item => (string)item.Header).ToArray();
        }

        private static string[] ListColumns(PackageWindow window)
        {
            return ((GridView)((ListView)window.FindName("Checklist")).View).Columns
                .Select(column => (string)column.Header).ToArray();
        }

        [Fact]
        public void Keeps_what_a_person_hides_in_their_own_settings()
        {
            settings.SetTheme("Dark");
            Assert.Equal("BMC and Intune", DeploymentSystems.Read(settings).Names);
            string shared = File.ReadAllText(Path.Combine(packages.Path, "Packages.json"));

            DeploymentSystems.Show(settings, DeploymentSystems.Bmc, false);
            DeploymentSystems.Show(settings, DeploymentSystems.Bmc, false);
            var again = new UserSettings(Root);
            Assert.Equal("Intune", DeploymentSystems.Read(again).Names);
            Assert.False(DeploymentSystems.Read(again).UsesBmc);
            Assert.Single(again.GetHiddenSystems());
            Assert.Equal("Dark", again.GetTheme());

            DeploymentSystems.Show(settings, DeploymentSystems.Intune, false);
            Assert.Equal("your deployment tool", DeploymentSystems.Read(settings).Names);
            DeploymentSystems.Show(settings, DeploymentSystems.Bmc, true);
            Assert.Equal("BMC", DeploymentSystems.Read(settings).Names);
            Assert.Equal(shared, File.ReadAllText(Path.Combine(packages.Path, "Packages.json")));
            Assert.Throws<ArgumentException>(() => DeploymentSystems.Show(settings, "Other", false));
        }

        [Fact]
        public void A_name_from_a_newer_tool_stays_in_the_settings()
        {
            settings.SetHiddenSystems(new[] { "Later", "bmc" });
            Assert.Equal("Intune", DeploymentSystems.Read(settings).Names);
            DeploymentSystems.Show(settings, DeploymentSystems.Bmc, true);
            Assert.Equal(new[] { "Later" }, settings.GetHiddenSystems());
            Assert.Equal("BMC and Intune", DeploymentSystems.Read(settings).Names);
        }

        [Theory]
        [InlineData("", "IntuneButton BmcButton TickedIntuneButton TickedBmcButton RetryHoursPanel RetryDaysPanel "
            + "TryAgainPanel IntuneTriesHint IntuneSpaceHint RepairBmcHint SecretBmcHint DefaultsFoldersTab", "")]
        [InlineData("BMC", "IntuneButton TickedIntuneButton IntuneTriesHint IntuneSpaceHint", "BmcButton "
            + "TickedBmcButton RetryHoursPanel RetryDaysPanel TryAgainPanel RepairBmcHint SecretBmcHint "
            + "DefaultsFoldersTab")]
        [InlineData("Intune", "BmcButton TickedBmcButton RetryHoursPanel", "IntuneButton TickedIntuneButton "
            + "IntuneTriesHint IntuneSpaceHint")]
        public void Hides_the_parts_of_the_window_for_a_system(string hidden, string shownParts, string hiddenParts)
        {
            WithWindow(hidden, (window, find) =>
            {
                string[] Split(string names) => names.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                Assert.All(Split(shownParts), name => Assert.Equal(Visibility.Visible, find(name).Visibility));
                Assert.All(Split(hiddenParts), name => Assert.Equal(Visibility.Collapsed, find(name).Visibility));
            });
        }

        [Theory]
        [InlineData("", "Files for _Intune...|Rules for B_MC...", "Intune|BMC|Checksum",
            "Without Intune files|Without BMC rules")]
        [InlineData("BMC", "Files for _Intune...", "Intune", "Without Intune files")]
        [InlineData("Intune", "Rules for B_MC...", "BMC|Checksum", "Without BMC rules")]
        [InlineData("BMC Intune", "", "", "")]
        public void Leaves_a_hidden_system_out_of_menus_and_the_checklist(string hidden, string items, string columns,
            string choices)
        {
            WithWindow(hidden, (window, find) =>
            {
                string[] Only(string[] all, params string[] names) => all.Where(names.Contains).ToArray();
                string[] both = { "Files for _Intune...", "Rules for B_MC..." };
                Assert.Equal(items, string.Join("|", Only(ListMenu(window, "Package"), both)));
                Assert.Equal(items, string.Join("|", Only(ListHeaders(
                    ((ListView)find("SavedList")).ContextMenu.Items), both)));
                Assert.Equal(hidden != "BMC Intune", ListMenu(window, "Settings").Contains("_Organization defaults..."));
                Assert.Contains("_Deployment systems...", ListMenu(window, "Settings"));

                string[] shown = ListColumns(window);
                Assert.Equal(columns, string.Join("|", Only(shown, "Intune", "BMC", "Checksum")));
                Assert.Equal(new[] { "", "Package", "In Intake" }, shown.Take(3));
                Assert.Equal("Needed by", shown.Last());
                var show = (ComboBox)find("TickShowCombo");
                Assert.Equal(choices, string.Join("|", show.Items.Cast<string>().Where(name =>
                    name.StartsWith("Without", StringComparison.Ordinal))));
                Assert.Equal("Everything", show.SelectedItem);
            });
        }

        [Fact]
        public void A_tick_on_the_page_with_the_plugins_hides_it_at_once_and_shows_it_again()
        {
            WithWindow("", (window, find) =>
            {
                MenuTests.Wait(window.ShowPlugins);
                CheckBox[] ticks = ((StackPanel)find("SystemList")).Children.OfType<CheckBox>().ToArray();
                Assert.Equal(new[] { "IntuneCheck", "BMCCheck" }, ticks.Select(tick => tick.Name));
                Assert.All(ticks, tick => Assert.True(tick.IsChecked));
                string[] before = ListColumns(window);
                var show = (ComboBox)find("TickShowCombo");
                show.SelectedItem = "Without BMC rules";

                ticks[1].IsChecked = false;
                Assert.Equal(Visibility.Collapsed, find("BmcButton").Visibility);
                Assert.Equal(before.Except(new[] { "BMC", "Checksum" }), ListColumns(window));
                Assert.Equal("Everything", show.SelectedItem);
                Assert.Equal("Intune", DeploymentSystems.Read(new UserSettings(Root)).Names);

                ticks[1].IsChecked = true;
                Assert.Equal(Visibility.Visible, find("BmcButton").Visibility);
                Assert.Equal(before, ListColumns(window));
                Assert.Contains("Rules for B_MC...", ListMenu(window, "Package"));
            });
        }

        [Theory]
        [InlineData("", "Intune|BMC folders")]
        [InlineData("BMC", "Intune")]
        [InlineData("Intune", "BMC folders")]
        public void Saving_the_values_for_all_packages_keeps_what_is_hidden(string hidden, string tabs)
        {
            BmcSettings.Read(packages).Save(@"D:\Deploy", @"D:\Closed", "");
            DeliveryDefaults defaults = DeliveryDefaults.Read(packages);
            defaults.Set("owner", "Sample Team");
            defaults.Save(packages);
            WithWindow(hidden, (window, find) =>
            {
                MenuTests.Wait(window.ShowDefaults);
                Assert.Equal(tabs, string.Join("|", ((TabControl)find("DefaultsTabs")).Items.Cast<TabItem>()
                    .Where(tab => tab.Visibility == Visibility.Visible).Select(tab => (string)tab.Header)));
                MenuTests.Wait(window.SaveDefaults);
                Assert.Equal("Success: Organization defaults saved", ((TextBlock)find("MessageHeading")).Text);
            });
            Assert.Equal(@"D:\Deploy", BmcSettings.Read(packages).InstallFolder);
            Assert.Equal(@"D:\Closed", BmcSettings.Read(packages).ClosedFolder);
            Assert.Equal("Sample Team", DeliveryDefaults.Read(packages).Find("owner"));
        }

        [Theory]
        [InlineData("4", "60", "4")]
        [InlineData("4", "239", "4")]
        [InlineData("4", "240", "5")]
        [InlineData("1", "1380", "24")]
        public void The_hidden_hours_for_BMC_still_fit_the_wait(string hours, string wait, string expected)
        {
            string fitting = EntryChecks.FitHours(hours, wait);
            Assert.Equal(expected, fitting);
            Assert.Equal("", EntryChecks.GetHoursProblem(fitting, wait));
        }
    }
}
