using System;
using System.IO;
using System.Linq;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;
using Xunit;

namespace Packaging.Tests
{
    public class PlainPackageTests : TemporaryFolder
    {
        private const string Name = "Sample.Scripts";

        private readonly PackagesFolder packages;
        private readonly PackageBuilder builder;
        private readonly PackagePublisher publisher;

        public PlainPackageTests()
        {
            packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            var wrapper = new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));
            builder = new PackageBuilder(packages, wrapper);
            publisher = new PackagePublisher(packages, new PackageChecker(wrapper));
        }

        private string WriteScript(string name, string text)
        {
            string path = Path.Combine(Root, "My scripts", name);
            FileStore.WriteText(path, text);
            return path;
        }

        private static PackageOptions Options(PackageUse use, string version = "1.0")
        {
            return new PackageOptions { Use = use, Name = Name, AppVersion = version, Replace = true };
        }

        [Fact]
        public void Keeps_the_files_exactly_as_they_are()
        {
            // Not our settings file: other programs have one of this name too.
            WriteScript("Package.json", "{ not ours");
            WriteScript(Path.Combine("Modules", "a.psm1"), "a");
            string folder = Path.GetDirectoryName(WriteScript("Deploy.ps1", "deploy"));
            builder.BuildPlain(PlainSource.Read(folder), Options(PackageUse.Plain));
            PublishResult result = publisher.Publish("Applications", Name, "");
            Assert.Equal("1.0-b1", result.Version.Id);
            Assert.Equal(FileStore.ListFiles(folder), FileStore.ListFiles(result.PackageFolder));

            SavedPackage saved = SavedPackage.List(packages).Single();
            Assert.Equal("", saved.Problem);
            Assert.Equal(PackageUse.Plain, saved.Use);
            Assert.Equal("My scripts", saved.AppName);
            Assert.Empty(saved.FindChangedFiles());
            Assert.Equal(PackageUse.Plain, saved.ReadOptions().Use);

            WriteScript("Deploy.ps1", "changed");
            builder.BuildPlain(PlainSource.Read(folder), Options(PackageUse.Plain, "2.0"));
            publisher.Publish("Applications", Name, "");
            result = publisher.Rollback("Applications", Name, "1.0", "");
            Assert.Equal("deploy", File.ReadAllText(Path.Combine(result.PackageFolder, "Deploy.ps1")));
        }

        [Fact]
        public void Notices_a_changed_file()
        {
            string script = WriteScript("Deploy.ps1", "deploy");
            BuildResult built = builder.BuildPlain(PlainSource.Read(script), Options(PackageUse.Plain));
            File.WriteAllText(Path.Combine(built.PackageFolder, "Deploy.ps1"), "changed");
            Assert.Contains("Changed after it was built",
                Assert.Throws<PackageException>(() => publisher.Publish("Applications", Name, "")).Message);

            builder.BuildPlain(PlainSource.Read(script), Options(PackageUse.Plain));
            publisher.Publish("Applications", Name, "");
            string archived = Path.Combine(packages.GetBuilt("Applications", Name), "Archive", "1.0-b1", Name);
            File.WriteAllText(Path.Combine(archived, "extra.txt"), "extra");
            Assert.Throws<PackageException>(() => publisher.Rollback("Applications", Name, "1.0", ""));
        }

        [Fact]
        public void Repairs_an_interrupted_publish()
        {
            string script = WriteScript("Deploy.ps1", "deploy");
            builder.BuildPlain(PlainSource.Read(script), Options(PackageUse.Plain));
            string live = publisher.Publish("Applications", Name, "").PackageFolder;
            // The PC lost power after the new version was put in place, but before it was written down.
            string current = Path.GetDirectoryName(live);
            FileStore.MoveFolder(current, current + ".old");
            FileStore.WriteText(Path.Combine(live, "Deploy.ps1"), "half");
            publisher.SetStatus("Applications", Name, "Validated", "");
            Assert.Equal("deploy", File.ReadAllText(Path.Combine(live, "Deploy.ps1")));
            Assert.False(Directory.Exists(current + ".old"));
        }

        [Fact]
        public void Puts_a_tool_under_Tools_and_never_deploys_it()
        {
            string program = WriteScript("tool.exe", "tool");
            builder.BuildPlain(PlainSource.Read(program), Options(PackageUse.Tool));
            publisher.Publish("Tools", Name, "");
            publisher.SetStatus("Tools", Name, "Validated", "");
            Assert.DoesNotContain("Deployed", Assert.Throws<PackageException>(() =>
                publisher.SetStatus("Tools", Name, "Deployed", "")).Message);
        }

        [Fact]
        public void Asks_for_what_the_files_do_not_say()
        {
            string script = WriteScript("Deploy.ps1", "deploy");
            PackageOptions options = Options(PackageUse.Plain, "");
            Assert.Contains("--app-version", Assert.Throws<PackageException>(() =>
                builder.BuildPlain(PlainSource.Read(script), options)).Message);
            options.AppVersion = "1.0";
            options.Name = "";
            Assert.Contains("--name", Assert.Throws<PackageException>(() =>
                builder.BuildPlain(PlainSource.Read(script), options)).Message);
            Assert.Throws<PackageException>(() => PlainSource.Read(Path.Combine(Root, "nothing")));
        }

        [Fact]
        public void Updates_with_new_files()
        {
            builder.BuildPlain(PlainSource.Read(WriteScript("Deploy.ps1", "deploy")), Options(PackageUse.Plain));
            SavedPackage saved = SavedPackage.List(packages).Single();
            PlainSource source = PlainSource.Read(WriteScript("Deploy.ps1", "new"));
            Assert.Contains("version", Assert.Single(PackageUpdate.Create(saved, source).Questions));
            PackageUpdate update = PackageUpdate.Create(saved, source, "1.1");
            Assert.Empty(update.Questions);
            Assert.Equal(Name, update.Options.Name);
            Assert.Equal("1.1", update.Options.AppVersion);
            Assert.Contains("older", Assert.Single(PackageUpdate.Create(saved, source, "0.9").Questions));
        }
    }
}
