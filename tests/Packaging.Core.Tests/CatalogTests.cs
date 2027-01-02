using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;
using Packaging.Plugins;
using Packaging.Wizard;
using Xunit;

namespace Packaging.Tests
{
    public class CatalogTests : TemporaryFolder
    {
        private const string Type = "Applications";
        private const string OldHash = "0123456789abcdef0123456789abcdef";
        private const string NewHash = "fedcba9876543210fedcba9876543210";

        private static readonly WrapperFiles Wrapper =
            new WrapperFiles(Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "Package"));

        private readonly PackagesFolder packages;
        private readonly PackagePublisher publisher;

        public CatalogTests()
        {
            packages = PackagesFolder.Create(Path.Combine(Root, "Packages"));
            publisher = new PackagePublisher(packages, new PackageChecker(Wrapper));
        }

        private void Build(string name, string version)
        {
            string file = Path.Combine(Root, "setup.exe");
            File.WriteAllText(file, name + version);
            var info = new InstallerInfo
            {
                Kind = InstallerKind.Nsis, Path = file, FileName = "setup.exe",
                Name = Finding.From("Sample App", "test"), Version = Finding.From(version, "test"),
                Publisher = Finding.From("Sample Inc.", "test"), Signature = Signature.Read(file)
            };
            var source = new Source { Outer = info, Main = info, Facts = info, Version = info.Version };
            new PackageBuilder(packages, Wrapper).Build(source,
                PackagePlan.Create(source, new PackageOptions { Name = name }), replace: true);
        }

        [Fact]
        public void Offers_the_build_in_Generated_before_the_live_version()
        {
            Build("Sample.One", "1.0");
            publisher.Publish(Type, "Sample.One", "");
            Build("Sample.Two", "1.0");
            publisher.Publish(Type, "Sample.Two", "");
            Build("Sample.Two", "2.0");
            Assert.Equal(new[] { "Sample.One 1.0 True", "Sample.Two 2.0 False" }, Catalog.ListForRebuild(packages)
                .Select(package => package.Name + " " + package.AppVersion + " " + (package.Published != null)));
        }

        [Theory]
        [InlineData("damaged")]
        [InlineData("")]
        public void Finds_the_others_beside_a_package_that_cannot_be_read(string text)
        {
            Build("Sample.One", "1.0");
            Build("Sample.Damaged", "1.0");
            File.WriteAllText(Path.Combine(packages.GetGenerated(Type, "Sample.Damaged"), "Definition.json"), text);
            string Search(string words) => string.Join(" ", Catalog.List(packages)
                .Where(new CatalogFilter { Text = words }.Matches).Select(entry => entry.Package.Name)
                .OrderBy(name => name));
            Assert.Equal("Sample.Damaged Sample.One", Search(""));
            Assert.Equal("Sample.One", Search("one"));
            Assert.Equal("Sample.Damaged", Search("damaged"));
            // A plugin gets to know this about every package.
            Assert.All(SavedPackage.List(packages), saved => Assert.Equal(UpdaterAnswer.Unknown, saved.Updater.Answer));
        }

        [Fact]
        public void Sees_when_a_package_has_another_wrapper()
        {
            Build("Sample.One", "1.0");
            Assert.False(Catalog.ListForRebuild(packages).Single().HasOtherWrapper(Wrapper));
            string module = Directory.GetFiles(packages.GetGenerated(Type, "Sample.One"), "Packaging.Logging.psm1",
                SearchOption.AllDirectories).Single();
            File.AppendAllText(module, "# older");
            Assert.True(Catalog.ListForRebuild(packages).Single().HasOtherWrapper(Wrapper));
        }

        private PackageSummary Summarize(string name)
        {
            return PackageOverview.List(packages).Single(summary => summary.Name == name);
        }

