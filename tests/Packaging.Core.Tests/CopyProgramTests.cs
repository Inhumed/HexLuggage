using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>Programs without an installer, such as the Sysinternals tools. The package copies them.</summary>
    public class CopyProgramTests : TemporaryFolder
    {
        private const string Entry =
            @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Packaging.Sysinternals.SampleTool";

        private static readonly WrapperFiles Wrapper =
            new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));

        private readonly PackagesFolder packages;

        public CopyProgramTests() => packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));

        private Source Create(string version = "2.0", string publisher = "Sysinternals - www.sysinternals.com",
            InstallerKind kind = InstallerKind.Unknown)
        {
            string file = Path.Combine(Root, version, "sample.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "program " + version);
            var info = new InstallerInfo
            {
                Kind = kind, Path = file, FileName = Path.GetFileName(file),
                Name = Finding.From("Sample Tool", "test"), Version = Finding.From(version, "test"),
                Publisher = Finding.From(publisher, "test"), Signature = new Signature(),
                Sha256 = FileStore.GetHash(file)
            };
            return new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
        }

        private static PackageOptions Copy() => new PackageOptions { CopyTo = PackageOptions.SuggestedFolder };

        private SavedPackage Build(Source source, PackageOptions options)
        {
            new PackageBuilder(packages, Wrapper).Build(source, PackagePlan.Create(source, options), true);
            return SavedPackage.List(packages).Single();
        }

        [Fact]
        public void Copies_the_program_and_finds_it_by_its_own_entry()
        {
            PackageOptions options = Copy();
            options.AddToPath = true;
            options.AcceptLicense = true;
            options.ShortcutTarget = PackageOptions.FindProgram;
            options.AlsoDetect = new[] { @"%ProgramFiles%\Sample Tool\more.dll" };
            PackagePlan plan = PackagePlan.Create(Create(), options);

            Assert.Equal("Sysinternals.SampleTool", plan.Name);
            Assert.Equal(new[] { "Main Copy", "After Shortcut" }.Concat(Enumerable.Repeat("After UserSetting", 3)),
                plan.Settings["steps"].Select(step => step["when"] + " " + step["kind"]));
            JToken copy = plan.Settings["steps"][0];
            Assert.Equal(@"sample.exe %ProgramFiles%\Sample Tool True", string.Join(" ", copy["file"],
                copy["folder"], copy["addToPath"]));
            Assert.Equal(@"%ProgramFiles%\Sample Tool\sample.exe", (string)plan.Settings["steps"][1]["target"]);
            Assert.Equal(new[] { "", @"\ldmdump", @"\Portmon" }.Select(tool =>
                    @"Software\Sysinternals" + tool + " EulaAccepted 1"),
                plan.Settings["steps"].Skip(2).Select(step => string.Join(" ", step["key"], step["valueName"],
                    step["value"])));

            JToken rules = plan.Settings["detection"];
            Assert.Equal(Entry + " DisplayVersion 2.0", string.Join(" ", rules[0]["registryKey"],
                rules[0]["valueName"], rules[0]["minimumVersion"]));
            Assert.Equal(new[] { @"%ProgramFiles%\Sample Tool\sample.exe", @"%ProgramFiles%\Sample Tool\more.dll" },
                rules.Skip(1).Select(rule => (string)rule["file"]));

            string readme = PackageDocs.GetReadme(plan);
            Assert.Contains("| 70027 |", readme);
            Assert.Contains("| Copied to |", readme);
            Assert.Contains("for every user of the PC", readme);
            Assert.DoesNotContain("Silent arguments", readme);
        }

        [Fact]
        public void Gets_rules_that_Intune_has_itself()
        {
            JToken detection = PackagePlan.Create(Create(), Copy()).Settings["detection"];
            IntuneDetection found = IntuneDetection.Create(detection, false, "");
            Assert.Equal("", found.Script);
            Assert.Equal(new[] { "registry version greaterThanOrEqual 2.0", "file exists notConfigured " },
                found.Rules.Select(rule => string.Join(" ", rule["type"], rule["operationType"], rule["operator"],
                    rule["comparisonValue"])));
        }

        [Fact]
        public void Reads_the_same_choices_from_the_package_again()
        {
            PackageOptions options = Copy();
            options.CopyTo = @"%ProgramFiles%\Tools\Sample";
            options.AddToPath = true;
            options.AcceptLicense = true;
            options.ShortcutTarget = PackageOptions.FindProgram;
            options.AlsoDetect = new[] { @"%ProgramFiles%\Tools\Sample\more.dll" };
            SavedPackage saved = Build(Create(), options);
            Assert.True(saved.CopiesProgram);
            PackageOptions read = saved.ReadOptions();
            Assert.Equal(options.CopyTo, read.CopyTo);
            Assert.True(read.AddToPath && read.AcceptLicense);
            Assert.Equal(PackageOptions.FindProgram, read.ShortcutTarget);
            Assert.Equal(options.AlsoDetect, read.AlsoDetect);
            Assert.Equal("", read.MinimumVersion);
            Assert.Null(read.InstallArguments);

            // The same choices make the same package.
            read.Name = "";
            Assert.Equal(PackagePlan.Create(Create(), options).Settings.ToString(),
                PackagePlan.Create(Create(), read).Settings.ToString());
        }

        [Fact]
        public void Updates_to_a_newer_version()
        {
            PackageOptions options = Copy();
            options.AcceptLicense = true;
            PackageUpdate update = PackageUpdate.Create(Build(Create(), options), Create("2.1"));
            Assert.Empty(update.Questions);
            SavedPackage built = Build(Create("2.1"), update.Options);
            Assert.Equal("2.1", (string)built.Detection[0]["minimumVersion"]);
            Assert.False(built.WasChosen("copied to"));
            Assert.True(built.ReadOptions().AcceptLicense);

            // The maker may offer an installer from now on. Then copying it would be wrong.
            Source installer = Create("2.2", kind: InstallerKind.Nsis);
            Assert.Contains("is an installer", PackageUpdate.Create(built, installer).Questions.Single());
        }

        [Fact]
        public void Refuses_choices_for_an_installer()
        {
            void Refuses(string expected, Action<PackageOptions> change, Source source = null)
            {
                PackageOptions options = Copy();
                change(options);
                Assert.Contains(expected, Assert.Throws<PackageException>(
                    () => PackagePlan.Create(source ?? Create(), options)).Message);
            }

            Refuses("--install-arguments", options => options.InstallArguments = "/S");
            Refuses("--uninstall-name", options => options.UninstallName = "^Sample Tool");
            Refuses("--uninstall-arguments", options => options.UninstallArguments = "/S");
            Refuses("--detect-file", options => options.DetectFile = @"%ProgramFiles%\Sample Tool\sample.exe");
            Refuses("--allow-repair", options => options.AllowRepair = true);
            Refuses("--property", options => options.Properties["A"] = "1");
            Refuses("version", options => options.AppVersion = "beta");
            Refuses("%ProgramFiles%", options => options.CopyTo = @"%ProgramData%\Sample");
            Refuses("An MSI is an installer", options => { }, Create(kind: InstallerKind.Msi));
            Refuses("Sysinternals", options => options.AcceptLicense = true, Create(publisher: "Sample"));
        }

        [Theory]
        [InlineData(@"%ProgramFiles%\Sample", true)]
        [InlineData(@"%programfiles%\Sample Tools\Sample 2.0", true)]
        [InlineData(@"%ProgramFiles%", false)]
        [InlineData(@"%ProgramFiles%\", false)]
        [InlineData(@"%ProgramFiles%\Sample\", false)]
        [InlineData(@"%ProgramFiles%\..\Sample", false)]
        [InlineData(@"%ProgramFiles%\Sample\..", false)]
        [InlineData(@"%ProgramFiles%\Sample.", false)]
        [InlineData(@"%ProgramFiles(x86)%\Sample", false)]
        [InlineData(@"%ProgramFiles%\%USERNAME%", false)]
        [InlineData(@"D:\Sample", false)]
        [InlineData("", false)]
        public void Takes_only_a_folder_in_Program_Files(string folder, bool isGood)
        {
            Assert.Equal(isGood, ProgramFolder.GetProblem(folder).Length == 0);
        }

        [Theory]
        [InlineData("Sample Tool", @"%ProgramFiles%\Sample Tool")]
        [InlineData("Sample: Tool 100%", @"%ProgramFiles%\Sample Tool 100")]
        [InlineData("Sample/Tool.", @"%ProgramFiles%\Sample Tool")]
        [InlineData("???", "")]
        public void Suggests_a_folder_that_Windows_takes(string appName, string expected)
        {
            Assert.Equal(expected, ProgramFolder.Suggest(appName));
            Assert.Equal(expected.Length > 0, ProgramFolder.GetProblem(expected).Length == 0);
        }

        [Fact]
        public void Turns_the_entries_of_the_wizard_into_the_same_choices()
        {
            var entries = new PackageEntries
            {
                AppName = "Sample Tool", AppVersion = "2.0", Name = "Sysinternals.SampleTool", Copies = true,
                CopyTo = @"%ProgramFiles%\Sample Tool", AddToPath = true, AcceptLicense = true,
                // Entered before the packager chose to copy, so not used.
                InstallArguments = "/S", UninstallName = "^Other", UninstallArguments = "/x", DetectFile = @"C:\a.exe"
            };
            PackageOptions options = entries.ToOptions(Create());
            Assert.Equal(PackageOptions.SuggestedFolder, options.CopyTo);
            Assert.True(options.AddToPath && options.AcceptLicense);
            Assert.Equal("Copy", (string)PackagePlan.Create(Create(), options).Settings["steps"][0]["kind"]);

            // The box for the license is only there for a license that the tool knows.
            Assert.False(entries.ToOptions(Create(publisher: "Sample")).AcceptLicense);
            entries.Copies = false;
            options = entries.ToOptions(Create());
            Assert.Equal("", options.CopyTo);
            Assert.False(options.AddToPath || options.AcceptLicense);
            Assert.Equal("/S", options.InstallArguments);
        }
    }
}
