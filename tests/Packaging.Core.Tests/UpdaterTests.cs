using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Cli;
using Packaging.Installers;
using Packaging.Packages;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>What a package does about the app's own updater.</summary>
    public class UpdaterTests : TemporaryFolder
    {
        private static readonly string ToolFolder = AppDomain.CurrentDomain.BaseDirectory;
        private static readonly WrapperFiles Wrapper = new WrapperFiles(Path.Combine(ToolFolder, "Package"));

        private const string Rule = @"{ ""schemaVersion"": 1, ""name"": ""Sample App"", ""product"": ""^Sample App"",
            ""maker"": ""^Sample"", ""source"": ""https://example.com/updates"", ""note"": ""Sample note."",
            ""values"": [ { ""key"": ""SOFTWARE\\Policies\\Sample\\App"", ""name"": ""Update"", ""value"": 0 } ] }";

        private Source CreateSource(string name = "Sample App 1.2", string publisher = "Sample Inc.",
            string architecture = "")
        {
            string file = Write("setup.exe");
            var info = new InstallerInfo
            {
                Kind = InstallerKind.Nsis, Path = file, FileName = "setup.exe",
                Name = Finding.From(name, "test"), Version = Finding.From("1.2", "test"),
                Publisher = Finding.From(publisher, "test"), Signature = Signature.Read(file),
                Architecture = Finding.From(architecture, "test")
            };
            return new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
        }

        /// <summary>Loads the tool's own rules, and the given one as the team's.</summary>
        private UpdaterRules Load(string rule = null)
        {
            string packages = Path.Combine(Root, "Packages");
            if (rule != null) { Write(@"Packages\Updaters\sample.json", rule); }
            return UpdaterRules.Load(ToolFolder, packages);
        }

        private PackagePlan Plan(UpdaterAnswer answer, string reason = "", bool hasRule = true)
        {
            Source source = CreateSource();
            return PackagePlan.Create(source, new PackageOptions
            {
                Updater = new UpdaterChoice
                {
                    Answer = answer, Reason = reason, Rule = hasRule ? Load(Rule).Find(source, "") : null
                }
            });
        }

        private static JToken FindStep(PackagePlan plan)
        {
            return plan.Settings["steps"].SingleOrDefault(step => (string)step["kind"] == "Updater");
        }

        [Theory]
        [InlineData("Mozilla Firefox (x64 en-US)", "Mozilla", "x64", @"Mozilla\Firefox, DisableAppUpdate = 1")]
        [InlineData("Google Chrome", "Google LLC", "x64",
            @"Google\Update, Update{8A69D345-D564-463C-AFF1-A69D9E530F96} = 0")]
        [InlineData("Adobe Acrobat (64-bit)", "Adobe", "x64", @"Adobe\Adobe Acrobat\DC\FeatureLockDown, bUpdater = 0")]
        [InlineData("Adobe Acrobat DC", "Adobe Systems", "x86",
            @"Adobe\Adobe Acrobat\DC\FeatureLockDown, bUpdater = 0")]
        [InlineData("Adobe Acrobat Reader DC", "Adobe", "x86",
            @"Adobe\Acrobat Reader\DC\FeatureLockDown, bUpdater = 0")]
        [InlineData("Adobe Acrobat Reader", "Adobe", "x64", @"Adobe\Adobe Acrobat\DC\FeatureLockDown, bUpdater = 0")]
        public void Knows_the_values_of_the_maker(string app, string publisher, string architecture, string expected)
        {
            UpdaterRules rules = Load();
            Assert.Empty(rules.Problems);
            UpdaterRule rule = rules.Find(CreateSource(app, publisher, architecture), "");
            Assert.Equal(@"HKLM\SOFTWARE\Policies\" + expected, rule.Describe());
            Assert.StartsWith("https://", rule.Source);
            Assert.Equal(app == "Google Chrome", rule.OnlyManaged);
        }

        [Theory]
        [InlineData("Sample App", "Sample Inc.", "x64")]
        // The name alone is not enough, because another maker can use it too.
        [InlineData("Google Chrome", "Sample Inc.", "x64")]
        // Without the architecture, nothing says which of the two keys Reader uses.
        [InlineData("Adobe Acrobat Reader", "Adobe", "")]
        [InlineData("Adobe Acrobat 2020", "Adobe", "x86")]
        [InlineData("Adobe Acrobat Reader 2020", "Adobe", "x86")]
        [InlineData("Adobe Acrobat XI Pro", "Adobe", "x86")]
        public void Knows_no_values_for_another_app(string app, string publisher, string architecture)
        {
            Assert.Null(Load().Find(CreateSource(app, publisher, architecture), ""));
        }

        [Fact]
        public void Prefers_the_rule_of_the_team_and_the_name_that_was_entered()
        {
            UpdaterRules rules = Load(Rule.Replace("^Sample App", "^Google Chrome").Replace("^Sample", "^Google"));
            Assert.Equal("Sample App", rules.Find(CreateSource("Google Chrome", "Google LLC"), "").Name);
            Assert.Equal("Sample App", rules.Find(CreateSource("Setup", "Google LLC"), "Google Chrome").Name);
        }

        [Theory]
        [InlineData("\"schemaVersion\": 1", "\"schemaVersion\": 2", "schemaVersion 1")]
        [InlineData("\"note\"", "\"remark\"", "unknown entry remark")]
        [InlineData("\"^Sample App\"", "\"(\"", "product is not a regular expression")]
        [InlineData("SOFTWARE\\\\Policies\\\\Sample\\\\App", "SOFTWARE\\\\Policies", "a key must look like")]
        [InlineData("SOFTWARE\\\\Policies\\\\Sample\\\\App", "SYSTEM\\\\Policies\\\\Sample", "a key must look like")]
        [InlineData("SOFTWARE\\\\Policies\\\\Sample", "SOFTWARE\\\\Microsoft\\\\Windows", "of Windows itself")]
        [InlineData("\"Update\"", "\"Up|date\"", "the name of a value")]
        [InlineData("\"value\": 0", "\"value\": true", "a text or a whole number")]
        [InlineData("\"value\": 0", "\"value\": -1", "a text or a whole number")]
        [InlineData("\"https://example.com/updates\"", "\"\"", "needs source")]
        public void Leaves_out_a_wrong_rule_and_says_why(string before, string after, string expected)
        {
            Assert.Contains(before, Rule);
            UpdaterRules rules = Load(Rule.Replace(before, after));
            Assert.Contains(expected, Assert.Single(rules.Problems));
            Assert.Contains(@"Updaters\sample.json", rules.Problems[0]);
            Assert.Null(rules.Find(CreateSource(), ""));
            Assert.NotNull(rules.Find(CreateSource("Mozilla Firefox", "Mozilla"), ""));
        }

        [Theory]
        [InlineData(UpdaterAnswer.TurnOff, "TurnOff", "Turned off after each install: HKLM")]
        [InlineData(UpdaterAnswer.Policy, "Check", "Group Policy turns it off. The log says whether it is set: HKLM")]
        public void Puts_the_step_in_the_package(UpdaterAnswer answer, string mode, string expected)
        {
            PackagePlan plan = Plan(answer);
            Assert.Equal("", Wrapper.Check(plan.Settings).Problem);
            JToken step = FindStep(plan);
            Assert.Equal(mode, (string)step["mode"]);
            Assert.Equal("After", (string)step["when"]);
            Assert.Equal(new[] { "Install", "Uninstall" }, step["actions"].Values<string>());
            Assert.Equal(@"SOFTWARE\Policies\Sample\App", (string)step["values"][0]["key"]);
            Assert.Null(step["onlyManaged"]);
            Assert.StartsWith(expected, plan.Findings["own updates"].Value);
            string readme = PackageDocs.GetReadme(plan);
            Assert.Contains("| The app's own updates | " + expected, readme);
            Assert.Contains("| 70021 |", readme);
        }

        [Fact]
        public void Says_that_a_rule_only_works_on_managed_PCs()
        {
            Source source = CreateSource("Google Chrome", "Google LLC");
            PackagePlan plan = PackagePlan.Create(source, new PackageOptions
            {
                Updater = UpdaterChoice.Suggest(Load().Find(source, ""))
            });
            Assert.Equal("", Wrapper.Check(plan.Settings).Problem);
            Assert.True((bool)FindStep(plan)["onlyManaged"]);
            Assert.EndsWith("joined to a domain or managed", plan.Findings["own updates"].Value);
        }

        [Theory]
        [InlineData(UpdaterAnswer.None, "", true, "The app has none")]
        [InlineData(UpdaterAnswer.LeaveOn, "Fixes come faster", true, "Stays on. Reason: Fixes come faster")]
        [InlineData(UpdaterAnswer.Policy, "", false, "Group Policy turns it off")]
        [InlineData(UpdaterAnswer.Unknown, "", true, "Not answered")]
        public void Changes_nothing_for_the_other_answers(UpdaterAnswer answer, string reason, bool hasRule,
            string expected)
        {
            PackagePlan plan = Plan(answer, reason, hasRule);
            Assert.Null(FindStep(plan));
            Assert.Equal(expected, plan.Findings["own updates"].Value);
        }

        [Theory]
        [InlineData(UpdaterAnswer.TurnOff, false, "doesn't know how to turn off")]
        [InlineData(UpdaterAnswer.LeaveOn, true, "Enter why")]
        public void Refuses_an_answer_that_misses_something(UpdaterAnswer answer, bool hasRule, string expected)
        {
            Assert.Contains(expected, Assert.Throws<PackageException>(() => Plan(answer, " ", hasRule)).Message);
        }

        [Theory]
        [InlineData(UpdaterAnswer.TurnOff, "")]
        [InlineData(UpdaterAnswer.Policy, "")]
        [InlineData(UpdaterAnswer.LeaveOn, "Fixes come faster")]
        public void Reads_the_same_answer_from_a_package(UpdaterAnswer answer, string reason)
        {
            PackagePlan plan = Plan(answer, reason);
            UpdaterChoice again = UpdaterChoice.Read(plan.Updater, FindStep(plan));
            Assert.Equal(answer, again.Answer);
            Assert.Equal(reason, again.Reason);
            Assert.True(JToken.DeepEquals(FindStep(plan), again.CreateStep(new[] { "Install", "Uninstall" })));
        }

        [Fact]
        public void Finds_no_answer_in_an_older_package()
        {
            Assert.Equal(UpdaterAnswer.Unknown, UpdaterChoice.Read(null, null).Answer);
        }

        private SavedPackage BuildOnCommandLine(string rule, params string[] more)
        {
            string folder = Path.Combine(Root, "Packages");
            PackagesFolder packages = PackagesFolder.Create(folder);
            if (rule.Length > 0) { Write(@"Packages\Updaters\sample.json", rule); }
            string[] arguments =
            {
                "build", Write("setup.exe"), "--packages", folder, "--name", "Sample.App", "--app-name", "Sample App",
                "--app-version", "1.0", "--install-arguments", "/S", "--replace"
            };
            CommandLine line = CommandLine.Parse(arguments.Concat(more).ToArray(), Commands.Switches,
                Commands.ValueOptions);
            output = new StringWriter();
            Assert.Equal(0, new Commands(line, new UserSettings(Root), ToolFolder, output).Find("build")());
            return Assert.Single(SavedPackage.List(packages));
        }

        private StringWriter output;

        // The test program has no maker, so this rule takes every one.
        private static readonly string AnyMaker = Rule.Replace("^Sample\"", "^\"");

        [Theory]
        [InlineData("off", "", "TurnOff", UpdaterAnswer.TurnOff)]
        [InlineData("policy", "", "Check", UpdaterAnswer.Policy)]
        [InlineData("none", "", null, UpdaterAnswer.None)]
        [InlineData("On", "Fixes come faster", null, UpdaterAnswer.LeaveOn)]
        [InlineData("", "", "TurnOff", UpdaterAnswer.TurnOff)]
        public void Takes_the_answer_on_the_command_line(string answer, string reason, string mode,
            UpdaterAnswer expected)
        {
            string[] more = (answer.Length > 0 ? new[] { "--updater", answer } : new string[0])
                .Concat(reason.Length > 0 ? new[] { "--updater-reason", reason } : new string[0]).ToArray();
            SavedPackage saved = BuildOnCommandLine(AnyMaker, more);
            PackageOptions options = saved.ReadOptions();
            Assert.Equal(expected, options.Updater.Answer);
            Assert.Equal(reason, options.Updater.Reason);
            JToken step = saved.Steps.SingleOrDefault(entry => (string)entry["kind"] == "Updater");
            Assert.Equal(mode, (string)step?["mode"]);
            Assert.Equal(expected == UpdaterAnswer.TurnOff, output.ToString().Contains(UpdaterChoice.Warning));
            Assert.Equal(expected == UpdaterAnswer.TurnOff, output.ToString().Contains("Sample note."));
        }

        [Fact]
        public void Asks_when_it_does_not_know_the_app()
        {
            Assert.Equal(UpdaterAnswer.Unknown, BuildOnCommandLine("{}").ReadOptions().Updater.Answer);
            Assert.Contains("doesn't know whether this app updates itself", output.ToString());
            Assert.Contains("A rule for updaters was left out.", output.ToString());
        }

        [Theory]
        [InlineData("--updater needs off, none, policy, on", "--updater", "no")]
        [InlineData("--updater on needs --updater-reason", "--updater", "on")]
        [InlineData("--updater-reason needs --updater on", "--updater-reason", "Sample")]
        [InlineData("--updater-reason needs --updater on", "--updater", "off", "--updater-reason", "Sample")]
        public void Refuses_a_wrong_answer_on_the_command_line(string expected, params string[] more)
        {
            Assert.Equal(expected, Assert.Throws<UsageException>(() => BuildOnCommandLine(AnyMaker, more)).Message);
        }

        [Fact]
        public void Keeps_the_answer_of_the_wizard()
        {
            var choice = new UpdaterChoice { Answer = UpdaterAnswer.LeaveOn, Reason = "Sample" };
            var entries = new PackageEntries { Name = "Sample.App", Updater = choice };
            Assert.Same(choice, entries.ToOptions(CreateSource()).Updater);
        }

        [Fact]
        public void Says_when_two_builds_answer_differently()
        {
            SavedPackage one = BuildOnCommandLine(AnyMaker, "--updater", "policy");
            SavedPackage other = BuildOnCommandLine(AnyMaker, "--updater", "off");
            Assert.Equal("the app's own updates", Assert.Single(OtherChoices.Find(one, other)));
        }
    }
}