        [Fact]
        public void Shows_the_build_and_the_live_version_of_a_package_on_one_line()
        {
            Build("Sample.One", "1.0");
            Assert.Equal(CatalogEntry.NotPublished, Summarize("Sample.One").Status);
            Assert.Null(Summarize("Sample.One").Live);
            publisher.Publish(Type, "Sample.One", "");
            publisher.SetStatus(Type, "Sample.One", "Validated", "");
            Build("Sample.One", "2.0");

            PackageSummary both = Assert.Single(PackageOverview.List(packages));
            Assert.Equal(new[] { "1.0-b1", "2.0", "Validated" },
                new[] { both.Live.Published.Id, both.Build.AppVersion, both.Status });
            Assert.Equal(both.Build, both.Latest);
            Assert.NotNull(both.Approval);
            Assert.Equal(ChecksumState.Missing, both.Checksum.State);
            Assert.Null(both.Newer);
        }

        [Fact]
        public void Takes_the_approval_back_with_the_status()
        {
            Build("Sample.One", "1.0");
            publisher.Publish(Type, "Sample.One", "");
            publisher.SetStatus(Type, "Sample.One", "Validated", "");
            publisher.SetStatus(Type, "Sample.One", "Published", "");
            Assert.Null(Summarize("Sample.One").Approval);
        }

        [Fact]
        public void Keeps_a_package_with_a_damaged_record_on_its_line()
        {
            Build("Sample.One", "1.0");
            publisher.Publish(Type, "Sample.One", "");
            Build("Sample.One", "2.0");
            File.WriteAllText(Path.Combine(packages.GetBuilt(Type, "Sample.One"), "Record.json"), "{");
            PackageSummary summary = Assert.Single(PackageOverview.List(packages));
            Assert.NotEmpty(summary.Live.Problem);
            Assert.Equal("2.0", summary.Build.AppVersion);
            Assert.False(summary.CanDeliver);
        }

        [Fact]
        public void Offers_each_action_only_where_it_works()
        {
            Build("Sample.One", "1.0");
            Assert.Equal("TickedPublish TickedRebuild TickedExport", ListActions("Sample.One"));
            publisher.Publish(Type, "Sample.One", "");
            Assert.Equal("TickedRebuild TickedIntune TickedBmc TickedStatus TickedExport", ListActions("Sample.One"));
            File.WriteAllText(Path.Combine(packages.GetBuilt(Type, "Sample.One"), "Record.json"), "{");
            Assert.Equal("", ListActions("Sample.One"));
        }

        [Theory]
        [InlineData(PackageUse.Wrapper)]
        [InlineData(PackageUse.Plain)]
        public void Leaves_out_a_build_that_is_published_already(PackageUse use)
        {
            BuildAs(use, "1.0");
            publisher.Publish(Type, "Sample.One", "");
            BuildAs(use, "1.0");
            Assert.Equal("It is the same as the live version 1.0-b1", FindReasonNotToPublish());
            BuildAs(use, "2.0");
            Assert.Equal("", FindReasonNotToPublish());
            publisher.Publish(Type, "Sample.One", "");
            BuildAs(use, "1.0");
            Assert.StartsWith("It is the same as the past version 1.0-b1", FindReasonNotToPublish());
            Assert.Throws<PackageException>(() => publisher.Publish(Type, "Sample.One", ""));
        }

        private void BuildAs(PackageUse use, string version)
        {
            if (use == PackageUse.Wrapper) { Build("Sample.One", version); }
            else
            {
                string file = Path.Combine(Root, "tool.exe");
                File.WriteAllText(file, version);
                new PackageBuilder(packages, Wrapper).BuildPlain(PlainSource.Read(file), new PackageOptions
                {
                    Use = use, Name = "Sample.One", Type = Type, AppName = "Sample App", AppVersion = version,
                    Replace = true
                });
            }
        }

        private string FindReasonNotToPublish()
        {
            return ChecklistAction.All["TickedPublish"].FindReason(Summarize("Sample.One"));
        }

        private string ListActions(string name)
        {
            PackageSummary summary = Summarize(name);
            string[] order = { "TickedUpdate", "TickedPublish", "TickedRebuild" };
            return string.Join(" ", order.Concat(ChecklistAction.All.Keys.Except(order))
                .Where(action => ChecklistAction.All[action].Fits(summary)));
        }

