using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Packaging.Cli;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;
using Xunit;

namespace Packaging.Tests
{
    public class IntakeTests : TemporaryFolder
    {
        private static readonly WrapperFiles Wrapper =
            new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));

        private readonly PackagesFolder packages;
        private readonly IntakeFiles intake;
        private readonly string downloads;
        private readonly List<string> problems = new List<string>();

        public IntakeTests()
        {
            packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            intake = new IntakeFiles(packages);
            downloads = Path.Combine(Root, "Downloads");
            FileStore.CreateFolder(downloads);
        }

        private void Build(string name, string source)
        {
            var options = new PackageOptions
            {
                Use = PackageUse.Tool, Name = name, AppVersion = "1.0", AppName = name
            };
            new PackageBuilder(packages, Wrapper).BuildPlain(PlainSource.Read(source), options);
        }

        private string[] ListIntake() => FileStore.ListFiles(packages.Intake).ToArray();

        /// <summary>A package, its installer in Intake, another file there, and a newer one in the downloads.</summary>
        private NewerInstaller PrepareUpdate()
        {
            string old = Write(@"Packages\Intake\Sample.App\app-1.0.exe", "old");
            Build("Sample.App", old);
            Write(@"Packages\Intake\Sample.App\readme.txt", "stays");
            Write(@"Packages\Intake\other-1.0.exe", "stays");
            Write(@"Downloads\app-1.1.exe", "new");
            Write(@"Downloads\other-1.1.exe", "nobody has it");
            return Assert.Single(NewerInstaller.FindIn(packages, downloads));
        }

        [Fact]
        public void Swaps_the_older_installer_for_the_newer_and_back()
        {
            NewerInstaller found = PrepareUpdate();
            string[] before = ListIntake();
            NewerInstaller moved = Assert.Single(intake.Replace(new[] { found }));
            Assert.Equal(new[] { "other-1.0.exe", @"Sample.App\app-1.1.exe", @"Sample.App\readme.txt" }, ListIntake());
            Assert.Equal(Path.Combine(packages.Intake, "Sample.App", "app-1.1.exe"), moved.Path);
            Assert.Equal(found.Hash, moved.Hash);
            Assert.True(File.Exists(found.Path));
            // The search in Intake finds the new one, and not the one that made room.
            Assert.Equal(moved.Path, Assert.Single(NewerInstaller.FindAll(packages)).Path);

            IntakeSwap swap = Assert.Single(IntakeSwap.List(packages, problems));
            Assert.Equal(new[] { @"Tools\Sample.App" }, swap.Packages);
            Assert.Equal(new[] { @"Sample.App\app-1.0.exe" }, swap.Old);
            swap.PutBack();
            Assert.Equal(before, ListIntake());
            Assert.Equal("old", FileStore.ReadText(Path.Combine(packages.Intake, "Sample.App", "app-1.0.exe")));
            Assert.Empty(IntakeSwap.List(packages, problems));
            Assert.Contains(FileStore.ListFiles(packages.Replaced), file =>
                file.EndsWith(@"New\Sample.App\app-1.1.exe"));
        }

        [Fact]
        public void Changes_nothing_when_the_copy_fails()
        {
            NewerInstaller found = PrepareUpdate();
            string[] before = ListIntake();
            using (new FileStream(found.Path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.ThrowsAny<IOException>(() => intake.Replace(new[] { found }));
            }
            Assert.Equal(before, ListIntake());
            Assert.Empty(FileStore.ListFolders(packages.Replaced));
        }

        [Fact]
        public void Undoes_a_swap_that_a_crash_left_halfway()
        {
            NewerInstaller found = PrepareUpdate();
            string[] before = ListIntake();
            intake.Replace(new[] { found });
            File.Delete(Path.Combine(packages.Intake, "Sample.App", "app-1.1.exe"));
            Assert.Single(IntakeSwap.List(packages, problems)).PutBack();
            Assert.Equal(before, ListIntake());
        }

        [Fact]
        public void Never_overwrites_when_it_puts_back()
        {
            intake.Replace(new[] { PrepareUpdate() });
            Write(@"Packages\Intake\Sample.App\app-1.0.exe", "somebody put this here");
            string[] before = ListIntake();
            IntakeSwap swap = Assert.Single(IntakeSwap.List(packages, problems));
            Assert.Contains("Intake already has", Assert.Throws<PackageException>(() => swap.PutBack()).Message);
            Assert.Equal(before, ListIntake());
            Assert.Single(IntakeSwap.List(packages, problems));
        }

        [Theory]
        [InlineData(@"..\\..\\app.exe")]
        [InlineData(@"C:\\app.exe")]
        public void Refuses_a_record_that_leads_out_of_the_folder(string added)
        {
            Write(@"Packages\Intake Replaced\1\Swap.json",
                "{ \"by\": \"x\", \"packages\": [], \"old\": [], \"added\": \"" + added + "\" }");
            Write(@"Packages\Intake Replaced\2\Swap.json", "{ \"by\": \"x\", \"packages\": [], \"old\": [], "
                + "\"added\": \"app.exe\" }");
            Write(@"Packages\Intake Replaced\3\Swap.json", "{ cut off");
            // One that can't be used doesn't keep the others from the list.
            Assert.Equal("2", Assert.Single(IntakeSwap.List(packages, problems)).Id);
            Assert.Equal(2, problems.Count);
            Assert.All(problems, problem => Assert.Contains("This file is damaged", problem));
        }

        [Fact]
        public void Leaves_a_file_whose_name_says_too_little()
        {
            Build("Sample.App", Write(@"Packages\Intake\Mine\setup.exe", "old"));
            Write(@"Packages\Intake\Another\setup.exe", "another app");
            Write(@"Downloads\setup.exe", "new");
            intake.Replace(new[] { Assert.Single(NewerInstaller.FindIn(packages, downloads)) });
            Assert.Equal(new[] { @"Another\setup.exe", @"Mine\setup.exe" }, ListIntake());
            Assert.Equal("new", FileStore.ReadText(Path.Combine(packages.Intake, "Mine", "setup.exe")));
        }

        [Fact]
        public void Takes_the_whole_folder_of_a_package_that_was_made_from_one()
        {
            Write(@"Packages\Intake\app-1\app-1.0.exe", "old");
            Write(@"Packages\Intake\app-1\part.cab", "old part");
            string old = Path.Combine(packages.Intake, "app-1");
            Build("Sample.App", old);
            Assert.True(FileStore.FolderExists(Assert.Single(SavedPackage.List(packages)).SourcePath));
            Assert.Equal("app-1.0.exe", Assert.Single(SavedPackage.List(packages)).InstallerFile);

            // Loose in the downloads, everything there would belong to it.
            string loose = Write(@"Downloads\app-1.1.exe", "new");
            NewerInstaller found = Assert.Single(NewerInstaller.FindIn(packages, downloads));
            Assert.Contains("folder of their own", found.Problem);
            Assert.Throws<PackageException>(() => intake.Replace(new[] { found }));
            File.Delete(loose);

            Write(@"Downloads\app-2\app-1.1.exe", "new");
            Write(@"Downloads\app-2\part.cab", "new part");
            NewerInstaller moved = Assert.Single(intake.Replace(NewerInstaller.FindIn(packages, downloads)));
            Assert.Equal(new[] { @"app-2\app-1.1.exe", @"app-2\part.cab" }, ListIntake());
            Assert.Equal(Path.Combine(packages.Intake, "app-2"), moved.Path);
        }

        [Fact]
        public void Uses_the_installer_that_is_in_Intake_already()
        {
            NewerInstaller found = PrepareUpdate();
            string added = intake.Add(found.Path, "Another.App");
            string[] before = ListIntake();
            Assert.False(found.IsInIntake);
            Assert.True(Assert.Single(NewerInstaller.FindIn(packages, downloads)).IsInIntake);
            Assert.Equal(added, Assert.Single(intake.Replace(new[] { found })).Path);
            Assert.Equal(before, ListIntake());
            Assert.Empty(IntakeSwap.List(packages, problems));
        }

        [Fact]
        public void Adds_a_file_or_a_folder_under_the_name_that_was_chosen()
        {
            string file = Write(@"Downloads\setup.exe", "one");
            Write(@"Downloads\big\part\a.cab", "two");
            Assert.Equal(Path.Combine(packages.Intake, "Sample.App", "setup.exe"), intake.Add(file, "Sample.App"));
            intake.Add(Path.Combine(downloads, "big"), "Sample.Big");
            Assert.Equal(new[] { @"Sample.App\setup.exe", @"Sample.Big\part\a.cab" }, ListIntake());
            Assert.True(File.Exists(file));
            var error = Assert.Throws<PackageException>(() => intake.Add(file, "sample.app"));
            Assert.Contains("already has", error.Message);
        }

        [Fact]
        public void Suggests_a_name_for_a_file_and_a_folder()
        {
            Assert.Equal("app-1.2", IntakeFiles.SuggestName(Write("app-1.2.exe", "says nothing")));
            Assert.Equal("Downloads", IntakeFiles.SuggestName(downloads));
            Assert.Equal("gone", IntakeFiles.SuggestName(Path.Combine(Root, "gone.exe")));
            // One of our own programs, which says what it is.
            string own = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "packager.exe");
            Assert.NotEqual("", IntakeFiles.SuggestName(own));
        }

        [Theory]
        [InlineData("")]
        [InlineData("..")]
        [InlineData(@"a\b")]
        [InlineData("a:b")]
        [InlineData("con.app")]
        [InlineData("name.")]
        public void Refuses_a_name_that_is_no_folder(string name) => Assert.NotEmpty(intake.GetNameProblem(name));

        [Fact]
        public void Refuses_folders_that_would_be_wrong_to_copy()
        {
            Assert.Contains("Packages folder is in", intake.GetSourceProblem(Root));
            Assert.Contains("whole drive", intake.GetSourceProblem(Path.GetPathRoot(Root)));
            intake.Add(Write("a.exe"), "New.App");
            Assert.Contains("in Intake already", intake.GetSourceProblem(Path.Combine(packages.Intake, "New.App")));
            Assert.NotEmpty(intake.GetSourceProblem("setup.exe"));
            Assert.NotEmpty(intake.GetSearchProblem(packages.Intake));
            Assert.Empty(intake.GetSearchProblem(downloads));
        }

        private int Run(out string text, params string[] arguments)
        {
            var output = new StringWriter();
            CommandLine line = CommandLine.Parse(new[] { "intake" }.Concat(arguments)
                .Concat(new[] { "--packages", packages.Path }).ToArray(), Commands.Switches, Commands.ValueOptions);
            int code = new Commands(line, new UserSettings(Root), AppDomain.CurrentDomain.BaseDirectory, output)
                .Find("intake")();
            text = output.ToString();
            return code;
        }

        [Fact]
        public void Does_it_all_from_the_command_line()
        {
            PrepareUpdate();
            string[] before = ListIntake();
            Assert.Equal(0, Run(out string found, "find", downloads));
            Assert.Contains("Nothing was changed", found);
            Assert.Equal(before, ListIntake());
            Assert.Throws<PackageException>(() => Run(out _, "find", downloads, "Other.App"));
            Assert.Equal(0, Run(out string copied, "find", downloads, "Sample.App", "--yes"));
            Assert.Contains("copied", copied);
            Assert.Equal(0, Run(out string list, "back"));
            Assert.Equal(0, Run(out string again, "find", downloads, "--yes"));
            Assert.Contains("in Intake already", again);
            string id = Assert.Single(IntakeSwap.List(packages, problems)).Id;
            Assert.Contains("name of a package", Assert.Throws<PackageException>(() =>
                Run(out _, "back", "Other.App")).Message);
            Assert.Contains(id, list);
            Assert.Equal(0, Run(out _, "back", id));
            Assert.Equal(before, ListIntake());
            Assert.Equal(0, Run(out _, "find", downloads, "--yes"));
            Assert.Equal(0, Run(out _, "back", "sample.app"));
            Assert.Equal(before, ListIntake());
            Assert.Equal(0, Run(out _, "add", Path.Combine(downloads, "other-1.1.exe"), "--name", "Other.App"));
            Assert.Throws<UsageException>(() => Run(out _, "add", downloads));
        }

        [Fact]
        public void Deletes_what_a_plugin_prepared_once_it_is_in_Intake()
        {
            string folder = new UserSettings(Root).Prepared.Create();
            string own = Path.Combine(Root, "Own app");
            Directory.CreateDirectory(own);
            foreach (string place in new[] { folder, own }) { File.WriteAllText(Path.Combine(place, "a.msi"), "a"); }
            Assert.Throws<PackageException>(() => Run(out _, "add", folder, "--name", "Wrong:name"));
            Assert.True(Directory.Exists(folder));
            Assert.Equal(0, Run(out _, "add", folder, "--name", "Prepared.App"));
            Assert.False(Directory.Exists(folder));
            Assert.True(File.Exists(Path.Combine(packages.Intake, "Prepared.App", "a.msi")));
            Assert.Equal(0, Run(out _, "add", own, "--name", "Own.App"));
            Assert.True(Directory.Exists(own));
        }

        /// <summary>Adobe's way: the installer never changes, and the version comes from the patch beside it.</summary>
        private static InstallerInfo ReadWithPatch(string file, string folder)
        {
            string patch = Path.Combine(folder, "patch.msp");
            if (folder.Length > 0 && !File.Exists(patch)) { throw new InstallerException("The patch is missing."); }
            return new InstallerInfo
            {
                Path = file, FileName = Path.GetFileName(file), Sha256 = FileStore.GetHash(file),
                Version = Finding.From(folder.Length == 0 ? "0.1" : File.ReadAllText(patch), "test")
            };
        }

        private void WritePatched(string folder, string version)
        {
            Write(folder + @"\setup.exe", "always the same");
            if (version.Length > 0) { Write(folder + @"\patch.msp", version); }
        }

        [Fact]
        public void Replaces_only_folders_with_an_older_patch()
        {
            WritePatched(@"Packages\Intake\Reader 1.0", "1.0");
            Build("Sample.Reader", Path.Combine(packages.Intake, "Reader 1.0"));
            WritePatched(@"Packages\Intake\Reader 3.0", "3.0");
            WritePatched(@"Packages\Intake\Reader broken", "");
            WritePatched(@"Downloads\Reader 0.9", "0.9");
            WritePatched(@"Downloads\Reader 2.0", "2.0");

            NewerInstaller found = NewerInstaller.PickNewest(NewerInstaller.FindIn(packages, downloads, ReadWithPatch));
            Assert.Equal("2.0", found.Version);
            Assert.DoesNotContain(NewerInstaller.FindIn(packages, downloads, ReadWithPatch), entry =>
                entry.Version == "0.9");
            PackageSummary summary = Assert.Single(PackageOverview.List(packages));
            summary.SetNewer(found);
            Assert.Same(found, summary.Newer);

            Assert.Equal(Path.Combine(packages.Intake, "Reader 2.0"),
                Assert.Single(intake.Replace(new[] { found })).Path);
            Assert.Equal(new[] { "Reader 1.0" }, Assert.Single(IntakeSwap.List(packages, problems)).Old);
            Assert.Equal(new[] { "Reader 2.0", "Reader 3.0", "Reader broken" }, FileStore.ListFolders(packages.Intake));
            // The second time it is there already.
            intake.Replace(new[] { found });
            Assert.Single(IntakeSwap.List(packages, problems));
        }
    }
}
