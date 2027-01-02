using Packaging.Installers;
using Packaging.Packages;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    public class WizardTests
    {
        private static Source CreateSource(InstallerKind kind)
        {
            var info = new InstallerInfo
            {
                Kind = kind, FileName = "setup.exe",
                Name = Finding.From("Sample App", "test"),
                Version = Finding.From("1.2.3", "test"),
                Publisher = Finding.From("Sample, Inc.", "test")
            };
            return new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
        }

        [Fact]
        public void Keeps_where_a_value_came_from_when_nobody_changed_it()
        {
            Source source = CreateSource(InstallerKind.Nsis);
            var entries = new PackageEntries
            {
                AppName = "Sample App", AppVersion = "1.2.3", Name = "Sample.App", InstallArguments = "/S",
                UninstallName = NamePattern.Create("Sample App", NameMatch.AnyVersion)
            };
            PackageOptions options = entries.ToOptions(source);
            Assert.Null(options.InstallArguments);
            PackagePlan plan = PackagePlan.Create(source, options);
            Assert.Equal("NSIS", plan.Findings["install"].Source);
            Assert.Equal(Certainty.Suggested, plan.Findings["uninstall"].Certainty);
            Assert.Equal(Certainty.Suggested, plan.Findings["name"].Certainty);
        }

        [Fact]
        public void Uses_what_the_packager_changed()
        {
            Source source = CreateSource(InstallerKind.Unknown);
            var entries = new PackageEntries
            {
                AppName = "Other App", AppVersion = "2.0", Name = "Other.App", InstallArguments = "ignored",
                HasNoArguments = true, UninstallName = "^Other App( |$)", HasShortcut = true, Timeout = "5",
                ShortcutTarget = @"%ProgramFiles%\Other\other.exe", ShortcutOnRequest = true,
                ShortcutName = "Other name"
            };
            PackageOptions options = entries.ToOptions(source);
            PackagePlan plan = PackagePlan.Create(source, options);
            Assert.Equal("", options.InstallArguments);
            Assert.Equal("Other App 2.0", plan.AppName + " " + plan.AppVersion);
            Assert.Equal("^Other App( |$)", (string)plan.Settings["detection"]["namePattern"]);
            Assert.Equal(5, (int)plan.Settings["steps"][0]["timeoutMinutes"]);
            Assert.Equal("Other name", (string)plan.Settings["steps"][1]["name"]);
        }

        [Fact]
        public void Gives_an_MSI_its_properties_and_no_arguments()
        {
            var entries = new PackageEntries { Name = "Sample.App", Properties = "ALLUSERS=1\r\n\r\n TEXT=a=b \r\n" };
            PackageOptions options = entries.ToOptions(CreateSource(InstallerKind.Msi));
            Assert.Null(options.InstallArguments);
            Assert.Equal(2, options.Properties.Count);
            Assert.Equal("a=b", options.Properties["TEXT"]);
        }

        [Theory]
        [InlineData("Adobe Acrobat (64-bit)", "Adobe", true, "", "YES")]
        [InlineData("Adobe Acrobat (64-bit)", "Adobe", false, "", null)]
        [InlineData("Adobe Acrobat (64-bit)", "Adobe", true, "EULA_ACCEPT=NO", "NO")]
        [InlineData("Adobe Acrobat (64-bit)", "Somebody Else", true, "", null)]
        [InlineData("Adobe Photoshop", "Adobe", true, "", null)]
        public void Accepts_the_license_of_Acrobat_only_when_asked(string app, string maker, bool isTicked,
            string typed, string expected)
        {
            Source source = CreateSource(InstallerKind.Msi);
            source.Main.Name = Finding.From(app, "test");
            source.Main.Publisher = Finding.From(maker, "test");
            var entries = new PackageEntries
            {
                Name = "Sample.App", Properties = typed, AcceptMsiLicense = isTicked
            };
            entries.ToOptions(source).Properties.TryGetValue("EULA_ACCEPT", out string answer);
            Assert.Equal(expected, answer);
        }

        [Fact]
        public void Leaves_a_shortcut_out_when_its_box_is_not_checked()
        {
            var entries = new PackageEntries { ShortcutTarget = @"%ProgramFiles%\a.exe", ShortcutOnRequest = true };
            PackageOptions options = entries.ToOptions(CreateSource(InstallerKind.Nsis));
            Assert.Equal("", options.ShortcutTarget);
            Assert.False(options.ShortcutOnRequest);
        }

        [Theory]
        [InlineData(@"%ProgramFiles%\Sample App\sample.exe", true)]
        [InlineData(@"C:\Tools\sample.exe", true)]
        [InlineData(@"%LocalAppData%\Sample\sample.exe", false)]
        [InlineData(@"%ProgramFiles%\", false)]
        [InlineData(@"\\server\share\sample.exe", false)]
        [InlineData("sample.exe", false)]
        [InlineData("", false)]
        public void Checks_a_path_on_the_other_PC(string path, bool isGood)
        {
            Assert.Equal(isGood, DetectionRule.GetFileProblem(path).Length == 0);
        }

        [Theory]
        [InlineData("^Sample App( |$)", true)]
        [InlineData("(", false)]
        [InlineData(@"^(\w+\s?)*$", false)]
        [InlineData(".*", false)]
        [InlineData("", false)]
        public void Refuses_a_pattern_that_would_remove_other_apps(string pattern, bool isGood)
        {
            Assert.Equal(isGood, EntryChecks.GetPatternProblem(pattern, isRequired: true).Length == 0);
        }

        [Fact]
        public void Checks_the_other_entries()
        {
            Assert.Equal("", EntryChecks.GetPatternProblem("", isRequired: false));
            Assert.Equal("", EntryChecks.GetNameProblem("Sample.App"));
            Assert.NotEqual("", EntryChecks.GetNameProblem("Sample App"));
            Assert.NotEqual("", EntryChecks.GetInstallProblem("", hasNoArguments: false));
            Assert.Equal("", EntryChecks.GetInstallProblem("", hasNoArguments: true));
            Assert.Contains("wrong", EntryChecks.GetPropertiesProblem("A=1\r\nwrong"));
            Assert.Contains("MODE", EntryChecks.GetPropertiesProblem("A=1\r\nMode=2"));
            Assert.Equal("", EntryChecks.GetPropertiesProblem("A=1\r\nMODE=a=b"));
            Assert.Equal("", EntryChecks.GetVersionProblem("8.7.1"));
            Assert.NotEqual("", EntryChecks.GetVersionProblem("8"));
            Assert.Equal("", EntryChecks.GetTimeoutProblem("1440"));
            Assert.NotEqual("", EntryChecks.GetTimeoutProblem("0"));
        }
    }
}
