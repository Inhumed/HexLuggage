using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Packages;
using Packaging.Plugins;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>Numbers that one plugin supplies and another one reads, and the table that shows them.</summary>
    public class PluginDataTests : TemporaryFolder
    {
        private const string App = "Sample.Script";

        private readonly PluginTests.TestGuard guard = new PluginTests.TestGuard();
        private readonly PackagesFolder packages;
        private readonly UserSettings own;
        private readonly List<string> log = new List<string>();
        private bool sharesChoices;

        private void AddToLog(string level, string line)
        {
            lock (log) { log.Add(level + " " + line); }
        }

        public PluginDataTests()
        {
            packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            own = new UserSettings(Path.Combine(Root, "Own"));
            var wrapper = new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));
            new PackageBuilder(packages, wrapper).BuildPlain(PlainSource.Read(Write("Set-Sample.ps1", "'x'")),
                new PackageOptions { Use = PackageUse.Plain, Name = App, AppName = "Sample", AppVersion = "1.0" });
        }

        private PluginAnswer Run(string action, string supplies = PluginRows.Deployment, string reads = null,
            PackagesFolder folder = null)
        {
            JObject manifest = PluginTests.Describe(action);
            if (supplies != null) { manifest["supplies"] = new JArray(supplies); }
            if (reads != null) { manifest["reads"] = new JArray(reads); }
            if (sharesChoices) { manifest["sharesChoices"] = true; }
            Plugin plugin = Plugin.Read(PluginTests.Make(Root, manifest));
            PluginAction chosen = plugin.Manifest.FindAction(action);
            folder = folder ?? packages;
            return new PluginRun(folder, own, plugin, chosen, PluginRun.ListChosen(folder, chosen, new SavedPackage[0]),
                guard, AddToLog).Continue(new Dictionary<string, string>(), delegate { }, CancellationToken.None);
        }

        /// <summary>What a plugin that reads this format is asked with. Null when it gets no numbers at all.</summary>
        private JArray Ask(string reads, PackagesFolder folder = null)
        {
            string question = Encoding.UTF8.GetString(Convert.FromBase64String(Run("echo", null, reads, folder).Text));
            return (JArray)PluginJson.Parse(question, "The question")["data"];
        }

        [Fact]
        public void Brings_numbers_from_one_plugin_to_another()
        {
            Assert.Empty(Ask(PluginRows.Deployment));
            Assert.Equal("success", Run("supply").Result);
            var supply = (JObject)Assert.Single(Ask(PluginRows.Deployment));
            Assert.Equal(PluginTests.Id, (string)supply["supplier"]);
            Assert.Equal("Intune", (string)supply["place"]);
            DateTimeOffset taken = DateTimeOffset.Parse((string)supply["takenAt"]);
            Assert.InRange((DateTimeOffset.UtcNow - taken).TotalMinutes, -1, 5);
            JToken row = Assert.Single((JArray)supply["rows"]);
            Assert.Equal(0, (int)row["installed"]);
            // The plugin wrote null for it, which is not the same as 0.
            Assert.Null(row["failed"]);
            Assert.Null(supply["packagesFolder"]);

            Assert.Empty(Ask(PluginRows.Vulnerability));
            Assert.Null(Ask(null));
            Assert.Empty(Ask(PluginRows.Deployment, PackagesFolder.Create(Path.Combine(Root, "Others"))));
        }

        [Fact]
        public void Keeps_only_the_last_numbers_about_one_place()
        {
            Run("supply");
            Run("supplyMore");
            Assert.Equal(7, (int)Assert.Single(Ask(PluginRows.Deployment))["rows"][0]["installed"]);
        }

        [Fact]
        public void Refuses_a_row_about_a_PC_and_keeps_the_numbers_from_before()
        {
            Run("supply");
            var error = Assert.Throws<PackageException>(() => Run("supplyPc"));
            Assert.Contains("unknown entry computer", error.Message);
            PluginAnswer stranger = Run("supplyOther");
            Assert.Equal("warning", stranger.Result);
            Assert.Contains("Applications/Sample.Other", stranger.Text);
            PluginAnswer unannounced = Run("supplyMore", PluginRows.Vulnerability);
            Assert.Contains("doesn't say that it supplies deployment", unannounced.Text);
            Assert.Equal(0, (int)Assert.Single(Ask(PluginRows.Deployment))["rows"][0]["installed"]);
        }

        /// <summary>The choices that a plugin is asked with. Null when it doesn't say that it keeps any.</summary>
        private JObject AskForChoices(PackagesFolder folder = null)
        {
            string question = Encoding.UTF8.GetString(Convert.FromBase64String(Run("echo", null, null, folder).Text));
            return (JObject)PluginJson.Parse(question, "The question")["choices"];
        }

        [Fact]
        public void Keeps_choices_for_everybody()
        {
            Assert.Null(AskForChoices());
            PluginAnswer refused = Run("choose");
            Assert.Equal("warning", refused.Result);
            Assert.Contains("doesn't say that it keeps any", refused.Text);

            sharesChoices = true;
            Assert.Empty(AskForChoices());
            // A colleague chose something too, and an old choice goes.
            new PluginChoices(packages, PluginTests.Id).Change(new Dictionary<string, string>
            {
                ["old"] = "x", ["colleague"] = "stays"
            });
            Assert.Equal("success", Run("choose").Result);
            Assert.Equal(new[] { "colleague", "app/one" }, AskForChoices().Properties().Select(choice => choice.Name));
            Run("choose");
            Assert.Equal("ignore", (string)AskForChoices()["app/two"]);
            Assert.Empty(AskForChoices(PackagesFolder.Create(Path.Combine(Root, "Others"))));
        }

        [Fact]
        public void Never_replaces_damaged_choices()
        {
            sharesChoices = true;
            Run("choose");
            string file = Path.Combine(packages.Path, PluginChoices.FolderName, PluginTests.Id + ".json");
            File.WriteAllText(file, "{ damaged");
            Assert.Contains("json", Assert.Throws<PackageException>(() => Run("choose")).Message);
            Assert.Equal("{ damaged", File.ReadAllText(file));
        }

        [Theory]
        [InlineData("{\"package\":\"\",\"name\":\"Sample\",\"installed\":7}", "")]
        [InlineData("{\"package\":\"\",\"name\":\"Sample\",\"isFew\":true}", "")]
        [InlineData("{\"package\":\"\",\"name\":\"Sample\",\"isFew\":true,\"installed\":2}", "both isFew and installed")]
        [InlineData("{\"package\":\"\",\"name\":\"\"}", "name")]
        [InlineData("{\"name\":\"Sample\"}", "needs package")]
        [InlineData("{\"package\":\"\",\"name\":\"Sample\",\"installed\":-1}", "whole number")]
        [InlineData("{\"package\":\"\",\"name\":\"Sample\",\"user\":\"x\"}", "unknown entry user")]
        public void Checks_a_list_of_installed_apps(string row, string problem)
        {
            JObject data = JObject.Parse("{\"format\":\"inventory\",\"place\":\"Report\",\"rows\":[" + row + "]}");
            if (problem.Length == 0) { Assert.Single(PluginRows.Read(data, "the test").Rows); }
            else
            {
                Assert.Contains(problem, Assert.Throws<PackageException>(() => PluginRows.Read(data, "x")).Message);
            }
        }

        [Fact]
        public void Counts_a_damaged_file_as_not_known()
        {
            Run("supply");
            string folder = Path.Combine(Root, "Own", "PluginData");
            string file = Path.Combine(folder, Assert.Single(FileStore.ListFiles(folder)));
            File.WriteAllText(file, File.ReadAllText(file).Replace("\"installed\":0", "\"installed\":-1"));
            Assert.Empty(Ask(PluginRows.Deployment));
            Assert.Contains(log, line => line.StartsWith("Warning") && line.Contains("count as not known") && line.Contains("installed"));
        }

        [Theory]
        [InlineData("\"installed\": 1.5", "installed must be a whole number")]
        [InlineData("\"failed\": \"3\"", "failed must be a whole number")]
        [InlineData("\"package\": \"Sample.App\"", "package must look like")]
        [InlineData("\"sourceTime\": \"yesterday\"", "sourceTime must look like")]
        public void Checks_each_row_about_a_place(string entry, string problem)
        {
            JObject row = JObject.Parse("{ \"package\": \"\", \"externalId\": \"1\", \"externalName\": \"x\" }");
            Check(PluginRows.Deployment, row, JObject.Parse("{" + entry + "}"), problem);
        }

        [Theory]
        [InlineData("\"package\": null", "needs package")]
        [InlineData("\"result\": \"Safe\"", "result must be one of")]
        [InlineData("\"cve\": \"2020-1\"", "cve must look like")]
        [InlineData("\"attacked\": null", "needs attacked")]
        [InlineData("\"score\": 11", "score must be a number")]
        [InlineData("\"user\": \"somebody\"", "unknown entry user")]
        public void Checks_each_row_about_a_security_hole(string entry, string problem)
        {
            JObject row = JObject.Parse("{ \"package\": \"Applications/Sample.App\", \"version\": \"1.0\", "
                + "\"publishedId\": \"1.0-b1\", \"result\": \"Affected\", \"cve\": \"CVE-2020-1234\", "
                + "\"severity\": \"High\", \"attacked\": false, \"basis\": \"x\", \"score\": 7.5 }");
            Check(PluginRows.Vulnerability, row, JObject.Parse("{" + entry + "}"), problem);
        }

        private static void Check(string format, JObject row, JObject change, string problem)
        {
            PluginRows Read() => PluginRows.Read(new JObject
            {
                ["format"] = format, ["place"] = "Sample", ["rows"] = new JArray(row.DeepClone())
            }, "the test");
            Read();
            foreach (JProperty entry in change.Properties()) { row[entry.Name] = entry.Value; }
            Assert.Contains(problem, Assert.Throws<PackageException>(Read).Message);
        }

        [Fact]
        public void Refuses_a_format_that_nobody_knows()
        {
            JObject manifest = PluginTests.Describe("echo");
            manifest["supplies"] = new JArray("people");
            Assert.Contains("people", Assert.Throws<PackageException>(() => PluginManifest.Parse(manifest.ToString()))
                .Message);
        }

        /// <summary>The page Metrics and the sample that fills it, both as they are in the repository.</summary>
        [Fact]
        public void Fills_the_page_Metrics_with_the_numbers_of_the_sample()
        {
            var wrapper = new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));
            new PackagePublisher(packages, new PackageChecker(wrapper)).Publish("Applications", App, "2020-01-01");
            PluginAnswer Start(string folder, string name)
            {
                Plugin plugin = Plugin.Read(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, folder));
                PluginAction action = plugin.Manifest.FindAction(name);
                return new PluginRun(packages, own, plugin, action,
                    PluginRun.ListChosen(packages, action, new SavedPackage[0]), guard, AddToLog)
                    .Continue(new Dictionary<string, string>(), delegate { }, CancellationToken.None);
            }
            string metrics = Path.Combine("Plugins", "Packager.Metrics");
            string sample = Path.Combine("SamplePlugins", "Sample.Numbers");

            PluginAnswer empty = Start(metrics, "show");
            Assert.True(empty.IsLast, empty.Title + " " + empty.Text + string.Join(" ", log));
            Assert.Equal("Not known", empty.Numbers[0].Value);
            Assert.Equal("success", Start(sample, "intune").Result);
            Assert.Equal("success", Start(sample, "holes").Result);
            PluginAnswer filled = Start(metrics, "show");
            Assert.Equal("0", filled.Numbers[0].Value);
            PluginTableRow row = Assert.Single(filled.Table.Rows);
            Assert.Equal("1.0", row["place0"]);
            Assert.Equal("118", row["installed"]);
            Assert.Equal("None found", row["hole"]);

            // What this person hides is gone from the page. The totals below still count it, because others share them.
            DeploymentSystems.Show(own, DeploymentSystems.Intune, false);
            PluginAnswer hidden = Start(metrics, "show");
            Assert.Equal(new[] { "In BMC" }, hidden.Table.Columns.Select(column => column.Title)
                .Where(title => title.StartsWith("In ", StringComparison.Ordinal)).ToArray());

            // The totals of the day go to the choices that everybody shares, and only once.
            var counter = Plugin.Read(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, metrics));
            PluginAction save = counter.Manifest.FindAction("save");
            var run = new PluginRun(packages, own, counter, save,
                PluginRun.ListChosen(packages, save, new SavedPackage[0]), guard, AddToLog);
            PluginAnswer Continue() =>
                run.Continue(new Dictionary<string, string>(), delegate { }, CancellationToken.None);
            Assert.Equal("Save today's totals", Continue().Title);
            Assert.Equal("The totals are saved", Continue().Title);
            string[] saved = new PluginChoices(packages, counter.Id).Read().Properties().Select(one => one.Name)
                .ToArray();
            Assert.Equal(2, saved.Length);
            Assert.EndsWith(":holes", Assert.Single(saved, name => !name.Contains(":place:")));
            Assert.Equal("Nothing is new since the last time", Start(metrics, "save").Title);

            // The dashboard goes through the tool too, with the folder as an answer.
            string readers = Path.Combine(Root, "Readers");
            Directory.CreateDirectory(readers);
            PluginAction publish = counter.Manifest.FindAction("dashboard");
            var page = new PluginRun(packages, own, counter, publish,
                PluginRun.ListChosen(packages, publish, new SavedPackage[0]), guard, AddToLog);
            page.Continue(new Dictionary<string, string>(), delegate { }, CancellationToken.None);
            PluginAnswer done = page.Continue(new Dictionary<string, string> { ["folder"] = readers }, delegate { },
                CancellationToken.None);
            Assert.Equal("success", done.Result);
            Assert.Contains("Apps with open security holes", File.ReadAllText(Path.Combine(readers, "packages.html")));
        }

        // ----- The table -----

        private const string Page = "{\"type\":\"page\",\"title\":\"Shown\",\"numbers\":[{\"title\":\"Behind\","
            + "\"value\":\"2\",\"tag\":\"behind\"},{\"title\":\"Failing\",\"value\":\"Not known\"}],\"table\":{"
            + "\"columns\":[{\"key\":\"app\",\"title\":\"App\"},{\"key\":\"version\",\"title\":\"Version\","
            + "\"kind\":\"version\"},{\"key\":\"failed\",\"title\":\"Failed\",\"kind\":\"number\"}],\"rows\":["
            + "{\"cells\":{\"app\":\"=Beta\",\"version\":\"1.9\",\"failed\":\"10\"},\"tags\":[\"behind\"]},"
            + "{\"cells\":{\"app\":\"Alpha\",\"version\":\"1.10\",\"failed\":\"Not known\"},\"state\":\"error\","
            + "\"detail\":\"More about it\"},"
            + "{\"cells\":{\"app\":\"Gamma\",\"failed\":\"9\"},\"tags\":[\"behind\"]}]}}";

        private static string[] List(IEnumerable<PluginTableRow> rows) => rows.Select(row => row["app"]).ToArray();

        [Fact]
        public void Sorts_versions_and_numbers_by_what_they_mean()
        {
            PluginTable table = PluginAnswer.Read(Page, "Helper").Table;
            string[] Sort(int column, bool isDown) => List(PluginTable.Sort(table.Rows, table.Columns[column], isDown));
            Assert.Equal(new[] { "=Beta", "Alpha", "Gamma" }, Sort(1, false));
            Assert.Equal(new[] { "Alpha", "=Beta", "Gamma" }, Sort(1, true));
            Assert.Equal(new[] { "Gamma", "=Beta", "Alpha" }, Sort(2, false));
            // What is not known stays last, so it never looks like the highest.
            Assert.Equal(new[] { "=Beta", "Gamma", "Alpha" }, Sort(2, true));
        }

        [Theory]
        [InlineData("\"app\":\"Gamma\"", "\"other\":\"Gamma\"", "has no column other")]
        [InlineData("\"key\":\"failed\"", "\"key\":\"app\"", "columns with different keys")]
        [InlineData("\"key\":\"failed\"", "\"key\":\"fa].x[\"", "wrong key")]
        public void Refuses_a_table_that_does_not_fit_together(string from, string to, string problem)
        {
            string page = Page.Replace(from, to);
            Assert.NotEqual(Page, page);
            Assert.Contains(problem, Assert.Throws<PackageException>(() => PluginAnswer.Read(page, "Helper")).Message);
        }

        private const string Charts = "\"charts\":[{\"title\":\"Most\",\"kind\":\"bars\",\"bars\":[{\"title\":\"One\","
            + "\"value\":4,\"tag\":\"behind\"},{\"title\":\"Two\",\"value\":1}]},{\"title\":\"Days\",\"kind\":\"days\","
            + "\"bars\":[{\"title\":\"7\",\"value\":0}]}],\"table\"";

        [Theory]
        [InlineData("\"value\":4", "\"value\":-4", "whole number")]
        [InlineData("\"value\":4", "\"value\":\"4\"", "whole number")]
        [InlineData("\"days\"", "\"pie\"", "must be one of bars, days")]
        [InlineData("[{\"title\":\"7\",\"value\":0}]", "[]", "needs 1 to 31 bars")]
        public void Refuses_a_chart_that_can_not_be_drawn(string from, string to, string problem)
        {
            string page = Page.Replace("\"table\"", Charts);
            Assert.Equal(2, PluginAnswer.Read(page, "Helper").Charts.Count);
            Assert.Contains(from, page);
            Assert.Contains(problem, Assert.Throws<PackageException>(() =>
                PluginAnswer.Read(page.Replace(from, to), "Helper")).Message);
        }

        [Theory]
        [InlineData(",\"value\":null")]
        [InlineData("")]
        public void Draws_no_bar_for_what_nobody_knows(string value)
        {
            string bars = "\"bars\":[{\"title\":\"Jan\"" + value + "},{\"title\":\"Feb\",\"value\":0},"
                + "{\"title\":\"Mar\",\"value\":5}]";
            PluginAnswer page = PluginAnswer.Read(Page.Replace("\"table\"", "\"charts\":[{\"title\":\"A\",\"kind\":"
                + "\"days\"," + bars + "},{\"title\":\"B\"," + bars + "}],\"table\""), "Helper");
            Assert.Null(page.Charts[0].All[0].Value);
            MenuTests.WithWindow(Root, window =>
            {
                var view = new PluginTableView(name => (System.Windows.FrameworkElement)window.FindName(name));
                view.Show(page.Numbers, page.Charts, page.Table);
                foreach (Panel chart in ((Panel)window.FindName("PluginCharts")).Children.OfType<Panel>())
                {
                    ContentControl[] shown = chart.Children.OfType<ContentControl>().ToArray();
                    Assert.Equal(new[] { 0, 1, 1 }, shown.Select(bar =>
                        ((Panel)bar.Content).Children.OfType<Border>().Count()));
                    Assert.Contains(((Panel)shown[0].Content).Children.OfType<TextBlock>(), text =>
                        text.Text == "Not known");
                    Assert.Equal("Jan: Not known", System.Windows.Automation.AutomationProperties.GetName(shown[0]));
                    Assert.Contains(((Panel)shown[1].Content).Children.OfType<TextBlock>(), text => text.Text == "0");
                }
            });
        }

        [Fact]
        public void Draws_charts_whose_bars_choose_rows()
        {
            PluginAnswer page = PluginAnswer.Read(Page.Replace("\"table\"", Charts), "Helper");
            MenuTests.WithWindow(Root, window =>
            {
                T Get<T>(string name) => (T)window.FindName(name);
                var view = new PluginTableView(name => Get<System.Windows.FrameworkElement>(name));
                view.Show(page.Numbers, page.Charts, page.Table);
                var area = Get<Panel>("PluginCharts");
                Panel[] charts = area.Children.OfType<Panel>().ToArray();
                Assert.Equal(2, charts.Length);
                double GetWidth(object bar) => ((Panel)((ContentControl)bar).Content).Children.OfType<Border>()
                    .Single().Width;
                Assert.Equal(4, GetWidth(charts[0].Children[0]) / GetWidth(charts[0].Children[1]));
                var button = (Button)charts[0].Children[0];
                Assert.Equal("One: 4", System.Windows.Automation.AutomationProperties.GetName(button));
                button.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(new[] { "=Beta", "Gamma" }, List(view.Shown));
                Assert.Contains("only for One", Get<TextBlock>("PluginCountText").Text);
                view.Show(page.Numbers, new PluginChart[0], page.Table);
                Assert.Equal(System.Windows.Visibility.Collapsed, area.Visibility);
            });
        }

        [Fact]
        public void Shows_searches_and_saves_the_table_in_the_wizard()
        {
            PluginAnswer page = PluginAnswer.Read(Page, "Helper");
            Assert.True(page.IsLast);
            string file = Path.Combine(Root, "Table.csv");
            MenuTests.WithWindow(Root, window =>
            {
                T Get<T>(string name) => (T)window.FindName(name);
                var view = new PluginTableView(name => Get<System.Windows.FrameworkElement>(name));
                view.Show(page.Numbers, page.Charts, page.Table);
                Assert.Equal(new[] { "=Beta", "Alpha", "Gamma" }, List(view.Shown));
                Button tile = Assert.Single(Get<Panel>("PluginNumbers").Children.OfType<Button>());
                tile.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(new[] { "=Beta", "Gamma" }, List(view.Shown));
                Assert.Contains("2 of 3 shown, only for Behind", Get<TextBlock>("PluginCountText").Text);
                Get<ComboBox>("PluginSortCombo").SelectedIndex = 3;
                Assert.Equal(new[] { "Gamma", "=Beta" }, List(view.Shown));
                view.Export(file);
                Get<Button>("PluginShowAllButton").RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                Get<TextBox>("PluginFindBox").Text = "alph";
                Assert.Equal(new[] { "Alpha" }, List(view.Shown));
                Get<ListView>("PluginTable").SelectedIndex = 0;
                Assert.Equal("More about it", Get<TextBlock>("PluginRowText").Text);
                Assert.StartsWith("Error: Alpha, Version 1.10", Get<ListView>("PluginTable").SelectedItem.ToString());
                view.Show(new PluginNumber[0], new PluginChart[0], null);
                Assert.Equal(System.Windows.Visibility.Collapsed,
                    Get<StackPanel>("PluginTableArea").Visibility);
            });
            byte[] saved = File.ReadAllBytes(file);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, saved.Take(3));
            string[] lines = Encoding.UTF8.GetString(saved).TrimStart('\ufeff').Split('\n');
            Assert.Equal("\"App\",\"Version\",\"Failed\"", lines[0].Trim());
            Assert.Equal("\"Gamma\",\"\",\"9\"", lines[1].Trim());
            // Excel would run it as a formula without the sign in front.
            Assert.Equal("\"'=Beta\",\"1.9\",\"10\"", lines[2].Trim());
        }
    }
}
