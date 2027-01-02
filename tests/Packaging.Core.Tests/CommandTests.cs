using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Packaging.Cli;
using Packaging.Delivery;
using Packaging.Packages;
using Xunit;

namespace Packaging.Tests
{
    public class CommandTests : TemporaryFolder
    {
        private Commands Create(params string[] arguments)
        {
            CommandLine line = CommandLine.Parse(arguments, Commands.Switches, Commands.ValueOptions);
            return new Commands(line, new UserSettings(Root), Root, new StringWriter());
        }

        [Theory]
        [InlineData("build", "--nmae", "x")]
        [InlineData("build", "--name")]
        [InlineData("build", "--replace=yes")]
        public void Refuses_a_mistake_in_the_options(params string[] arguments)
        {
            Assert.Throws<UsageException>(() => Create(arguments));
        }

        [Fact]
        public void Reads_a_value_after_an_equals_sign()
        {
            string[] arguments = { "build", "--install-arguments=", "--property=NAME=a=b", "--note", "=x" };
            CommandLine line = CommandLine.Parse(arguments, Commands.Switches, Commands.ValueOptions);
            Assert.Equal("", line.Get("--install-arguments"));
            Assert.Equal("NAME=a=b", line.Get("--property"));
            Assert.Equal("=x", line.Get("--note"));
        }

        [Fact]
        public void Refuses_an_option_that_the_command_does_not_use()
        {
            Assert.Throws<UsageException>(() => Create("check", "x", "--name", "y").Find("check")());
            Assert.Throws<UsageException>(() => Create("nothing").Find("nothing"));
        }

        [Fact]
        public void Says_what_to_do_without_a_Packages_folder()
        {
            var error = Assert.Throws<PackageException>(() => Create("build", "x.msi").Find("build")());
            Assert.Contains("packager folder", error.Message);
        }

        [Theory]
        [InlineData("setup.exe", "no MSI was found that can run instead of setup.exe", "--run-msi")]
        [InlineData("setup.exe", "--main names a file in a folder", "--main", "other.exe")]
        [InlineData("setup.exe", "don't go together", "--run-msi", "--run-exe")]
        [InlineData("setup.exe", "", "--run-exe", "--main", "Setup.exe")]
        public void Says_when_it_can_not_run_the_chosen_file(string file, string expected, params string[] options)
        {
            File.WriteAllText(Path.Combine(Root, "setup.exe"), "sample");
            CheckChosenFile(file, expected, options);
        }

        [Theory]
        [InlineData("there is no EXE that can run instead of sample.msi", "--run-exe")]
        [InlineData("", "--run-msi", "--main", "Sample.msi")]
        public void Says_the_same_for_an_MSI(string expected, params string[] options)
        {
            Samples.WriteMsi(Path.Combine(Root, "sample.msi"), Samples.MsiProperties());
            CheckChosenFile("sample.msi", expected, options);
        }

        private void CheckChosenFile(string file, string expected, string[] options)
        {
            string[] arguments = new[] { "inspect", Path.Combine(Root, file) }.Concat(options).ToArray();
            Exception error = Record.Exception(() => Create(arguments).Find("inspect")());
            Assert.Contains(expected, error?.Message ?? "");
            Assert.Equal(expected.Length == 0, error == null);
        }

        [Fact]
        public void Describes_every_option_in_the_help()
        {
            string[] known = Commands.Switches.Concat(Commands.ValueOptions).ToArray();
            Assert.All(known, name => Assert.Contains(name, Help.Text));
            // And the other way around: what the help promises has to work.
            Assert.All(Regex.Matches(Help.Text, "--[a-z][a-z-]*").Cast<Match>(), match =>
                Assert.Contains(match.Value, known));
        }

        [Theory]
        [InlineData("--firewall-before-install")]
        [InlineData("--replace-firewall-rules")]
        public void Refuses_a_choice_about_rules_without_a_rule(string option)
        {
            string folder = Path.Combine(Root, "Packages");
            PackagesFolder.Create(folder);
            string installer = Path.Combine(Root, "setup.exe");
            File.WriteAllText(installer, "sample");
            var error = Assert.Throws<UsageException>(() => Create("build", installer, "--packages", folder, "--name",
                "Sample.App", "--app-version", "1.0", "--install-arguments", "/S", option).Find("build")());
            Assert.Equal(option + " needs --firewall", error.Message);
        }

        [Fact]
        public void Changes_what_all_packages_share()
        {
            string folder = Path.Combine(Root, "Packages");
            PackagesFolder packages = PackagesFolder.Create(folder);
            string[] bmc = { "bmc-setup", "--packages", folder, "--install-folder", @"D:\Apps",
                "--closed-folder", @"D:\Closed", @"--checksum-folder=\\server\share\Checksums" };
            Assert.Equal(0, Create(bmc).Find("bmc-setup")());
            string[] intune = { "intune-defaults", "--packages", folder, "--set", "owner=IT", "--set", "featured=yes" };
            Assert.Equal(0, Create(intune).Find("intune-defaults")());
            Assert.Equal(@"D:\Apps", BmcSettings.Read(packages).InstallFolder);
            Assert.Equal(@"D:\Closed", BmcSettings.Read(packages).ClosedFolder);
            Assert.Equal(@"\\server\share\Checksums", BmcSettings.Read(packages).ChecksumFolder);
            Assert.Equal("yes", DeliveryDefaults.Read(packages).Find("featured"));
            Assert.Throws<UsageException>(() => Create("build", "x.msi", "--packages", folder,
                "--install-folder", "x").Find("build")());
        }

        [Fact]
        public void Has_no_fixed_paths_in_the_code()
        {
            var files = Directory.GetFiles(SourceFolder.Path, "*.cs", SearchOption.AllDirectories)
                .Where(file => !Regex.IsMatch(file, @"\\(bin|obj)\\"));
            // A drive letter such as D:\ or a server name such as \\server, in plain or verbatim text.
            var wrong = files.Where(file => Regex.IsMatch(File.ReadAllText(file),
                @"[^A-Za-z][A-Za-z]:\\|""\\\\\\\\[A-Za-z]|@""\\\\[A-Za-z]"));
            Assert.Empty(wrong);
        }
    }
}
