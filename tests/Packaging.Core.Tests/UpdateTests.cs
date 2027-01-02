using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Cli;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;
using Packaging.Plugins;
using Xunit;

namespace Packaging.Tests
{
    public class UpdateTests : TemporaryFolder
    {
        private static readonly WrapperFiles Wrapper =
            new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));

        private readonly PackagesFolder packages;

        public UpdateTests() => packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));

        private Source Create(string version, InstallerKind kind = InstallerKind.Nsis, string signer = "Sample")
        {
            string file = Path.Combine(Root, "setup-" + version + ".exe");
            File.WriteAllText(file, "installer " + version + kind);
            var info = new InstallerInfo
            {
                Kind = kind, Path = file, FileName = Path.GetFileName(file),
                Name = Finding.From("Sample App " + version, "test"), Version = Finding.From(version, "test"),
                Publisher = Finding.From("Sample", "test"), Architecture = Finding.From("x64", "test"),
                Signature = new Signature { State = SignatureState.Valid, Signer = signer },
                Sha256 = FileStore.GetHash(file)
            };
            return new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
        }

        private SavedPackage Build(Source source, PackageOptions options = null, SavedPackage madeFrom = null)
        {
            PackagePlan plan = PackagePlan.Create(source, options ?? new PackageOptions());
            new PackageBuilder(packages, Wrapper).Build(source, plan, true, madeFrom);
            return SavedPackage.List(packages).Single();
        }

        [Fact]
        public void Always_looks_for_the_new_version_of_an_app_in_Store_format()
        {
            Source Prepare(string version)
            {
                Source source = Create(version);
                source.Main.StoreApp = "SampleApp";
                source.Main.PreparedUninstall = "-x";
                return source;
            }
            SavedPackage saved = Build(Prepare("1.2.3"));
            Source newer = Prepare("1.3");
            PackageUpdate update = PackageUpdate.Create(saved, newer);
            Assert.Empty(update.Questions);
            Assert.Empty(update.Notes);
            PackagePlan plan = PackagePlan.Create(newer, update.Options);
            Assert.Equal("1.3", (string)plan.Settings["detection"]["minimumVersion"]);
            Assert.Equal(newer.Main.FileName, (string)plan.Settings["steps"][0]["uninstall"]["file"]);
        }

        [Theory]
        [InlineData("", "/uninstall /quiet /norestart", "")]
        [InlineData("/x /q", "/x /q", "/x /q")]
        // The usual ones are no choice, also when somebody enters them.
        [InlineData("/uninstall /quiet /norestart", "/uninstall /quiet /norestart", "")]
        public void Keeps_entered_arguments_that_remove_a_bundle(string entered, string used, string kept)
        {
            Source bundle = Create("1.2.3", kind: InstallerKind.WixBundle);
            bundle.Main.BundleId = "{AAAAAAAA-2222-3333-4444-555555555555}";
            SavedPackage saved = Build(bundle, new PackageOptions { UninstallArguments = entered });
            Assert.Equal(kept, saved.ReadOptions().UninstallArguments);
            PackagePlan again = PackagePlan.Create(bundle, PackageUpdate.Rebuild(saved, bundle));
            Assert.Equal(used, (string)again.Settings["steps"][0]["uninstall"]["arguments"]);
        }

        [Fact]
        public void Leaves_out_uninstall_arguments_when_the_new_installer_is_an_MSI()
        {
            SavedPackage saved = Build(Create("1.2.3"), new PackageOptions { UninstallArguments = "/x" });
            Source newer = Create("1.3", kind: InstallerKind.Msi);
            PackageUpdate update = PackageUpdate.Create(saved, newer);
            Assert.Contains(update.Notes, note => note.Contains("/x are left out"));
            Assert.Null(PackagePlan.Create(newer, update.Options).Settings["steps"][0]["uninstall"]);
        }

        [Theory]
        [InlineData("^Sample App( |$)")]
        [InlineData("")]
        [InlineData("^Sample App Lite$")]
        public void Knows_the_apps_own_name_for_older_versions(string before)
        {
            Source bundle = Create("1.2.3", kind: InstallerKind.WixBundle);
            bundle.Main.BundleId = "{AAAAAAAA-2222-3333-4444-555555555555}";
            bool isOwn = before != "^Sample App Lite$";
            SavedPackage saved = Build(bundle, new PackageOptions
            {
                RemoveOlder = before.Length > 0 ? before : PackageOptions.OwnName
            });
            Assert.Equal(isOwn ? PackageOptions.OwnName : before, saved.ReadOptions().RemoveOlder);
        }

        [Theory]
        [InlineData("^Sample App( |$)", "Sample")]
        [InlineData("^(Sample App( |$)|Other Sample App( [\\d(]|$))", "Other, Inc.")]
        public void Says_when_an_app_is_looked_for_more_strictly_than_before(string before, string publisher)
        {
            Source Prepare(string version)
            {
                Source source = Create(version);
                source.Main.Publisher = Finding.From(publisher, "test");
                return source;
            }
            Source same = Prepare("1.2.3");
            SavedPackage saved = Build(same, new PackageOptions
            {
                InstallArguments = "/S", UninstallName = before, RemoveOlder = PackageOptions.OwnName
            });
            // Entered by a person, it stays and nothing is said.
            Assert.DoesNotContain(PackageUpdate.Create(saved, Prepare("1.3")).Notes, note => note.Contains(before));

            // Suggested by the tool, as in a package from before.
            string file = Directory.GetFiles(packages.Path, "Definition.json", SearchOption.AllDirectories).Single();
            JObject definition = JObject.Parse(File.ReadAllText(file));
            definition["findings"]["uninstall"]["source"] = "the installer's product name";
            File.WriteAllText(file, definition.ToString());
            saved = SavedPackage.List(packages).Single();
            PackageUpdate update = PackageUpdate.Create(saved, Prepare("1.3"));
            Assert.Contains(update.Notes, note => note.Contains(before));
            Assert.Equal(PackageOptions.OwnName, update.Options.RemoveOlder);
            BuildResult result = new PackageBuilder(packages, Wrapper).Rebuild(saved, true);
            Assert.Contains(result.Check.Warnings, warning => warning.Contains(before));

            // The next time it is the same.
            saved = Build(same, PackageUpdate.Rebuild(saved, same));
            Assert.Equal(NamePattern.Suggest("Sample App", publisher), saved.ReadOptions().UninstallName);
            Assert.Equal(PackageOptions.OwnName, saved.ReadOptions().RemoveOlder);
            Assert.Empty(new PackageBuilder(packages, Wrapper).Rebuild(saved, true).Check.Warnings);
        }

        [Fact]
        public void Keeps_the_choices_and_reads_the_rest_again()
        {
            var options = new PackageOptions
            {
                TimeoutMinutes = 7, ShortcutTarget = PackageOptions.FindProgram, UninstallArguments = "/x"
            };
            SavedPackage saved = Build(Create("1.2.3"), options);
            Source newer = Create("1.3");
            PackageUpdate update = PackageUpdate.Create(saved, newer);
            Assert.Empty(update.Questions);
            Assert.Equal(new[] { "Version: 1.2.3 > 1.3", "App: Sample App 1.2.3 > Sample App 1.3" },
                update.Changes.Select(change => change.Name + ": " + change.Before + " > " + change.After));
            // Detection by name finds the old version too.
            Assert.Single(update.Notes);

            SavedPackage built = Build(newer, update.Options);
            Assert.Equal("Sample App 1.3", built.AppName);
            Assert.Equal(7, built.ReadOptions().TimeoutMinutes);
            Assert.Equal("/x", built.ReadOptions().UninstallArguments);
            Assert.False(built.WasChosen("install"));
        }

        /// <summary>Adobe's MSI stays the same for years, and a patch beside it brings each new version.</summary>
        [Fact]
        public void Takes_the_same_MSI_with_a_newer_patch_as_an_update()
        {
            Source source = Create("1.2.3");
            SavedPackage saved = Build(source);
            source.Version = Finding.From("1.2.4", "the patch");
            Assert.DoesNotContain(PackageUpdate.Create(saved, source).Questions, text => text.Contains("already has"));
        }

        [Fact]
        public void Asks_when_something_important_is_different()
        {
            var options = new PackageOptions
            {
                InstallArguments = "/S /log=1.2.3.txt", UninstallName = "^Sample App 1", AppVersion = "1.2.3",
                DetectFile = @"%ProgramFiles%\Sample 1.2.3\app.exe"
            };
            SavedPackage saved = Build(Create("1.2.3"), options);
            Assert.Contains("already has", PackageUpdate.Create(saved, Create("1.2.3")).Questions.First());

            Source other = Create("2.0", InstallerKind.InnoSetup, "Somebody else");
            other.Facts.Architecture = Finding.From("x86", "test");
            string[] expected =
            {
                "by hand", "Another signer", "Another kind", "another platform", "uninstall name", "detects the app",
                "install arguments"
            };
            string all = string.Join(" ", PackageUpdate.Create(saved, other).Questions);
            Assert.All(expected, text => Assert.Contains(text, all));

            SavedPackage plain = Build(Create("1.2.3"));
            Assert.Contains("older", Assert.Single(PackageUpdate.Create(plain, Create("1.0")).Questions));
            Assert.Contains("major", Assert.Single(PackageUpdate.Create(plain, Create("2.0")).Questions));
            Source msi = Create("1.4");
            msi.Main.Kind = InstallerKind.Msi;
            Assert.Contains("is an MSI", Assert.Single(PackageUpdate.Create(plain, msi).Questions));
        }

        [Fact]
        public void Asks_about_a_transform_that_is_not_beside_the_new_msi()
        {
            Source old = Create("1.0", InstallerKind.Msi);
            old.AllTransforms = new[] { "en.mst", "own.mst" };
            var options = new PackageOptions { Transforms = new[] { "OWN.mst", "en.mst" } };
            PackagePlan plan = PackagePlan.Create(old, options);
            Assert.Equal(new[] { "OWN.mst", "en.mst" }, plan.Settings["steps"][0]["transforms"].Values<string>());

            SavedPackage saved = Build(old, options);
            Assert.Equal(options.Transforms, saved.ReadOptions().Transforms);
            Source newer = Create("1.1", InstallerKind.Msi);
            newer.AllTransforms = new[] { "en.mst" };
            PackageUpdate update = PackageUpdate.Create(saved, newer);
            Assert.Contains("OWN.mst", Assert.Single(update.Questions));
            Assert.Equal(new[] { "en.mst" }, update.Options.Transforms);

            options.Transforms = new[] { "no.mst" };
            Assert.Contains("en.mst, own.mst",
                Assert.Throws<PackageException>(() => PackagePlan.Create(old, options)).Message);
            Assert.Throws<PackageException>(() => PackagePlan.Create(Create("1.2"), options));
        }

        [Fact]
        public void Marks_the_files_that_have_to_go_after_the_run()
        {
            Source source = Create("1.0", InstallerKind.Msi);
            source.Folder = Root;
            source.Files = new[] { source.Main.FileName, @"config\Key.txt", "own.mst" };
            source.AllTransforms = new[] { "own.mst" };
            var options = new PackageOptions { RemoveAfterRun = new[] { "config/key.txt" } };
            PackagePlan plan = PackagePlan.Create(source, options);
            JToken entry = Assert.Single(plan.Settings["removeAfterRun"]);
            Assert.Equal(@"Files\config\Key.txt", (string)entry["file"]);
            Assert.Equal(new[] { "Install" }, entry["neededFor"].Values<string>());
            Assert.Contains("Removed after each run", PackageDocs.GetReadme(plan));

            // Uninstall and repair need these too.
            options.Transforms = new[] { "own.mst" };
            foreach (string file in new[] { source.Main.FileName, "own.mst", "other.txt" })
            {
                options.RemoveAfterRun = new[] { file };
                Assert.Throws<PackageException>(() => PackagePlan.Create(source, options));
            }
        }

        [Fact]
        public void Asks_about_a_property_that_the_new_msi_no_longer_has()
        {
            string Write(string version, bool isOld)
            {
                string file = Path.Combine(Root, "sample-" + version + ".msi");
                Dictionary<string, string> properties = Samples.MsiProperties();
                properties["ProductVersion"] = version;
                if (!isOld) { properties.Remove("DESKTOPICON"); }
                Samples.WriteMsi(file, properties,
                    "CREATE TABLE `Feature` (`Feature` CHAR(38) NOT NULL PRIMARY KEY `Feature`)",
                    "INSERT INTO `Feature` (`Feature`) VALUES ('" + (isOld ? "Help" : "Guide") + "')");
                return file;
            }
            var options = new PackageOptions();
            options.Properties["DESKTOPICON"] = "0";
            options.Properties["ADDLOCAL"] = "Help";
            // Neither MSI lists this one, so nothing changed.
            options.Properties["SAMPLELICENSE"] = "1";
            var inspector = new SourceInspector(new Unpacker(null));
            using (Source old = inspector.Inspect(Write("1.2.3", true), ""))
            using (Source newer = inspector.Inspect(Write("1.2.4", false), ""))
            {
                SavedPackage saved = Build(old, options);
                Assert.Empty(MsiChoices.FindUnknown(old.Main.Path, options.Properties).Skip(1));
                Assert.Equal(new[] { "the property DESKTOPICON,", "the part Help in ADDLOCAL," },
                    PackageUpdate.Create(saved, newer).Questions.Select(question =>
                        Regex.Match(question, "the (property|part) .*?,").Value));
            }
        }

        [Fact]
        public void Rebuilds_the_same_package()
        {
            Source source = Create("1.2.3");
            SavedPackage saved = Build(source, new PackageOptions { AppName = "My name", TimeoutMinutes = 9 });
            string before = PackagePlan.Create(source, saved.ReadOptions()).Settings.ToString();

            // Its own file, read again. An MSI out of an EXE would not know the EXE's signer.
            Source own = Create("1.2.3");
            own.Outer.Signature = new Signature { State = SignatureState.NotSigned };
            SavedPackage again = Build(own, PackageUpdate.Rebuild(saved, own), saved);
            Assert.Equal(before, PackagePlan.Create(source, again.ReadOptions()).Settings.ToString());
            Assert.Equal("Sample", again.Signer);
            Assert.True(again.WasChosen("app"));
            Assert.False(again.WasChosen("version"));
        }

        [Theory]
        [InlineData("npp.8.7.1.Installer.x64.exe", "npp.8.10.Installer.x64.exe", true)]
        [InlineData("npp.8.7.1.Installer.x64.exe", "npp.8.10.Installer.x86.exe", false)]
        [InlineData("7z2409-x64.msi", "7z2501-x64.msi", true)]
        [InlineData("chrome64.msi", "chrome64.msi", true)]
        [InlineData("app (1.2).exe", "app (1.3).exe", true)]
        [InlineData("app (1.2).exe", "other (1.3).exe", false)]
        public void Finds_the_same_installer_with_another_version(string old, string found, bool expected)
        {
            Assert.Equal(expected, Regex.IsMatch(found, NewerInstaller.GetPattern(old)));
        }

        [Fact]
        public void Looks_for_newer_installers_in_Intake()
        {
            Source source = Create("1.2.3");
            Build(source);
            string intake = Path.Combine(packages.Path, "Intake");
            Assert.Empty(NewerInstaller.FindAll(packages));
            // The installer that the package already has.
            File.Copy(source.Main.Path, Path.Combine(intake, "setup-1.2.3.exe"));
            FileStore.WriteText(Path.Combine(intake, "Sample", "setup-1.4.exe"), "newer");
            FileStore.WriteText(Path.Combine(intake, "other-1.4.exe"), "other");
            NewerInstaller found = Assert.Single(NewerInstaller.FindAll(packages));
            Assert.Equal("setup-1.4.exe", Path.GetFileName(found.Path));
            Assert.Equal("Sample.App", found.Package.Name);
        }

        [Fact]
        public void Stops_calling_an_installer_newer_once_it_is_in_the_build()
        {
            SavedPackage old = Build(Create("1.2.3"));
            Source next = Create("1.4");
            string waiting = Path.Combine(packages.Path, "Intake", "setup-1.4.exe");
            File.Copy(next.Main.Path, waiting);
            next.Main.Sha256 = FileStore.GetHash(waiting);
            NewerInstaller found = NewerInstaller.FindNewest(packages, old);
            Assert.Equal(waiting, found.Path);

            PackageSummary summary = Assert.Single(PackageOverview.List(packages));
            summary.SetNewer(found);
            Assert.Same(found, summary.Newer);
            Build(next);
            summary = Assert.Single(PackageOverview.List(packages));
            summary.SetNewer(found);
            Assert.Null(summary.Newer);
        }

        /// <summary>A live version without choices, and a newer build that nobody published, with its own.</summary>
        private void BuildLiveAndNewer()
        {
            Build(Create("1.2.3"));
            new PackagePublisher(packages, new PackageChecker(Wrapper)).Publish("Applications", "Sample.App", "");
            Source next = Create("1.3");
            var options = new PackageOptions
            {
                InstallArguments = "/S", UninstallName = "^Sample App", TimeoutMinutes = 33, RefuseWhenOpen = "sample",
                ShortcutTarget = PackageOptions.FindProgram
            };
            new PackageBuilder(packages, Wrapper).Build(next, PackagePlan.Create(next, options), true, null);
        }

        [Fact]
        public void Goes_on_from_the_build_that_is_not_published_yet()
        {
            BuildLiveAndNewer();
            FileStore.WriteText(Path.Combine(packages.Path, "Intake", "setup-1.4.exe"), "newer");
            const string Lost = "The live version 1.2.3-b1 has other choices, which are not used: install "
                + "arguments, uninstall, programs that must be closed, desktop shortcut, time limit.";

            SavedPackage saved = Assert.Single(SavedPackage.ListNewest(packages));
            Assert.Equal("the build of 1.3 in Generated", saved.Origin);
            Assert.Equal(Lost, saved.NotUsed);
            Assert.Equal("1.3", Assert.Single(NewerInstaller.FindAll(packages)).Package.AppVersion);
            Assert.Equal("1.3", Assert.Single(PackageOverview.List(packages)).Latest.AppVersion);
            Assert.Equal("1.3", Assert.Single(Catalog.ListForRebuild(packages)).AppVersion);

            PackageUpdate update = PackageUpdate.Create(saved.ReadAgain(), Create("1.4"));
            Assert.Equal(33, update.Options.TimeoutMinutes);
            Assert.Equal("sample", update.Options.RefuseWhenOpen);
            Assert.Equal(PackageOptions.FindProgram, update.Options.ShortcutTarget);
            Assert.Contains("The choices come from the build of 1.3 in Generated. " + Lost, update.Notes);
        }

        [Fact]
        public void Updates_that_build_on_the_command_line_too()
        {
            BuildLiveAndNewer();
            string installer = Path.Combine(Root, "setup-1.4.exe");
            File.WriteAllText(installer, "newer");
            var output = new StringWriter();
            string[] arguments =
            {
                "update", "Sample.App", installer, "--packages", packages.Path, "--app-version", "1.4",
                "--allow-changes", "--replace"
            };
            CommandLine line = CommandLine.Parse(arguments, Commands.Switches, Commands.ValueOptions);
            int code = new Commands(line, new UserSettings(Root), AppDomain.CurrentDomain.BaseDirectory, output)
                .Find("update")();
            Assert.True(code == 0, output.ToString());
            Assert.Contains("the build of 1.3 in Generated", output.ToString());
            Assert.Contains("1.2.3-b1 has other choices", output.ToString());
            SavedPackage built = Assert.Single(SavedPackage.ListNewest(packages));
            Assert.Equal("1.4", built.AppVersion);
            // The new file has no name in it, so the old one stays, without its version.
            Assert.Equal("Sample App", built.AppName);
            Assert.Equal(33, built.ReadOptions().TimeoutMinutes);
        }

        [Fact]
        public void Says_so_when_somebody_goes_on_from_the_live_version()
        {
            BuildLiveAndNewer();
            SavedPackage live = SavedPackage.List(packages).Single(saved => saved.Published != null);
            Assert.Equal("the live version 1.2.3-b1", live.Origin);
            Assert.StartsWith("The build of 1.3 in Generated has other choices", live.NotUsed);
            // The wizard's list takes a published version from here, so that a past one can be chosen too.
            SavedPackage chosen = Assert.Single(SavedPackage.ListVersions(packages, live.Type, live.Name));
            Assert.Equal(live.NotUsed, chosen.NotUsed);
            Assert.Contains("the live version", PackageUpdate.Create(live, Create("1.4")).Notes.First());

            // The build has nothing to go on from any more.
            string home = packages.GetGenerated("Applications", "Sample.App");
            File.WriteAllText(Path.Combine(home, "Definition.json"), "damaged");
            live = Assert.Single(SavedPackage.ListNewest(packages));
            Assert.Equal("1.2.3", live.AppVersion);
            Assert.Equal("", live.NotUsed);
            Assert.Equal("1.2.3", Assert.Single(PackageOverview.List(packages)).Latest.AppVersion);
        }

        [Fact]
        public void Says_nothing_when_the_live_version_has_the_same_choices()
        {
            string script = Path.Combine(Root, "Set-Sample.ps1");
            FileStore.WriteText(script, "exit 0");
            var options = new PackageOptions { Scripts = new[] { "After install " + script } };
            Build(Create("1.2.3"), options);
            new PackagePublisher(packages, new PackageChecker(Wrapper)).Publish("Applications", "Sample.App", "");
            Source next = Create("1.3");
            var builder = new PackageBuilder(packages, Wrapper);
            builder.Build(next, PackagePlan.Create(next, options), true, null);
            // The same script, but each package has its own copy of it.
            Assert.All(SavedPackage.List(packages), saved => Assert.Equal("", saved.NotUsed));

            FileStore.WriteText(script, "exit 1");
            builder.Build(next, PackagePlan.Create(next, options), true, null);
            Assert.EndsWith("not used: scripts.", Assert.Single(SavedPackage.ListNewest(packages)).NotUsed);
        }

        [Fact]
        public void Says_which_PCs_count_also_without_an_earlier_version()
        {
            string file = Path.Combine(Root, "choices.json");
            new NewPackageChoices(new PackageOptions
            {
                Name = "Sample.App", AppName = "Sample App", UninstallName = "^Sample"
            }).Save(file);
            SavedPackage saved = SavedPackage.Import(file);
            Assert.Equal("", saved.AppVersion);
            Assert.StartsWith("PCs that have an earlier version count as installed",
                Assert.Single(PackageUpdate.Create(saved, Create("2.0")).Notes));
        }

        [Fact]
        public void Corrects_a_version_that_was_read_without_its_dots()
        {
            Source source = Create("8.71");
            // This program has 8.71 as its product version and 8.7.1.0 as its file version.
            File.Copy(typeof(UpdateTests).Assembly.Location, source.Main.Path, true);
            source.Main.Sha256 = FileStore.GetHash(source.Main.Path);
            Assert.Equal("8.7.1", InstallerReader.Read(source.Main.Path).Version.Value);
            SavedPackage saved = Build(source);
            Assert.Equal("8.71", saved.AppVersion);

            PackageUpdate update = PackageUpdate.Create(saved, Create("8.9.9.1"));
            Assert.Empty(update.Questions);
            Assert.StartsWith("PCs that have 8.7.1 count as installed", Assert.Single(update.Notes));
            source.Version = Finding.From("8.7.1", "test");
            Assert.Equal("", PackageUpdate.Rebuild(saved, source).AppVersion);

            // A version that somebody entered stays as it is.
            saved = Build(source, new PackageOptions { AppVersion = "8.71" });
            Assert.Equal("8.71", PackageUpdate.Rebuild(saved, source).AppVersion);
        }

        [Fact]
        public void Updates_what_it_can_and_skips_what_needs_a_look()
        {
            string intake = Path.Combine(packages.Path, "Intake");
            foreach (string name in new[] { "Plain.Good", "Plain.Major" })
            {
                string file = Path.Combine(Root, name + "-1.2.exe");
                File.WriteAllText(file, "installer " + name);
                var options = new PackageOptions
                {
                    Use = PackageUse.Tool, Name = name, AppVersion = "1.2", AppName = name
                };
                new PackageBuilder(packages, Wrapper).BuildPlain(PlainSource.Read(file), options);
                File.WriteAllText(Path.Combine(intake, name + "-1.3.exe"), "newer " + name);
            }
            new PackagePublisher(packages, new PackageChecker(Wrapper)).Publish("Tools", "Plain.Good", "");
            var bulk = new BulkUpdate(packages, Wrapper, null);
            Assert.Equal(new[] { "Plain.Good", "Plain.Major" }, bulk.Find().Select(found => found.Package.Name));

            // These files don't say their version, so somebody has to look.
            UpdateOutcome outcome = bulk.Build(bulk.Find()[0], allowReasons: false, replace: false);
            Assert.Null(outcome.Result);
            Assert.NotEmpty(outcome.Reasons);
            // Not published yet, so its build is still there.
            Assert.Contains("already has a build", string.Join(" ", bulk.Check(bulk.Find()[1]).Reasons));
            Assert.Null(bulk.Build(bulk.Find()[1], allowReasons: true, replace: false).Result);
            // Without a version there is nothing to build, and that must not stop the others.
            Assert.NotEmpty(bulk.Build(bulk.Find()[0], allowReasons: true, replace: false).Problem);
        }
    }
}