        private void Answer(string name, string hash)
        {
            string folder = Path.Combine(packages.Path, "Checksums");
            Directory.CreateDirectory(folder);
            var entry = new JObject
            {
                ["status"] = "Found", ["checksum"] = hash, ["zipName"] = name + ".zip", ["fileCount"] = 16,
                ["sizeKb"] = 1500, ["compressedKb"] = 1400, ["hashVerified"] = true,
                ["publishedUtc"] = PackageRecord.Open(packages.GetBuilt(Type, name)).LiveSince.ToUniversalTime()
                    .ToString("yyyy-MM-ddTHH:mm:ssZ")
            };
            File.WriteAllText(Path.Combine(folder, BmcChecksums.AnswerName),
                new JObject { ["packages"] = new JObject { [name + ".cst"] = entry } }.ToString());
        }

        private CatalogEntry Find(string name) => Catalog.List(packages).Single(entry => entry.Package.Name == name);

        [Fact]
        public void Says_what_each_package_still_needs()
        {
            Build("Sample.Live", "1.0");
            publisher.Publish(Type, "Sample.Live", "First");
            Build("Sample.New", "1.0");
            Assert.Equal(CatalogEntry.NotPublished, Find("Sample.New").Status);
            Assert.Empty(Find("Sample.New").Attention);
            Assert.Contains("Nobody approved it", Assert.Single(Find("Sample.Live").Attention));

            publisher.SetStatus(Type, "Sample.Live", "Validated", "");
            Assert.Empty(Find("Sample.Live").Attention);
            var details = new PackageDetails { LatestVersion = "1.1" };
            details.Save(packages, Type, "Sample.Live");
            Assert.Contains("1.1 is out", Assert.Single(Find("Sample.Live").Attention));
        }

        [Fact]
        public void Notices_that_BMC_has_another_checksum_now()
        {
            Build("Sample.App", "1.0");
            publisher.Publish(Type, "Sample.App", "");
            publisher.SetStatus(Type, "Sample.App", "Validated", "");
            Assert.False(Find("Sample.App").HasBmcRules);
            Answer("Sample.App", OldHash);
            new BmcBuilder(packages).Build(Type, "Sample.App");
            Assert.True(Find("Sample.App").HasBmcRules);
            Assert.Empty(Find("Sample.App").Attention);
            Answer("Sample.App", NewHash);
            Assert.Contains("old checksum", Assert.Single(Find("Sample.App").Attention));
        }

        [Fact]
        public void Says_nothing_about_a_system_that_somebody_hides()
        {
            Build("Sample.App", "1.0");
            publisher.Publish(Type, "Sample.App", "");
            publisher.SetStatus(Type, "Sample.App", "Validated", "");
            Answer("Sample.App", OldHash);
            new BmcBuilder(packages).Build(Type, "Sample.App");
            Answer("Sample.App", NewHash);
            Directory.CreateDirectory(Path.Combine(packages.GetBuilt(Type, "Sample.App"), "Current",
                "Sample.App" + IntuneBuilder.Suffix));
            var own = new UserSettings(Path.Combine(Root, "home"));

            DeploymentSystems.Show(own, DeploymentSystems.Bmc, false);
            PackageSummary withoutBmc = Assert.Single(PackageOverview.List(packages, DeploymentSystems.Read(own)));
            Assert.False(withoutBmc.HasBmcRules);
            Assert.True(withoutBmc.HasIntuneFiles);
            Assert.Null(withoutBmc.Checksum);
            Assert.Empty(withoutBmc.Attention);
            PluginAction all = Plugin.Read(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins",
                "Packager.Metrics")).Manifest.FindAction("show");
            CatalogEntry Choose(DeploymentSystems systems) =>
                Assert.Single(PluginRun.ListChosen(packages, all, new SavedPackage[0], systems));
            Assert.Empty(Choose(DeploymentSystems.Read(own)).Attention);
            Assert.Single(Choose(DeploymentSystems.Every).Attention);
            SavedPackage live = withoutBmc.Live;
            Assert.DoesNotContain("BMC", PackageCommands.GetText(packages, live, DeploymentSystems.Read(own)));

