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
    /// <summary>When a package may begin, and when to try again.</summary>
    public class StartTests : TemporaryFolder
    {
        private static readonly WrapperFiles Wrapper =
            new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));

        private Source CreateSource()
        {
            string file = Write("setup.exe");
            var info = new InstallerInfo
            {
                Kind = InstallerKind.Nsis, Path = file, FileName = "setup.exe",
                Name = Finding.From("Sample App 1.2", "test"), Version = Finding.From("1.2", "test"),
                Publisher = Finding.From("Sample Inc.", "test"), Signature = Signature.Read(file)
            };
            return new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
        }

        private PackagePlan Plan(StartConditions start, string openPrograms = "", string copyTo = "")
        {
            return PackagePlan.Create(CreateSource(), new PackageOptions
            {
                Start = start, RefuseWhenOpen = openPrograms, CopyTo = copyTo
            });
        }

        private static StartConditions CreateFull()
        {
            return new StartConditions
            {
                WhenAppOpen = true, WaitMinutes = 30, GoOnAfterWait = true,
                Busy = new[] { StartConditions.Battery, StartConditions.Presentation }, FreeSpaceMB = 700,
                StopForRestart = true, RetryHours = 6, RetryDays = 3
            };
        }

        [Fact]
        public void Checks_space_and_a_restart_without_being_asked()
        {
            PackagePlan plan = Plan(new StartConditions());
            Assert.Null(plan.Settings["wait"]);
            Assert.Null(plan.Settings["refuseWhenAppOpen"]);
            Assert.Equal(500, (int)plan.Settings["checks"]["freeSpaceMB"]);
            Assert.Equal("Warn", (string)plan.Settings["checks"]["pendingRestart"]);
            string readme = PackageDocs.GetReadme(plan);
            Assert.Contains("| 70030 |", readme);
            Assert.DoesNotContain("| 70027 |", readme);
            Assert.DoesNotContain("| 70029 |", readme);
            Assert.DoesNotContain("| 70031 |", readme);
        }

        [Fact]
        public void Puts_every_choice_in_the_package()
        {
            PackagePlan plan = Plan(CreateFull(), "sample");
            Assert.Equal("", Wrapper.Check(plan.Settings).Problem);
            Assert.Equal(NamePattern.Create("Sample App", NameMatch.AnyVersion), (string)plan.Settings["refuseWhenAppOpen"]);
            var wait = (JObject)plan.Settings["wait"];
            Assert.Equal(30, (int)wait["minutes"]);
            Assert.True((bool)wait["thenGoOn"]);
            Assert.Equal(new[] { "Presentation", "Battery" }, wait["busy"].Values<string>());
            Assert.Equal(700, (int)plan.Settings["checks"]["freeSpaceMB"]);
            Assert.Equal("Stop", (string)plan.Settings["checks"]["pendingRestart"]);
            Assert.Equal("Waits up to 30 minutes while this runs: a program in the app's own folder, sample. "
                + "Then it installs anyway", plan.Findings["when open"].Value);
            string readme = PackageDocs.GetReadme(plan);
            Assert.All(new[] { "70027", "70029", "70030", "70031" }, code =>
                Assert.Contains("| " + code + " |", readme));
            Assert.Contains("every 6 hours, with an end date 3 days after the start", readme);
        }

        [Fact]
        public void Carries_the_program_that_sees_a_presentation_only_when_asked()
        {
            string without = Path.Combine(Root, "Without");
            Wrapper.CopyTo(without, new[] { "Packaging.Ready" });
            Assert.Empty(Directory.GetFiles(without, "*.exe", SearchOption.AllDirectories));
            string with = Path.Combine(Root, "With");
            Wrapper.CopyTo(with, new[] { "Packaging.Ready", "Packaging.Presentation" });
            string program = Path.Combine(with, "Modules", "Packaging.Presentation.exe");
            Assert.True(File.Exists(program));
            Assert.True(Wrapper.IsIn(with));
            File.AppendAllText(program, "changed");
            Assert.False(Wrapper.IsIn(with));
        }

        [Fact]
        public void Waits_only_when_there_is_something_to_wait_for()
        {
            var start = new StartConditions { WaitMinutes = 60, GoOnAfterWait = true };
            Assert.Null(Plan(start).Settings["wait"]);
            Assert.Equal(60, (int)Plan(start, "sample").Settings["wait"]["minutes"]);
        }

        [Fact]
        public void Always_looks_in_the_folder_of_a_copied_program()
        {
            JObject settings = Plan(new StartConditions { WhenAppOpen = true, WaitMinutes = 5 }, "",
                PackageOptions.SuggestedFolder).Settings;
            Assert.Null(settings["refuseWhenAppOpen"]);
            Assert.Equal(5, (int)settings["wait"]["minutes"]);
        }

        [Theory]
        [InlineData(0, 500)]
        [InlineData(200, 600)]
        [InlineData(201, 700)]
        public void Suggests_three_times_the_files(int megabytes, int expected)
        {
            string folder = Path.GetDirectoryName(Write(@"files\setup.exe", ""));
            using (FileStream file = File.Create(Path.Combine(folder, "data.bin")))
            {
                file.SetLength(megabytes * 1024L * 1024);
            }
            Source source = CreateSource();
            source.Folder = folder;
            Assert.Equal(expected, StartConditions.SuggestSpace(source));
        }

        [Fact]
        public void Reads_the_same_choices_from_a_package()
        {
            PackagesFolder packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            Source source = CreateSource();
            SavedPackage Build(StartConditions start)
            {
                var plan = PackagePlan.Create(source, new PackageOptions { Start = start });
                new PackageBuilder(packages, Wrapper).Build(source, plan, true);
                return Assert.Single(SavedPackage.List(packages));
            }

            StartConditions full = Build(CreateFull()).ReadOptions().Start;
            Assert.Equal(new object[] { true, 30, true, 700, true, 6, 3 }, new object[]
            {
                full.WhenAppOpen, full.WaitMinutes, full.GoOnAfterWait, full.FreeSpaceMB, full.StopForRestart,
                full.RetryHours, full.RetryDays
            });
            Assert.Equal(new[] { "Presentation", "Battery" }, full.Busy);
            Assert.Equal(0, Build(new StartConditions { FreeSpaceMB = 0 }).ReadOptions().Start.FreeSpaceMB);
            // An update has other files, so the tool suggests the space again.
            Assert.Null(Build(new StartConditions()).ReadOptions().Start.FreeSpaceMB);
        }

        [Fact]
        public void Leaves_a_package_from_before_these_checks_as_it_was()
        {
            StartConditions start = StartConditions.Read(new JObject(), null, false);
            Assert.Equal(0, start.FreeSpaceMB);
            Assert.Equal(0, start.WaitMinutes);
            Assert.False(start.StopForRestart);
        }

        [Theory]
        [InlineData(-1, 500, 4, 7)]
        [InlineData(1381, 500, 24, 7)]
        [InlineData(60, -1, 4, 7)]
        [InlineData(60, 500, 25, 7)]
        [InlineData(60, 500, 4, 0)]
        [InlineData(240, 500, 4, 7)]
        public void Refuses_what_can_not_work(int minutes, int space, int hours, int days)
        {
            Assert.Throws<PackageException>(() => Plan(new StartConditions
            {
                WaitMinutes = minutes, FreeSpaceMB = space, RetryHours = hours, RetryDays = days
            }));
        }

        [Fact]
        public void Says_what_to_enter_in_the_schedule()
        {
            Assert.Equal("Run it while the execution fails, every 4 hours, with an end date 7 days after the start",
                new StartConditions().Schedule);
            Assert.Equal("Run it once", new StartConditions { RetryHours = 0 }.Schedule);
        }

        [Fact]
        public void Keeps_what_the_packager_entered_in_the_wizard()
        {
            Source source = CreateSource();
            StartConditions start = new PackageEntries { Name = "Sample.App" }.ToOptions(source).Start;
            Assert.Null(start.FreeSpaceMB);
            Assert.Equal(4, start.RetryHours);
            Assert.Null(new PackageEntries { FreeSpace = "500" }.ToOptions(source).Start.FreeSpaceMB);
            start = new PackageEntries
            {
                RefuseWhenAppOpen = true, Wait = "15", GoOnAfterWait = true, Busy = new[] { "Microphone" },
                TriesAgain = false, RetryHours = "x", FreeSpace = "0", StopForRestart = true
            }.ToOptions(source).Start;
            Assert.Equal(new object[] { true, 15, true, 0, true, 0 }, new object[]
            {
                start.WhenAppOpen, start.WaitMinutes, start.GoOnAfterWait, start.FreeSpaceMB, start.StopForRestart,
                start.RetryHours
            });
            Assert.Equal("Microphone", Assert.Single(start.Busy));
        }

        [Theory]
        [InlineData("", "500", "4", "7")]
        [InlineData("60", "much", "4", "7")]
        [InlineData("60", "500", "0", "7")]
        [InlineData("240", "500", "4", "7")]
        [InlineData("60", "500", "4", "400")]
        public void Finds_a_wrong_entry(string wait, string space, string hours, string days)
        {
            string[] problems =
            {
                EntryChecks.GetWaitProblem(wait), EntryChecks.GetSpaceProblem(space),
                EntryChecks.GetHoursProblem(hours, wait), EntryChecks.GetDaysProblem(days)
            };
            Assert.Single(problems, problem => problem.Length > 0);
        }

        private JObject BuildOnCommandLine(params string[] more)
        {
            string folder = Path.Combine(Root, "Packages");
            PackagesFolder packages = PackagesFolder.Create(folder);
            string[] arguments =
            {
                "build", Write("setup.exe"), "--packages", folder, "--name", "Sample.App", "--app-name", "Sample App",
                "--app-version", "1.0", "--install-arguments", "/S", "--replace"
            };
            CommandLine line = CommandLine.Parse(arguments.Concat(more).ToArray(), Commands.Switches,
                Commands.ValueOptions);
            Assert.Equal(0, new Commands(line, new UserSettings(Root), AppDomain.CurrentDomain.BaseDirectory,
                new StringWriter()).Find("build")());
            SavedPackage saved = Assert.Single(SavedPackage.List(packages));
            return JObject.Parse(File.ReadAllText(Path.Combine(saved.PackageFolder, "Package.json")));
        }

        [Fact]
        public void Takes_the_choices_on_the_command_line()
        {
            JObject settings = BuildOnCommandLine("--refuse-when-app-open", "--refuse-when-busy", "microphone",
                "--refuse-when-busy", "battery", "--wait", "20", "--install-after-wait", "--free-space", "0",
                "--stop-for-restart", "--try-again-hours", "0");
            Assert.NotNull(settings["refuseWhenAppOpen"]);
            Assert.Equal(20, (int)settings["wait"]["minutes"]);
            Assert.True((bool)settings["wait"]["thenGoOn"]);
            Assert.Equal(new[] { "Microphone", "Battery" }, settings["wait"]["busy"].Values<string>());
            Assert.Null(settings["checks"]["freeSpaceMB"]);
            Assert.Equal("Stop", (string)settings["checks"]["pendingRestart"]);
        }

        [Theory]
        [InlineData("--wait", "20")]
        [InlineData("--refuse-when-app-open", "--install-after-wait")]
        [InlineData("--refuse-when-busy", "music")]
        [InlineData("--free-space", "much")]
        public void Refuses_a_wrong_choice_on_the_command_line(params string[] more)
        {
            Assert.Throws<UsageException>(() => BuildOnCommandLine(more));
        }
    }
}
