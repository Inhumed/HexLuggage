using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;
using Packaging.Cli;
using Packaging.Packages;
using Packaging.Plugins;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>What a plugin adds to the wizard, and the same through the command line.</summary>
    public class PluginWindowTests : TemporaryFolder
    {
        private readonly PluginTests.TestGuard guard = new PluginTests.TestGuard();
        private readonly PluginStore store;
        private readonly string packages;

        public PluginWindowTests()
        {
            store = new PluginStore(Path.Combine(Root, "Approved"), guard);
            packages = PackagesFolder.Create(Path.Combine(Root, "Packages")).Path;
        }

        private readonly List<string> log = new List<string>();

        private string Make(params string[] actions) => PluginTests.Make(Root, PluginTests.Describe(actions));

        private TimeSpan pluginMinute = TimeSpan.FromMinutes(1);

        private int Run(out string text, params string[] arguments)
        {
            var output = new StringWriter();
            CommandLine line = CommandLine.Parse(new[] { "plugin" }.Concat(arguments).ToArray(), Commands.Switches,
                Commands.ValueOptions);
            var commands = new Commands(line, new UserSettings(Root), Root, output, store)
            {
                WriteLog = (level, entry) => { lock (log) { log.Add(level + " " + entry); } },
                PluginMinute = pluginMinute
            };
            try { return commands.Find("plugin")(); }
            finally { text = output.ToString(); }
        }

        private void Approve(string folder)
        {
            guard.IsAdmin = true;
            Assert.Equal(0, Run(out _, "approve", folder, "--fingerprint", Plugin.Read(folder).GetFingerprint()));
            guard.IsAdmin = false;
        }

        [Fact]
        public async Task Ends_a_plugin_that_takes_too_long_on_the_command_line()
        {
            string folder = Make("tree");
            pluginMinute = TimeSpan.FromSeconds(2);
            string text = "";
            Task<PackageException> ending = Task.Run(() => Assert.Throws<PackageException>(() => Run(out text, "try",
                folder, "tree", "--packages", packages, "--timeout", "3")));
            // Without a limit the plugin would never end, and neither would this test.
            Task first = await Task.WhenAny(ending, Task.Delay(TimeSpan.FromMinutes(1)));
            Assert.True(first == ending, "The plugin still runs.");
            Assert.Contains("not done after 3 minutes", (await ending).Message);
            // The plugin told which program it started. That one may not stay either.
            lock (log) { Assert.Contains(log, entry => entry.Contains("step 1: stopped after ")); }
            int child = int.Parse(text.Trim());
            Assert.DoesNotContain(Process.GetProcesses(), process => process.Id == child);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("1441")]
        public void Takes_no_time_limit_that_makes_no_sense(string minutes)
        {
            Assert.Contains("1 to 1440", Assert.Throws<UsageException>(() => Run(out _, "try", Make("echo"), "echo",
                "--packages", packages, "--timeout", minutes)).Message);
        }

        [Fact]
        public void Adds_items_to_both_menus_until_they_are_turned_off()
        {
            Approve(Make("form"));
            new UserSettings(Root).SetPackagesFolder(packages);
            MenuTests.WithWindow(Root, window =>
            {
                string[] List(string menu) => MenuTests.ListAll(window.Menus.Where(entry => entry.Id == menu))
                    .Select(entry => entry.Label).ToArray();
                Assert.DoesNotContain("Do form", List("Plugins"));
                Assert.Contains("No plugin adds anything here", List("Package"));
                window.LoadPlugins().GetAwaiter().GetResult();
                Assert.Contains("Do form", List("Plugins"));
                Assert.Contains("_Manage plugins", List("Plugins"));
                Assert.Contains("Do form", List("Package"));
                PluginSettings.TurnOn(new UserSettings(Root), PluginTests.Id, false);
                window.LoadPlugins().GetAwaiter().GetResult();
                Assert.DoesNotContain("Do form", List("Plugins"));
            }, store);
        }

        [Fact]
        public void Draws_every_kind_of_field_and_reads_it_back()
        {
            string[] kinds = { "text", "long", "yesno", "choice", "number", "folder", "file" };
            var fields = new JArray(kinds.Select(kind =>
            {
                var field = new JObject { ["key"] = kind, ["title"] = "A_" + kind, ["kind"] = kind };
                if (kind == "choice") { field["choices"] = new JArray("One", "Two"); }
                return field;
            }).Cast<object>().ToArray());
            JObject manifest = PluginTests.Describe("form");
            manifest["settings"] = fields;
            IReadOnlyList<PluginField> asked = PluginManifest.Parse(manifest.ToString()).Settings;
            MenuTests.WithWindow(Root, window =>
            {
                var panel = new StackPanel();
                var form = new PluginForm(panel);
                var values = new Dictionary<string, string>
                {
                    ["text"] = "a", ["long"] = "b", ["yesno"] = "yes", ["choice"] = "Two", ["number"] = "5",
                    ["folder"] = "c", ["file"] = "d"
                };
                form.Show(asked, values);
                Assert.Equal(values, form.Read().ToDictionary(pair => pair.Key, pair => pair.Value));
                form.Show(asked, new Dictionary<string, string>());
                Assert.Equal("no", form.Read()["yesno"]);
                Assert.Equal("One", form.Read()["choice"]);
                form.ShowProblems(new Dictionary<string, string> { ["number"] = "Too low." });
                Assert.Single(panel.Children.OfType<TextBlock>(), block => block.Text == "Error: Too low.");
            });
        }

        [Fact]
        public void Goes_through_a_page_on_the_command_line()
        {
            string folder = Make("form");
            Assert.Equal(0, Run(out string shown, "show", folder));
            Assert.Contains(Plugin.Read(folder).GetFingerprint(), shown);
            string[] run = { "run", PluginTests.Id, "form", "--packages", packages };
            Assert.Throws<PackageException>(() => Run(out _, run));

            Approve(folder);
            Assert.Equal(0, Run(out _, "settings", PluginTests.Id, "--packages", packages, "--set", "mode=fast"));
            Assert.Equal(1, Run(out string missing, run));
            Assert.Contains("fast", missing);
            Assert.Contains("Problem: owner", missing);
            string[] answered = run.Concat(new[] { "--answer", "Owner=IT", "--answer", "typo=x" }).ToArray();
            Assert.Equal(0, Run(out string waiting, answered));
            Assert.Contains("--yes", waiting);
            Assert.Equal(0, Run(out string done, answered.Concat(new[] { "--yes" }).ToArray()));
            Assert.Contains("Info: IT Now", done);
            Assert.Contains("no page asked for typo", done);
            Assert.DoesNotContain("asked for Owner", done);
        }

        [Fact]
        public void Tries_an_unapproved_plugin_only_away_from_the_real_packages()
        {
            string folder = Make("noise");
            Assert.Throws<UsageException>(() => Run(out _, "try", folder, "noise"));
            string[] attempt = { "try", folder, "noise", "--packages", packages };
            Assert.Equal(0, Run(out string text, attempt));
            Assert.Contains("Finished", text);
            new UserSettings(Root).SetPackagesFolder(packages + "\\");
            Assert.Throws<PackageException>(() => Run(out _, attempt));
        }

        [Fact]
        public void Shows_what_is_new_and_when_a_version_number_was_used_twice()
        {
            string folder = Make("form");
            Assert.Equal(0, Run(out string without, "show", folder));
            Assert.Contains("no notes about version 1.0.0", without);
            string notes = Path.Combine(folder, "CHANGELOG.md");
            File.WriteAllText(notes, "# Changes\n\n## 1.1.0, 2020-01-03\n- Newer\n\n## 1.0.0, 2020-01-02\n- Connects to \u001b[2Jexample.com\n\n"
                + "## 0.9.0, 2020-01-01\n- Older\n");
            Assert.Equal(0, Run(out string shown, "show", folder));
            Assert.Contains("- Connects to [2Jexample.com", shown);
            Assert.DoesNotContain("Older", shown);
            Assert.DoesNotContain("Newer", shown);
            Assert.DoesNotContain("other files", shown);

            Approve(folder);
            Assert.Equal(0, Run(out string same, "show", folder));
            Assert.DoesNotContain("other files", same);
            File.AppendAllText(notes, "- Oldest\n");
            Assert.Equal(1, Run(out string reused, "show", folder));
            Assert.Contains("approved version 1.0.0 with other files", reused);
        }

        [Fact]
        public void Writes_what_a_plugin_says_to_the_log_of_the_command_line()
        {
            string folder = Make("noise");
            Assert.Equal(0, Run(out _, "try", folder, "noise", "--packages", packages));
            Assert.Contains("Warning " + PluginTests.Id + ": nobody asked", log);
            Assert.Contains(log, line => line.Contains("ended with success"));
        }

        [Theory]
        [InlineData("look", 0)]
        [InlineData("partly", 1)]
        public void Returns_1_only_when_part_of_it_was_not_done(string action, int code)
        {
            string folder = Make(action);
            Assert.Equal(code, Run(out string text, "try", folder, action, "--packages", packages));
            Assert.Contains("Warning: Almost", text);
        }

        [Fact]
        public void Ends_with_a_page_that_only_shows_a_table()
        {
            string folder = Make("table");
            Assert.Equal(0, Run(out string text, "try", folder, "table", "--packages", packages));
            Assert.Contains("Only this", text);
            Assert.DoesNotContain("--yes", text);
        }

        /// <summary>The plugin that prepares installers. It refuses a file that nobody signed.</summary>
        [Fact]
        public void Starts_the_program_that_prepares_installers()
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins",
                "Packager.PrepareInstaller");
            string file = Path.Combine(Root, "AcroRdrDC.exe");
            File.WriteAllText(file, "nothing");
            string[] attempt = { "try", folder, "prepare", "--packages", packages, "--answer", "file=" + file,
                "--yes" };
            Assert.Equal(1, Run(out string text, attempt));
            Assert.Contains("Problem: file", text);
            Assert.Contains("Nobody signed this file", text);
        }

        [Theory]
        [InlineData("finish", false)]
        [InlineData("neverFinish", true)]
        public void Says_after_Stop_that_a_window_may_still_be_open(string action, bool isLeft)
        {
            Approve(Make(action));
            new UserSettings(Root).SetPackagesFolder(packages);
            MenuTests.WithWindow(Root, window =>
            {
                var progress = (TextBlock)window.FindName("ProgressText");
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                timer.Tick += delegate
                {
                    if (progress.Text != "Waiting") { return; }
                    timer.Stop();
                    ((Button)window.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                };
                MenuTests.Wait(window.Start);
                timer.Start();
                MenuTests.Wait(() => window.StartPlugin(PluginTests.Id, action));
                Assert.Equal("Info: You stopped it", ((TextBlock)window.FindName("MessageHeading")).Text);
                Assert.Equal(isLeft, ((TextBlock)window.FindName("MessageText")).Text.Contains("may still be open"));
            }, store);
        }

        [Fact]
        public void Offers_the_result_of_a_plugin_for_Intake()
        {
            string folder = Path.Combine(Root, "Prepared app");
            PluginAnswer Read(string result, string where) => PluginAnswer.Read(new JObject
            {
                ["type"] = "done", ["result"] = result, ["heading"] = "Ready", ["text"] = "It fits.",
                ["folder"] = where, ["intake"] = "Sample.App 1.0"
            }.ToString(Newtonsoft.Json.Formatting.None), "Helper");
            Assert.Throws<PackageException>(() => Read("success", ""));
            new UserSettings(Root).SetPackagesFolder(packages);
            MenuTests.WithWindow(Root, window =>
            {
                window.ShowForIntake(Read("success", folder));
                Assert.Equal(folder, ((TextBox)window.FindName("IntakeBox")).Text);
                Assert.Equal("Sample.App 1.0", ((TextBox)window.FindName("IntakeNameBox")).Text);
            });
        }

        [Fact]
        public void Asks_for_the_installer_of_a_package_that_a_plugin_read_somewhere_else()
        {
            string file = Path.Combine(Root, "Sample.App.json");
            new NewPackageChoices(new PackageOptions { Name = "Sample.App", Template = "Older tool" }).Save(file);
            PluginAnswer Read(string path, string intake = "") => PluginAnswer.Read(new JObject
            {
                ["type"] = "done", ["result"] = "warning", ["heading"] = "The choices are ready", ["folder"] = Root,
                ["newPackage"] = path, ["intake"] = intake
            }.ToString(Newtonsoft.Json.Formatting.None), "Helper");
            Assert.Throws<PackageException>(() => Read(file, "Sample.App 1.0"));
            new UserSettings(Root).SetPackagesFolder(packages);
            MenuTests.WithWindow(Root, window =>
            {
                MenuTests.Wait(() => window.ShowForNewPackage(Read(file)));
                Assert.Equal("Choose the installer", ((TextBlock)window.FindName("PageTitleText")).Text);
                Assert.Contains("Sample.App", ((TextBlock)window.FindName("UpdateIntro")).Text);
                Assert.Equal("", ((TextBox)window.FindName("UpdateBox")).Text);
                Assert.Equal("Warning: The choices are ready",
                    ((TextBlock)window.FindName("MessageHeading")).Text);

                MenuTests.Wait(() => window.ShowForNewPackage(Read(file + "x")));
                Assert.Contains("can't be used", ((TextBlock)window.FindName("MessageHeading")).Text);
            });
        }
    }
}
