using System;
using System.IO;
using System.Linq;
using System.Security;
using Newtonsoft.Json.Linq;
using Packaging.Installers;
using Packaging.Packages;
using Xunit;

namespace Packaging.Tests
{
    public class HiddenValueTests : TemporaryFolder
    {
        private const string Fake = "fake-value-\u00E4";

        private static SecureString Secure(string text)
        {
            var value = new SecureString();
            foreach (char letter in text) { value.AppendChar(letter); }
            return value;
        }

        [Fact]
        public void Hides_a_value_and_says_when_it_no_longer_opens()
        {
            Assert.Empty(HiddenValues.ListNames(Root));
            HiddenValues.Save(Root, "First", Secure(Fake));
            string key = File.ReadAllText(Path.Combine(Root, HiddenValues.KeyName));
            HiddenValues.Save(Root, "Second", Secure("fake-value-2"));
            HiddenValues.Save(Root, "First", Secure("fake-value-3"));
            Assert.Equal(new[] { "First", "Second" }, HiddenValues.ListNames(Root));
            Assert.Equal(key, File.ReadAllText(Path.Combine(Root, HiddenValues.KeyName)));
            Assert.Empty(HiddenValues.FindUnreadable(Root));
            string saved = File.ReadAllText(Path.Combine(Root, HiddenValues.ValuesName));
            Assert.DoesNotContain("fake-value", saved);

            var values = JObject.Parse(saved);
            values["Second"] = "plain text";
            File.WriteAllText(Path.Combine(Root, HiddenValues.ValuesName), values.ToString());
            Assert.Equal("Second", Assert.Single(HiddenValues.FindUnreadable(Root)));

            File.Delete(Path.Combine(Root, HiddenValues.KeyName));
            // A new key would make the other values useless without a word.
            Assert.Contains("is gone", Assert.Throws<PackageException>(
                () => HiddenValues.Save(Root, "Third", Secure(Fake))).Message);
        }

        [Fact]
        public void Refuses_what_the_wrapper_cannot_read()
        {
            Assert.Throws<PackageException>(() => HiddenValues.Save(Root, "My password", Secure(Fake)));
            Assert.Throws<PackageException>(() => HiddenValues.Save(Root, "Empty", new SecureString()));
            Write(HiddenValues.ValuesName, "not json");
            Assert.Throws<PackageException>(() => HiddenValues.Save(Root, "Name", Secure(Fake)));

            Assert.Equal(8, HiddenValues.ReadFile(Write("sample.txt", "line 1\r\n")).Length);
            string program = Write("program.bin", new byte[] { 1, 0, 200 });
            Assert.Throws<PackageException>(() => HiddenValues.ReadFile(program));
            Assert.Throws<PackageException>(() => HiddenValues.ReadFile(Write("long.txt", new string('a', 65537))));
        }

        [Fact]
        public void Always_removes_them_from_the_PC()
        {
            string file = Write("setup.exe");
            HiddenValues.Save(Root, "ServicePassword", Secure(Fake));
            var info = new InstallerInfo
            {
                Kind = InstallerKind.Nsis, Path = file, FileName = "setup.exe",
                Name = Finding.From("Sample App", "test"), Version = Finding.From("1.0", "test"),
                Publisher = Finding.From("Sample", "test"), Signature = new Signature(), Sha256 = "0"
            };
            var source = new Source
            {
                Outer = info, Main = info, Facts = info, Version = info.Version, Folder = Root,
                Files = new[] { "secrets.json", "Secrets.key", "setup.exe" }
            };
            PackagePlan plan = PackagePlan.Create(source, new PackageOptions());
            Assert.Equal(new[] { @"Files\secrets.json", @"Files\Secrets.key" },
                plan.Settings["removeAfterRun"].Select(entry => (string)entry["file"]));
            string home = Path.Combine(Path.GetTempPath(), "packager-" + Guid.NewGuid().ToString("N"));
            try
            {
                PackagesFolder packages = PackagesFolder.Create(home);
                var wrapper = new WrapperFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Package"));
                string package = new PackageBuilder(packages, wrapper).Build(source, plan, false).PackageFolder;
                Assert.True(File.Exists(Path.Combine(package, @"Modules\Packaging.Secrets.psm1")));
            }
            finally
            {
                Directory.Delete(home, true);
            }

            // Somebody else's file with one of these names is left alone.
            source.Files = new[] { "Secrets.json", "setup.exe" };
            Assert.Null(PackagePlan.Create(source, new PackageOptions()).Settings["removeAfterRun"]);
        }
    }
}