            DeploymentSystems.Show(own, DeploymentSystems.Bmc, true);
            DeploymentSystems.Show(own, DeploymentSystems.Intune, false);
            PackageSummary withoutIntune = Assert.Single(PackageOverview.List(packages, DeploymentSystems.Read(own)));
            Assert.False(withoutIntune.HasIntuneFiles);
            Assert.NotNull(withoutIntune.Checksum);
            Assert.Contains("old checksum", Assert.Single(withoutIntune.Attention));
            string text = PackageCommands.GetText(packages, live, DeploymentSystems.Read(own));
            Assert.DoesNotContain("Intune", text);
            Assert.Contains("Any tool that starts in the package's folder", text);
        }

        [Fact]
        public void Lists_past_versions_only_when_asked()
        {
            foreach (string version in new[] { "1.0", "2.0" })
            {
                Build("Sample.App", version);
                publisher.Publish(Type, "Sample.App", "");
            }
            Assert.Single(Catalog.List(packages));
            Assert.Equal(new[] { "2.0 Published", "1.0 " + CatalogEntry.Past }, Catalog.List(packages, withPast: true)
                .Select(entry => entry.Package.AppVersion + " " + entry.Status));
        }

        [Fact]
        public void Keeps_the_list_when_one_file_is_damaged()
        {
            Build("Sample.Bad", "1.0");
            publisher.Publish(Type, "Sample.Bad", "");
            Build("Sample.Good", "1.0");
            File.WriteAllText(Path.Combine(packages.GetBuilt(Type, "Sample.Bad"), DeliveryChoices.FileName), "{");
            Assert.Equal(2, Catalog.List(packages).Count);
            Assert.Equal(2, Find("Sample.Bad").Attention.Count);
        }

        [Theory]
        [InlineData("sample APP", "", "", false, true)]
        [InlineData("sample other", "", "", false, false)]
        [InlineData("", "Tools", "", false, false)]
        [InlineData("1.0", Type, CatalogEntry.NotPublished, false, true)]
        [InlineData("", "", "Published", false, false)]
        [InlineData("", "", "", true, false)]
        public void Filters_the_list(string text, string type, string status, bool onlyAttention, bool expected)
        {
            Build("Sample.App", "1.0");
            var filter = new CatalogFilter
            {
                Text = text, Type = type, Status = status, OnlyAttention = onlyAttention
            };
            Assert.Equal(expected, filter.Matches(Find("Sample.App")));
            Assert.False(filter.IsEmpty);
        }

        [Fact]
        public void Finds_the_notes_of_everything_that_happened_to_a_version()
        {
            Build("Sample.App", "1.0");
            publisher.Publish(Type, "Sample.App", "zebra");
            publisher.SetStatus(Type, "Sample.App", "Validated", "giraffe");
            Build("Sample.App", "2.0");
            publisher.Publish(Type, "Sample.App", "");
            bool Has(string text) => new CatalogFilter { Text = text }.Matches(Find("Sample.App"));
            Assert.False(Has("giraffe"), "That note is about the version that is not live");
            publisher.Rollback(Type, "Sample.App", "1.0", "elephant");
            Assert.All(new[] { "zebra", "giraffe", "elephant" }, note => Assert.True(Has(note), note));
        }

        [Fact]
        public void Gives_the_commands_for_both_systems()
        {
            Build("Sample.App", "1.0");
            string text = PackageCommands.GetText(packages, Find("Sample.App").Package,
                DeploymentSystems.Every);
            Assert.Contains("Install: powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "
                + "Invoke-Package.ps1 -Action Install -Execute", text);
            Assert.Contains("\\Applications\\Sample.App\\Invoke-Package.ps1\" -Action Detect", text);
            Assert.DoesNotContain("Repair", text);
        }

        [Fact]
        public void Remembers_the_packages_that_were_opened_last()
        {
            var settings = new UserSettings(Path.Combine(Root, "home"));
            for (int number = 1; number <= 9; number++) { settings.AddRecent(Type, "Sample.App" + number); }
            settings.AddRecent(Type, "Sample.App5");
            Assert.Equal(8, settings.GetRecent().Count);
            Assert.Equal(Type + "\\Sample.App5", settings.GetRecent()[0]);
            Assert.Equal(Type + "\\Sample.App9", settings.GetRecent()[1]);
        }
    }
}
