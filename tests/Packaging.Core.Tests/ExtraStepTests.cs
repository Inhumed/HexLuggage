using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>Firewall rules, the packager's own scripts and removing older versions.</summary>
    public class ExtraStepTests : TemporaryFolder
    {
        private static readonly WrapperFiles Wrapper =
            new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));

        private static readonly string[] Actions = { "Install", "Uninstall" };

        private Source Create(string version = "2.0")
        {
            string file = WriteFile("setup-" + version + ".exe");
            var info = new InstallerInfo
            {
                Kind = InstallerKind.Nsis, Path = file, FileName = Path.GetFileName(file),
                Name = Finding.From("Sample App " + version, "test"), Version = Finding.From(version, "test"),
                Publisher = Finding.From("Sample", "test"), Signature = new Signature(),
                Sha256 = FileStore.GetHash(file)
            };
            return new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
        }

        private string WriteFile(string name)
        {
            string path = Path.Combine(Root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "# " + name);
            return path;
        }

        private static JObject Rule(string line)
        {
            var options = new PackageOptions { FirewallRules = new[] { line } };
            var info = new InstallerInfo
            {
                Kind = InstallerKind.Nsis, FileName = "setup.exe", Name = Finding.From("Sample App 2.0", "test"),
                Version = Finding.From("2.0", "test"), Publisher = Finding.From("Sample", "test")
            };
            var source = new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
            return (JObject)PackagePlan.Create(source, options).Settings["steps"].Last["rules"][0];
        }

        [Fact]
        public void Reads_firewall_rules()
        {
            JObject port = Rule("allow in tcp 8080");
            Assert.Equal("Sample App: Allow in TCP 8080", (string)port["name"]);
            Assert.Equal("Inbound Allow TCP 8080", string.Join(" ", port["direction"], port["action"],
                port["protocol"], port["localPort"]));

            JObject both = Rule(@"Block out UDP 80, 443,5000-5010 %ProgramFiles%\Sample App\sample.exe");
            // Windows takes several ports as a list, not as one text.
            Assert.Equal(new[] { "80", "443", "5000-5010" }, both["remotePort"].Values<string>());
            Assert.Equal(@"%ProgramFiles%\Sample App\sample.exe", (string)both["program"]);
            Assert.Null(both["localPort"]);
        }

        [Theory]
        [InlineData("Allow in", "Use Allow or Block")]
        [InlineData("Allow 8080", "Use Allow or Block")]
        [InlineData("Allow in 8080", "Use Allow or Block")]
        [InlineData("Allow in TCP", "full path")]
        [InlineData("Allow in TCP 0", "Ports are")]
        [InlineData("Allow in TCP 90-80", "Ports are")]
        [InlineData("Allow in TCP 80,,81", "Ports are")]
        [InlineData("Allow in TCP 1-2-3", "Ports are")]
        [InlineData("Allow in sample.exe", "full path")]
        [InlineData(@"Allow in %TEMP%\Sample\sample.exe", "%LOCALAPPDATA%")]
        [InlineData(@"Allow in C:\Apps\%APPDATA%\sample.exe", "%LOCALAPPDATA%")]
        public void Says_how_to_fix_a_firewall_rule(string line, string expected)
        {
            Assert.Contains(expected, FirewallRule.GetProblem(new[] { "Allow in TCP 1", line }));
            Assert.Contains(expected, Assert.Throws<PackageException>(() => Rule(line)).Message);
        }

        [Fact]
        public void Refuses_the_same_firewall_rule_twice()
        {
            Assert.Contains("twice", FirewallRule.GetProblem(new[] { "Allow in TCP 80,81", "allow IN tcp 80, 81" }));
        }

        [Fact]
        public void Says_how_to_fix_a_script()
        {
            string good = WriteFile("Set-Sample.ps1");
            string Problem(params string[] lines) => PackageScript.GetProblem(lines, Actions);
            Assert.Equal("", Problem("before install, uninstall " + good, "After uninstall \"" + good + "\""));
            Assert.Contains("Use Before or After", Problem(good));
            Assert.Contains("Use Before or After", Problem("Before install"));
            Assert.Contains("can't repair", Problem("Before install, repair " + good));
            Assert.Contains("no such file", Problem("Before install Set-Sample.ps1"));
            Assert.Contains("no such file", Problem("Before install " + Path.Combine(Root, "no.ps1")));
            Assert.Contains(".ps1", Problem("Before install " + WriteFile("sample.cmd")));
            Assert.Contains("same file name",
                Problem("Before install " + good, "After install " + WriteFile(@"other\set-sample.ps1")));
        }

        [Fact]
        public void Runs_the_steps_in_their_order()
        {
            var options = new PackageOptions
            {
                RemoveOlder = PackageOptions.OwnName, ShortcutTarget = PackageOptions.FindProgram,
                FirewallRules = new[] { "Allow in TCP 8080" },
                Scripts = new[]
                {
                    "After install " + WriteFile("Set-Sample.ps1"), "Before uninstall " + WriteFile("Stop-Sample.ps1")
                }
            };
            PackagePlan plan = PackagePlan.Create(Create(), options);
            Assert.Equal(new[]
            {
                "Before RemoveOldVersions", "Before Script", "Main Exe",
                "After Shortcut", "After Firewall", "After Script"
            }, plan.Settings["steps"].Select(step => step["when"] + " " + step["kind"]));
            Assert.Equal("2.0", (string)plan.Settings["steps"][0]["belowVersion"]);
            Assert.Equal(plan.Settings["steps"][2]["uninstall"]["namePattern"],
                plan.Settings["steps"][0]["namePattern"]);

            string readme = PackageDocs.GetReadme(plan);
            Assert.Contains("| 70020 |", readme);
            Assert.Contains("| 70021 |", readme);
            Assert.Contains("After install Set-Sample.ps1; Before uninstall Stop-Sample.ps1", readme);
            Assert.DoesNotContain(Root, readme);
            Assert.DoesNotContain(Root, plan.Settings.ToString());

            options.RemoveOlder = "(";
            Assert.Contains("--remove-older", Assert.Throws<PackageException>(
                () => PackagePlan.Create(Create(), options)).Message);
            options.RemoveOlder = PackageOptions.OwnName;
            options.AppVersion = "2.0 beta";
            Assert.Contains("older versions", Assert.Throws<PackageException>(
                () => PackagePlan.Create(Create(), options)).Message);
        }

        [Fact]
        public void Adds_firewall_rules_before_the_install_when_asked()
        {
            string[] lines = { "Allow in TCP 8080", @"Block out %ProgramFiles%\Sample\sample.exe" };
            var options = new PackageOptions
            {
                InstallArguments = "/S", FirewallRules = lines, FirewallBeforeInstall = true,
                Scripts = new[] { "Before install " + WriteFile("Stop-Sample.ps1") }
            };
            PackagesFolder packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            Source source = Create();
            PackagePlan plan = PackagePlan.Create(source, options);
            // The uninstall still takes them away at the end.
            Assert.Equal(new[]
            {
                "Before Script Install", "Before Firewall Install", "Main Exe Install Uninstall",
                "After Firewall Uninstall"
            }, plan.Settings["steps"].Select(step => step["when"] + " " + step["kind"] + " "
                + string.Join(" ", step["actions"])));
            Assert.Equal(plan.Settings["steps"][1]["rules"].ToString(), plan.Settings["steps"][3]["rules"].ToString());
            Assert.Contains("added before the install", PackageDocs.GetReadme(plan));

            new PackageBuilder(packages, Wrapper).Build(source, plan, false);
            PackageOptions saved = Assert.Single(SavedPackage.List(packages)).ReadOptions();
            Assert.Equal(lines, saved.FirewallRules);
            Assert.True(saved.FirewallBeforeInstall);
            options.FirewallBeforeInstall = false;
            Assert.DoesNotContain("added before", PackageDocs.GetReadme(PackagePlan.Create(source, options)));
        }

        [Fact]
        public void Points_a_firewall_rule_to_the_users_folder_and_the_version()
        {
            string[] lines = { @"Allow in %LocalAppData%\Sample\bin\{version}\sample.exe" };
            var options = new PackageOptions
            {
                InstallArguments = "/S", FirewallRules = lines, FirewallBeforeInstall = true, ReplaceFirewallRules = true
            };
            Assert.Equal("", FirewallRule.GetProblem(lines));
            PackagesFolder packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            Source source = Create();
            PackagePlan plan = PackagePlan.Create(source, options);
            Assert.Equal("2.0", (string)plan.Settings["version"]);
            Assert.Equal(new[] { true, false },
                plan.Settings["steps"].Where(step => (string)step["kind"] == "Firewall")
                    .Select(step => (bool?)step["replaceOthers"] == true));
            Assert.Contains("{version} is 2.0", PackageDocs.GetReadme(plan));

            new PackageBuilder(packages, Wrapper).Build(source, plan, false);
            SavedPackage saved = Assert.Single(SavedPackage.List(packages));
            // The version is not typed in, so an update has nothing to ask about, and the rule keeps its name.
            PackageUpdate update = PackageUpdate.Create(saved, Create("2.1"));
            Assert.Empty(update.Questions);
            Assert.True(update.Options.ReplaceFirewallRules);
            PackagePlan next = PackagePlan.Create(Create("2.1"), update.Options);
            Assert.Equal("2.1", (string)next.Settings["version"]);
            Assert.Equal(plan.Settings["steps"][0]["rules"].ToString(), next.Settings["steps"][0]["rules"].ToString());
        }

        // Each run reports the version, and the log collector shows it.
        [Fact]
        public void Names_the_version_in_a_package_without_extra_steps()
        {
            var options = new PackageOptions { InstallArguments = "/S" };
            Assert.Equal("2.0", (string)PackagePlan.Create(Create(), options).Settings["version"]);
            options.AppVersion = "2.0.1";
            Assert.Equal("2.0.1", (string)PackagePlan.Create(Create(), options).Settings["version"]);
        }

        [Fact]
        public void Keeps_the_scripts_with_the_package()
        {
            string script = WriteFile("Set-Sample.ps1");
            var options = new PackageOptions
            {
                InstallArguments = "/S", Scripts = new[] { "After install " + script }, RemoveOlder = "^Old App$",
                FirewallRules = new[] { @"Allow in %ProgramFiles%\Sample 2.0\sample.exe" }
            };
            PackagesFolder packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            Source source = Create();
            new PackageBuilder(packages, Wrapper).Build(source, PackagePlan.Create(source, options), false);
            // The package no longer needs the packager's own copy.
            File.Delete(script);

            SavedPackage saved = SavedPackage.List(packages).Single();
            Assert.Empty(saved.FindChangedFiles());
            new PackageBuilder(packages, Wrapper).Rebuild(saved, true);
            PackageUpdate update = PackageUpdate.Create(saved, Create("2.1"));
            string about = Assert.Single(update.Questions);
            Assert.Contains("firewall rule has the old version", about);
            Assert.Contains("{version}", about);
            Assert.Equal("^Old App$", update.Options.RemoveOlder);
            string kept = Path.Combine(saved.PackageFolder, @"Scripts\Set-Sample.ps1");
            Assert.EndsWith(kept, Assert.Single(update.Options.Scripts));

            File.AppendAllText(kept, "x");
            Assert.Equal("Set-Sample.ps1", Assert.Single(saved.FindChangedFiles()));
            File.Delete(kept);
            update = PackageUpdate.Create(saved, Create("2.1"));
            Assert.Contains("A script is not there", update.Questions.First());
            Assert.Empty(update.Options.Scripts);
            Assert.EndsWith("Set-Sample.ps1", Assert.Single(update.MissingScripts));

            // The same script from another folder answers it, in the place of the old one.
            string[] added = { "Before install " + WriteFile(@"new\set-sample.ps1") };
            update = PackageUpdate.Create(saved, Create("2.1"), "", added);
            Assert.Empty(update.MissingScripts);
            Assert.DoesNotContain(update.Questions, question => question.Contains("script"));
            Assert.Equal(added, update.Options.Scripts);
        }

        [Fact]
        public void Asks_for_the_scripts_of_imported_choices()
        {
            var options = new PackageOptions
            {
                InstallArguments = "/S", Scripts = new[]
                {
                    "Before install " + WriteFile("First.ps1"), "Before install " + WriteFile("Second.ps1"),
                    "After uninstall " + WriteFile("Third.ps1")
                }
            };
            PackagesFolder packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            Source source = Create();
            new PackageBuilder(packages, Wrapper).Build(source, PackagePlan.Create(source, options), false);
            string file = Path.Combine(Root, "choices.json");
            File.WriteAllText(file, SavedPackage.List(packages).Single().Export());

            SavedPackage imported = SavedPackage.Import(file);
            Assert.Equal(new[] { "Before install First.ps1", "Before install Second.ps1", "After uninstall Third.ps1" },
                PackageUpdate.Create(imported, source).MissingScripts);
            string[] some = { options.Scripts[1], "After install " + WriteFile("Fourth.ps1") };
            PackageUpdate update = PackageUpdate.Create(imported, source, "", some);
            Assert.Equal(new[] { "Before install First.ps1", "After uninstall Third.ps1" }, update.MissingScripts);
            Assert.Equal(some, update.Options.Scripts);
            update = PackageUpdate.Create(imported, source, "", options.Scripts.ToArray());
            Assert.Equal(options.Scripts, update.Options.Scripts);
            Assert.Empty(update.Questions);
        }

        [Fact]
        public void Does_not_drop_a_setting_that_a_line_cannot_hold()
        {
            var rule = new JObject { ["direction"] = "Inbound", ["action"] = "Allow", ["remoteAddress"] = "10.0.0.1" };
            Assert.Throws<PackageException>(() => FirewallRule.Write(rule));
            var step = new JObject { ["file"] = "a.ps1", ["arguments"] = "-Mode Fast" };
            Assert.Throws<PackageException>(() => PackageScript.Write(step, null));
        }
    }
}
