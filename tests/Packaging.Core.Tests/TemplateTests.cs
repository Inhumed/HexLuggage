using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Cli;
using Packaging.Delivery;
using Packaging.Packages;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>Saved choices for new packages.</summary>
    public class TemplateTests : TemporaryFolder
    {
        private static readonly string ToolFolder = AppDomain.CurrentDomain.BaseDirectory;

        private readonly PackagesFolder packages;
        private readonly StringWriter output = new StringWriter();

        public TemplateTests()
        {
            packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
        }

        private int Run(params string[] arguments)
        {
            string[] all = arguments.Concat(new[] { "--packages", packages.Path }).ToArray();
            CommandLine line = CommandLine.Parse(all, Commands.Switches, Commands.ValueOptions);
            return new Commands(line, new UserSettings(Root), ToolFolder, output).Find(arguments[0])();
        }

        private SavedPackage Build(string name, params string[] more)
        {
            string[] arguments =
            {
                "build", Write("setup.exe"), "--name", name, "--app-name", "Sample App", "--install-arguments", "/S",
                "--replace"
            };
            // The first one counts.
            string[] version = { "--app-version", "1.0" };
            Assert.Equal(0, Run(arguments.Concat(more).Concat(version).ToArray()));
            return SavedPackage.List(packages).First(package => package.Name == name && package.Published == null);
        }

        private SavedPackage BuildFull()
        {
            return Build("Sample.First", "--type", "Dependencies", "--refuse-when-app-open", "--wait", "25",
                "--install-after-wait", "--refuse-when-busy", "battery", "--try-again-hours", "6", "--free-space", "0",
                "--stop-for-restart", "--updater", "on", "--updater-reason", "Fixes come faster", "--desktop-shortcut",
                "auto", "--shortcut-for-everyone", "--skip-if-installed", "--remove-older", "auto", "--timeout", "44",
                "--script", "Before install " + Write("Stop-Sample.ps1", "exit 0"),
                // None of these fit another app.
                "--uninstall-name", "^Sample App$", "--detect-file", @"C:\Sample\app.exe", "--refuse-when-open",
                "sample", "--firewall", "Allow in TCP 8080", "--shortcut-name", "Mine", "--uninstall-arguments", "/x");
        }

        private PackageTemplate SaveFull(params string[] without)
        {
            SavedPackage package = BuildFull();
            Publish(package);
            package = SavedPackage.List(packages).Single(saved => saved.Name == package.Name);
            DeliveryChoices choices = DeliveryChoices.Read(packages, package.Type, package.Name);
            choices.Set("owner", "Packaging team");
            choices.Set("assignRequired", "Test PCs");
            choices.Set("description", "About the sample app");
            choices.Save(packages, package.Type, package.Name);
            PackageTemplate.From(packages, package).Without(without).Save(packages, "Office apps", false);
            return PackageTemplate.Find(packages, "office APPS");
        }

        private static string Describe(PackageTemplate template)
        {
            return string.Join("\n", template.Lines.Select(line => line.Key + ": " + line.Value));
        }

        [Fact]
        public void Always_has_the_standard_one()
        {
            var problems = new List<string>();
            PackageTemplate standard = Assert.Single(PackageTemplate.List(packages, problems));
            Assert.Empty(problems);
            Assert.False(standard.IsSaved);
            Assert.Equal("Standard", standard.Name);
            Assert.Equal("Standard", PackageTemplate.GetUsual(packages));
            string[] expected =
            {
                "when-open: Changes nothing while it is open", "wait: 60 minutes", "busy: Goes on",
                "try-again: Every 4 hours, for 7 days", "space: Three times the size of the files",
                "pending-restart: Only a warning in the log", "updater: Turned off, when the tool knows how",
                "shortcut: None", "time-limit: 60 minutes"
            };
            Assert.Equal(expected, Describe(standard).Split('\n'));
        }

        [Fact]
        public void Holds_what_fits_another_app_and_nothing_else()
        {
            string[] expected =
            {
                "type: Dependencies", "when-open: Changes nothing while it is open",
                "wait: 25 minutes, then install anyway", "busy: Battery", "try-again: Every 6 hours, for 7 days",
                "space: Not checked", "pending-restart: Changes nothing", "updater: Stay on. Reason: Fixes come faster",
                "shortcut: On the public desktop", "repair: Not allowed", "already-installed: Changes nothing",
                "older-versions: Removed first", "time-limit: 44 minutes", "scripts: Before install Stop-Sample.ps1",
                "owner: Packaging team", "assignRequired: Test PCs"
            };
            Assert.Equal(expected, Describe(SaveFull()).Split('\n'));
            string home = Path.Combine(packages.Path, "Templates", "Office apps");
            Assert.Equal(new[] { @"Scripts\Stop-Sample.ps1", "Template.json" },
                Directory.GetFiles(home, "*", SearchOption.AllDirectories)
                    .Select(file => file.Substring(home.Length + 1).Replace('/', '\\')).OrderBy(file => file));
            string text = File.ReadAllText(Path.Combine(home, "Template.json"));
            Assert.All(new[] { "Sample App", "Sample.First", "1.0", "app.exe", "8080", "Mine", "About", "setup", "/x" },
                secret => Assert.DoesNotContain(secret, text));
        }

        [Fact]
        public void Gives_a_new_package_the_same_choices()
        {
            SaveFull();
            SavedPackage made = Build("Sample.Second", "--template", "office apps");
            PackageOptions options = made.ReadOptions();
            Assert.Equal("Office apps", made.Template);
            Assert.Equal("Dependencies", made.Type);
            string readme = Path.Combine(packages.GetGenerated(made.Type, made.Name), "Build", made.Name, "README.md");
            Assert.Matches(@"\| Template \| Office apps \|", File.ReadAllText(readme));
            Assert.True(options.Start.WhenAppOpen);
            Assert.Equal(25, options.Start.WaitMinutes);
            Assert.True(options.Start.GoOnAfterWait);
            Assert.Equal("Battery", Assert.Single(options.Start.Busy));
            Assert.Equal(6, options.Start.RetryHours);
            Assert.Equal(0, options.Start.FreeSpaceMB);
            Assert.True(options.Start.StopForRestart);
            Assert.Equal("Fixes come faster", options.Updater.Reason);
            Assert.Equal(PackageOptions.FindProgram, options.ShortcutTarget);
            Assert.True(options.ShortcutForEveryone);
            Assert.Equal("Sample App", options.ShortcutName);
            Assert.True(options.SkipInstalled);
            Assert.Equal(PackageOptions.OwnName, options.RemoveOlder);
            Assert.Equal(44, options.TimeoutMinutes);
            Assert.EndsWith("Stop-Sample.ps1", Assert.Single(options.Scripts));
            Assert.Equal("", options.DetectFile + options.RefuseWhenOpen + options.UninstallArguments);
            Assert.Empty(options.FirewallRules);
        }

        [Fact]
        public void Lets_an_option_count_more()
        {
            SaveFull();
            PackageOptions options = Build("Sample.Second", "--template", "Office apps", "--wait", "5", "--type",
                "Tools", "--updater", "none").ReadOptions();
            Assert.Equal(5, options.Start.WaitMinutes);
            Assert.False(options.Start.GoOnAfterWait);
            Assert.Equal("Tools", options.Type);
            Assert.Equal(UpdaterAnswer.None, options.Updater.Answer);
            Assert.True(options.SkipInstalled);
        }

        [Fact]
        public void Is_a_copy_and_not_a_link()
        {
            SaveFull();
            SavedPackage made = Build("Sample.Second", "--template", "Office apps");
            Directory.Delete(Path.Combine(packages.Path, "Templates", "Office apps"), true);
            Assert.Equal(25, made.ReadAgain().ReadOptions().Start.WaitMinutes);
            Assert.Empty(PackageScript.FindMissing(made.ReadOptions().Scripts));
            Assert.Equal("Office apps", PackageUpdate.KeepChoices(made).Template);
        }

        [Fact]
        public void Leaves_lines_out()
        {
            string lines = Describe(SaveFull("owner", "scripts", "type"));
            Assert.DoesNotContain("owner", lines);
            Assert.DoesNotContain("scripts", lines);
            Assert.DoesNotContain("type", lines);
            Assert.Contains("assignRequired", lines);
            Assert.False(Directory.Exists(Path.Combine(packages.Path, "Templates", "Office apps", "Scripts")));
            Assert.Contains("There is no other in it", Assert.Throws<PackageException>(() =>
                PackageTemplate.Find(packages, "Standard").Without(new[] { "other" })).Message);
        }

        [Fact]
        public void Keeps_the_answers_for_Intune_and_BMC_once_it_is_live()
        {
            SaveFull();
            SavedPackage made = Build("Sample.Second", "--template", "Office apps");
            Assert.Null(DeliveryChoices.Read(packages, made.Type, made.Name).Find("owner"));
            Publish(made);
            DeliveryChoices choices = DeliveryChoices.Read(packages, made.Type, made.Name);
            Assert.Equal("Packaging team", choices.Find("owner"));
            // What somebody enters later stays, also for the next version.
            choices.Set("owner", "");
            choices.Save(packages, made.Type, made.Name);
            Publish(Build("Sample.Second", "--template", "Office apps", "--app-version", "2.0"));
            Assert.Null(DeliveryChoices.Read(packages, made.Type, made.Name).Find("owner"));
            Assert.Equal("Test PCs", DeliveryChoices.Read(packages, made.Type, made.Name).Find("assignRequired"));
        }

        private void Publish(SavedPackage package)
        {
            var checker = new PackageChecker(new WrapperFiles(Path.Combine(ToolFolder, "Package")));
            Assert.Empty(new PackagePublisher(packages, checker).Publish(package.Type, package.Name, "").Warnings);
        }

        [Fact]
        public void Repairs_only_with_an_MSI()
        {
            string script = Write("Set-Sample.ps1", "exit 0");
            Write(@"Packages\Templates\Both\Scripts\Set-Sample.ps1", "exit 0");
            WriteTemplate("Both", "\"repair\": true, \"scripts\": [ \"After repair Set-Sample.ps1\", "
                + "\"After install, repair Set-Sample.ps1\" ]");
            PackageTemplate template = PackageTemplate.Find(packages, "Both");
            var exe = new PackageOptions();
            template.ApplyTo(exe, false, null, key => true);
            Assert.False(exe.AllowRepair);
            Assert.StartsWith("After install ", Assert.Single(exe.Scripts));
            var msi = new PackageOptions();
            template.ApplyTo(msi, true, null, key => true);
            Assert.True(msi.AllowRepair);
            Assert.Equal(2, msi.Scripts.Count);
            Assert.True(File.Exists(script));
        }

        [Fact]
        public void Leaves_out_a_search_that_only_fits_one_app()
        {
            SavedPackage package = Build("Sample.First", "--remove-older", "^Sample App ");
            Assert.Equal("^Sample App ", package.ReadOptions().RemoveOlder);
            PackageTemplate template = PackageTemplate.From(packages, package);
            Assert.DoesNotContain(template.Lines, line => line.Key == "older-versions");
        }

        [Fact]
        public void Asks_about_the_updater_when_the_tool_has_no_rule()
        {
            var options = new PackageOptions();
            PackageTemplate.Find(packages, "Standard").ApplyTo(options, true, null, key => true);
            Assert.Equal(UpdaterAnswer.Unknown, options.Updater.Answer);
            Assert.Equal(60, options.Start.WaitMinutes);
        }

        private void WriteTemplate(string name, string choices, string answers = "", int version = 1)
        {
            Write(@"Packages\Templates\" + name + @"\Template.json", "{ \"schemaVersion\": " + version
                + ", \"choices\": { " + choices + " }, \"answers\": { " + answers + " } }");
        }

        [Theory]
        [InlineData("\"wait\": { \"minutes\": -1, \"thenGoOn\": false }", "", 1, "Enter the minutes")]
        [InlineData("\"wait\": { \"minutes\": 5 }", "", 1, "One of its choices")]
        [InlineData("\"wait\": 5", "", 1, "One of its choices")]
        [InlineData("\"space\": \"much\"", "", 1, "One of its choices")]
        [InlineData("\"time-limit\": 0", "", 1, "The time limit")]
        [InlineData("\"type\": \"Other\"", "", 1, "The type")]
        [InlineData("\"updater\": { \"answer\": \"Maybe\" }", "", 1, "is not known")]
        [InlineData("\"updater\": { \"answer\": \"LeaveOn\" }", "", 1, "Enter why")]
        [InlineData("\"scripts\": [ \"Before install C:\\\\Other\\\\Stop-Sample.ps1\" ]", "", 1, "Its scripts")]
        [InlineData("\"scripts\": [ \"Sometimes Stop-Sample.ps1\" ]", "", 1, "Its scripts")]
        [InlineData("\"detection\": \"x\"", "", 1, "unknown choice detection")]
        [InlineData("", "\"description\": \"x\"", 1, "unknown answer description")]
        [InlineData("", "\"allowUninstall\": \"maybe\"", 1, "Choose one of")]
        [InlineData("", "", 2, "newer version")]
        public void Leaves_out_a_wrong_template_and_says_why(string choices, string answers, int version,
            string expected)
        {
            WriteTemplate("Wrong", choices, answers, version);
            WriteTemplate("Right", "\"repair\": true");
            var problems = new List<string>();
            Assert.Equal(new[] { "Standard", "Right" },
                PackageTemplate.List(packages, problems).Select(template => template.Name));
            Assert.Contains(expected, Assert.Single(problems));
            Assert.Contains(expected, Assert.Throws<PackageException>(() =>
                PackageTemplate.Find(packages, "wrong")).Message);
        }

        [Fact]
        public void Replaces_one_only_when_asked()
        {
            PackageTemplate template = SaveFull();
            Assert.Contains("already a template", Assert.Throws<PackageException>(() =>
                template.Save(packages, "Office apps", false)).Message);
            PackageTemplate.Find(packages, "Standard").Save(packages, "Office apps", true);
            Assert.DoesNotContain("owner", Describe(PackageTemplate.Find(packages, "Office apps")));
            Assert.Equal(new[] { "Office apps" }, Directory.GetDirectories(Path.Combine(packages.Path, "Templates"))
                .Select(Path.GetFileName));
            Assert.Throws<PackageException>(() => template.Save(packages, @"..\Other", false));
        }

        [Fact]
        public void Lets_a_team_change_the_standard_one()
        {
            WriteTemplate("standard", "\"wait\": { \"minutes\": 15, \"thenGoOn\": false }");
            PackageTemplate only = Assert.Single(PackageTemplate.List(packages, new List<string>()));
            Assert.Equal("wait: 15 minutes", Describe(only));
        }

        [Fact]
        public void Works_on_the_command_line()
        {
            BuildFull();
            Assert.Equal(0, Run("template", "save", "Sample.First", "--name", "Office apps", "--leave-out", "scripts"));
            Assert.Equal(0, Run("template", "standard", "office apps"));
            Assert.Equal("Office apps", PackageTemplate.GetUsual(packages));
            output.GetStringBuilder().Clear();
            Assert.Equal(0, Run("template", "list"));
            Assert.Contains("Office apps (new packages in the wizard start with it)", output.ToString());
            Assert.Contains("wait              Wait for a better moment: 25 minutes", output.ToString());
            Assert.DoesNotContain("scripts", output.ToString());
            Assert.Throws<PackageException>(() => Run("template", "standard", "Other"));
            Assert.Throws<UsageException>(() => Run("template", "save", "Sample.First"));
            Assert.Throws<UsageException>(() => Run("template"));
        }

        [Fact]
        public void Finds_a_package_by_its_template()
        {
            SaveFull();
            Build("Sample.Second", "--template", "Office apps");
            var filter = new CatalogFilter { Text = "office" };
            Assert.Equal("Sample.Second", Assert.Single(Catalog.List(packages), filter.Matches).Package.Name);
        }
    }
}
