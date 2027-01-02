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
    public class PublishTests : TemporaryFolder
    {
        private const string Type = "Applications";
        private const string Name = "Sample.App";

        private static readonly WrapperFiles Wrapper =
            new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));

        private readonly PackagesFolder packages;
        private readonly PackagePublisher publisher;

        public PublishTests()
        {
            packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            publisher = new PackagePublisher(packages, new PackageChecker(Wrapper));
        }

        private string Home => packages.GetBuilt(Type, Name);
        private string LiveFile => Path.Combine(Home, "Current", Name, "README.md");

        private void Build(string version)
        {
            string file = Path.Combine(Root, "setup.exe");
            File.WriteAllText(file, "installer " + version);
            var info = new InstallerInfo
            {
                Kind = InstallerKind.Nsis, Path = file, FileName = "setup.exe",
                Name = Finding.From("Sample App", "test"), Version = Finding.From(version, "test"),
                Publisher = Finding.From("Sample", "test"), Signature = Signature.Read(file)
            };
            var source = new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
            PackagePlan plan = PackagePlan.Create(source, new PackageOptions());
            Assert.Equal(Name, plan.Name);
            new PackageBuilder(packages, Wrapper).Build(source, plan, replace: true);
        }

        private string GetLiveVersion()
        {
            Assert.Empty(PackageChecker.CheckFiles(Path.Combine(Home, "Current", Name)).Problems);
            PublishedVersion live = PackageRecord.Open(Home).Live;
            Assert.Equal(live.Fingerprint, FileStore.GetHash(Path.Combine(Home, "Current", Name, "Package.json")));
            Assert.Empty(Directory.GetDirectories(Home, "*.new").Concat(Directory.GetDirectories(Home, "*.old")));
            return live.Id;
        }

        private string GetModule(string name)
        {
            return Path.Combine(packages.GetGenerated(Type, Name), "Build", Name, "Modules", name + ".psm1");
        }

        [Fact]
        public void A_later_version_can_remove_what_any_earlier_one_added()
        {
            Build("1.0");
            Assert.True(File.Exists(GetModule("Packaging.Leftover")));
            Assert.False(File.Exists(GetModule("Packaging.Copy")));
            // As if 1.0 copied a program, removed an app that users have, and had a hidden value.
            File.WriteAllText(GetModule("Packaging.Copy"), "changed since");
            File.WriteAllText(GetModule("Packaging.UserApp"), "");
            File.WriteAllText(GetModule("Packaging.Secrets"), "");

            // From the build in Generated.
            Build("1.0");
            Assert.Contains("function Install-AppFolder", File.ReadAllText(GetModule("Packaging.Copy")));
            Assert.Contains("function Unregister-UserAppRemoval", File.ReadAllText(GetModule("Packaging.UserApp")));
            Assert.False(File.Exists(GetModule("Packaging.Secrets")));
            publisher.Publish(Type, Name, "");

            // From the live version, and then from a past one.
            Build("2.0");
            Assert.True(File.Exists(GetModule("Packaging.Copy")));
            File.Delete(GetModule("Packaging.Copy"));
            FixFileList();
            publisher.Publish(Type, Name, "");
            Build("3.0");
            Assert.True(File.Exists(GetModule("Packaging.Copy")));
        }

        /// <summary>Takes files that are gone out of the list in Package.json.</summary>
        private void FixFileList()
        {
            string package = Path.Combine(packages.GetGenerated(Type, Name), "Build", Name);
            string settings = Path.Combine(package, "Package.json");
            JObject json = JObject.Parse(File.ReadAllText(settings));
            ((JObject)json["files"]).Remove(@"Modules\Packaging.Copy.psm1");
            File.WriteAllText(settings, json.ToString());
        }

        [Fact]
        public void Publishes_keeps_past_versions_and_goes_back()
        {
            Build("1.0");
            PublishResult first = publisher.Publish(Type, Name, "The first");
            Assert.Equal("1.0-b1", first.Version.Id);
            Assert.Empty(first.Warnings);
            Assert.False(Directory.Exists(packages.GetGenerated(Type, Name)));

            Build("2.0");
            publisher.Publish(Type, Name, "");
            Assert.Equal("2.0-b1", GetLiveVersion());

            // The same version again, but not the same files.
            Build("2.0");
            string settings = Path.Combine(packages.GetGenerated(Type, Name), "Build", Name, "Package.json");
            File.AppendAllText(settings, " ");
            Assert.Equal("2.0-b2", publisher.Publish(Type, Name, "").Version.Id);

            publisher.SetStatus(Type, Name, "validated", "");
            PublishResult back = publisher.Rollback(Type, Name, "1.0", "Crashed");
            Assert.Equal("1.0-b1 Published The first", back.Version.Id + " " + back.Version.Status + " "
                + back.Version.Note);
            Assert.Equal("1.0-b1", GetLiveVersion());

            PackageRecord record = PackageRecord.Open(Home);
            Assert.Equal(new[] { "2.0-b2", "2.0-b1", "1.0-b1" }, record.Versions.Select(version => version.Id));
            Assert.Equal("Validated", record.Versions[0].Status);
            Assert.Throws<PackageException>(() => record.Find("2.0"));
            Assert.DoesNotContain(Root.Replace(@"\", @"\\"), FileStore.ReadText(Path.Combine(Home, "Record.json")));
        }

        [Theory]
        [InlineData("archive")]
        [InlineData("copy")]
        [InlineData("set aside")]
        [InlineData("move in")]
        [InlineData("record")]
        public void Keeps_the_live_version_when_a_stage_fails(string stage)
        {
            Build("1.0");
            void Fail(string current)
            {
                if (current == stage) { throw new IOException("Made to fail"); }
            }
            publisher.BeforeStage = Fail;
            Assert.ThrowsAny<Exception>(() => publisher.Publish(Type, Name, ""));
            // Nothing was live before.
            Assert.False(Directory.Exists(Path.Combine(Home, "Current")));
            Assert.Null(PackageRecord.Open(Home));

            publisher.BeforeStage = current => { };
            publisher.Publish(Type, Name, "");
            Build("2.0");
            publisher.BeforeStage = Fail;
            Assert.ThrowsAny<Exception>(() => publisher.Publish(Type, Name, ""));
            Assert.Equal("1.0-b1", GetLiveVersion());
            Assert.Equal(new[] { "1.0-b1" }, FileStore.ListFolders(Path.Combine(Home, "Archive")));

            // The build is still in Generated, so publishing can be tried again.
            publisher.BeforeStage = current => { };
            publisher.Publish(Type, Name, "");
            Assert.Equal("2.0-b1", GetLiveVersion());
        }

        [Fact]
        public void Keeps_the_live_version_when_a_program_has_a_file_open()
        {
            Build("1.0");
            publisher.Publish(Type, Name, "");
            Build("2.0");
            using (new FileStream(LiveFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.Throws<PackageException>(() => publisher.Publish(Type, Name, ""));
            }
            Assert.Equal("1.0-b1", GetLiveVersion());
        }

        [Fact]
        public void Repairs_a_publish_that_was_cut_off()
        {
            Build("1.0");
            publisher.Publish(Type, Name, "");
            string current = Path.Combine(Home, "Current");

            // Cut off before the new version was moved in.
            Directory.Move(current, current + ".old");
            Directory.CreateDirectory(current + ".new");
            publisher.SetStatus(Type, Name, "Validated", "");
            Assert.Equal("1.0-b1", GetLiveVersion());

            // Cut off after the new version was moved in, but before it was recorded.
            Directory.Move(current, current + ".old");
            FileStore.WriteText(Path.Combine(current, Name, "Package.json"), "{}");
            publisher.SetStatus(Type, Name, "Deployed", "");
            Assert.Equal("1.0-b1", GetLiveVersion());

            // Cut off after it was recorded.
            FileStore.WriteText(Path.Combine(current + ".old", Name, "Package.json"), "{}");
            publisher.SetStatus(Type, Name, "Legacy", "");
            Assert.Equal("1.0-b1", GetLiveVersion());
        }

        [Fact]
        public void Says_so_when_the_live_version_cannot_be_put_back_and_repairs_it_the_next_time()
        {
            Build("1.0");
            publisher.Publish(Type, Name, "");
            Build("2.0");
            publisher.BeforeStage = stage =>
            {
                if (stage != "record") { return; }
                // In the way, as an open file would be.
                Directory.CreateDirectory(Path.Combine(Home, "Current.new"));
                throw new IOException("Made to fail");
            };
            PackageException error = Assert.Throws<PackageException>(() => publisher.Publish(Type, Name, ""));
            Assert.Contains("could not be put back", error.Message);

            publisher.BeforeStage = stage => { };
            publisher.SetStatus(Type, Name, "Validated", "");
            Assert.Equal("1.0-b1", GetLiveVersion());
        }

        [Fact]
        public void Gives_the_reason_only_once_when_nothing_was_published()
        {
            Build("1.0");
            publisher.BeforeStage = stage =>
            {
                if (stage == "move in") { throw new UnauthorizedAccessException("A program may have this open."); }
            };
            PackageException error = Assert.Throws<PackageException>(() => publisher.Publish(Type, Name, ""));
            Assert.Equal("Nothing was published, and the live version of " + Name + " is still the same. A program may "
                + "have this open.", error.Message);
        }

        [Fact]
        public void Finishes_a_record_that_an_older_tool_was_writing()
        {
            Build("1.0");
            publisher.Publish(Type, Name, "");
            Build("2.0");
            publisher.Publish(Type, Name, "");
            string record = Path.Combine(Home, "Record.json");
            File.Move(record, record + ".new");
            Build("3.0");
            publisher.Publish(Type, Name, "");
            Assert.Equal(new[] { "3.0-b1", "2.0-b1", "1.0-b1" },
                PackageRecord.Open(Home).Versions.Select(version => version.Id));
        }

        [Fact]
        public void Never_forgets_earlier_versions_without_a_word()
        {
            Build("1.0");
            Assert.Empty(publisher.Publish(Type, Name, "").Warnings);
            string record = Path.Combine(Home, "Record.json");
            File.Delete(record);
            Build("2.0");
            // This can also be a first publish that was cut off, so it goes on.
            Assert.Contains("1.0-b1", Assert.Single(publisher.Publish(Type, Name, "").Warnings));

            File.WriteAllText(record + ".new", "{ cut off");
            File.Delete(record);
            Build("3.0");
            PackageException error = Assert.Throws<PackageException>(() => publisher.Publish(Type, Name, ""));
            Assert.Contains("The record of the earlier versions is missing", error.Message);
            Assert.False(File.Exists(record));
            Assert.True(File.Exists(LiveFile));
        }

        [Theory]
        [InlineData(@"Build\Sample.App\README.md")]
        [InlineData("Definition.json")]
        public void Keeps_the_build_when_a_new_one_cannot_take_its_place(string openFile)
        {
            Build("1.0");
            string home = packages.GetGenerated(Type, Name);
            string definition = Path.Combine(home, "Definition.json");
            string[] before = FileStore.ListFiles(home).ToArray();
            using (new FileStream(Path.Combine(home, openFile), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Exception error = Assert.ThrowsAny<Exception>(() => Build("2.0"));
                Assert.Contains("A program may have this open, or a file in it: ", error.GetBaseException().Message);
            }
            Assert.Equal(before, FileStore.ListFiles(home));
            Assert.Empty(PackageChecker.CheckFiles(Path.Combine(home, "Build", Name)).Problems);
            Assert.Equal("1.0", (string)JObject.Parse(File.ReadAllText(definition))["version"]);
            Build("2.0");
            Assert.Equal("2.0", (string)JObject.Parse(File.ReadAllText(definition))["version"]);
        }

        [Fact]
        public void Refuses_damaged_files_and_repairs_the_live_version()
        {
            Build("1.0");
            string build = Path.Combine(packages.GetGenerated(Type, Name), "Build", Name, "README.md");
            string text = File.ReadAllText(build);
            File.AppendAllText(build, "x");
            Assert.Throws<PackageException>(() => publisher.Publish(Type, Name, ""));
            File.WriteAllText(build, text);
            publisher.Publish(Type, Name, "");

            File.Delete(LiveFile);
            publisher.Rollback(Type, Name, "1.0-b1", "");
            Assert.Equal("1.0-b1", GetLiveVersion());

            File.AppendAllText(Path.Combine(Home, "Archive", "1.0-b1", Name, "README.md"), "x");
            Assert.Throws<PackageException>(() => publisher.Rollback(Type, Name, "1.0-b1", ""));
            Assert.Equal("1.0-b1", GetLiveVersion());
        }

        [Fact]
        public void Lets_one_person_change_a_package_at_a_time()
        {
            Build("1.0");
            using (PackageLock.Publish(Home))
            {
                var error = Assert.Throws<PackageException>(() => publisher.Publish(Type, Name, ""));
                Assert.Contains(Environment.UserName, error.Message);
            }
            publisher.Publish(Type, Name, "");
            Assert.False(File.Exists(Path.Combine(Home, "Package.lock")));
        }

        [Fact]
        public void Only_allows_the_next_statuses()
        {
            Build("1.0");
            Assert.Throws<PackageException>(() => publisher.SetStatus(Type, Name, "Validated", ""));
            publisher.Publish(Type, Name, "");
            Assert.Throws<PackageException>(() => publisher.SetStatus(Type, Name, "Deployed", ""));
            Assert.Equal("Legacy", publisher.SetStatus(Type, Name, "Legacy", "").Status);
        }

        [Fact]
        public void Opens_the_live_and_past_versions()
        {
            Build("1.0");
            publisher.Publish(Type, Name, "");
            Build("2.0");
            publisher.Publish(Type, Name, "");
            Build("3.0");

            Assert.Equal(new[] { "3.0", "2.0" }, SavedPackage.List(packages).Select(saved => saved.AppVersion));
            SavedPackage past = SavedPackage.ListVersions(packages, Type, Name).Last();
            Assert.Equal("1.0 ", past.ReadOptions().AppVersion + " " + past.Problem);
            Assert.False(past.Published.IsLive);
            Assert.True(File.Exists(past.SourcePath));
            Assert.Empty(past.FindChangedFiles());

            File.WriteAllText(Path.Combine(Home, "Record.json"), "{");
            Assert.Contains(SavedPackage.List(packages), saved => saved.Problem.Length > 0);
        }

        [Theory]
        [InlineData("1.2.3", "1.2.3-b1")]
        [InlineData("23.01 (x64)", "23.01-x64-b1")]
        [InlineData(@"..\..\x", "x-b1")]
        [InlineData("", "0-b1")]
        public void Turns_any_version_into_a_folder_name(string version, string expected)
        {
            Assert.Equal(expected, PackageRecord.GetFolderName(version, 1));
        }

        [Theory]
        [InlineData(@"..\Sample.App")]
        [InlineData("Not.There")]
        public void Finds_a_package_by_its_name_only(string name)
        {
            Assert.Throws<PackageException>(() => packages.FindType(packages.GetBuilt, name, ""));
        }
    }
}
