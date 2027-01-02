using System;
using System.IO;
using System.Linq;
using System.Text;
using Packaging.Files;
using Packaging.Installers;
using Xunit;

namespace Packaging.Tests
{
    public class InstallerTests : TemporaryFolder
    {
        [Theory]
        [InlineData("xxrDlPtSxx", "", InstallerKind.InnoSetup)]
        [InlineData("Nullsoft.NSIS.exehead", "", InstallerKind.Nsis)]
        [InlineData("nothing", "\0\0\0\0NullsoftInst", InstallerKind.Nsis)]
        [InlineData("InstallShield", "", InstallerKind.InstallShield)]
        [InlineData("nothing", "", InstallerKind.Unknown)]
        public void Recognizes_the_kind_of_an_EXE(string inside, string added, InstallerKind expected)
        {
            string file = Write("setup-x64.exe", Samples.Program(inside, added));
            InstallerInfo info = InstallerReader.Read(file);
            Assert.Equal(expected, info.Kind);
            Assert.Equal("x64", info.Architecture.Value);
            Assert.Equal(Certainty.Suggested, info.Architecture.Certainty);
            Assert.Equal(SignatureState.NotSigned, info.Signature.State);
        }

        [Fact]
        public void Reads_where_a_bundle_keeps_its_files()
        {
            var id = Guid.NewGuid();
            byte[] header = Samples.BundleHeader(id, 1000, 1500, 100, 400, 2000);
            string file = Write("bundle.exe", Samples.Program("", section: ".wixburn", data: header));

            using (ProgramFile program = ProgramFile.TryOpen(file))
            {
                WixBundle bundle = WixBundle.TryRead(program);
                Assert.Equal(id.ToString("B").ToUpperInvariant(), bundle.BundleId);
                Assert.Equal(new[] { Tuple.Create(1000L, 400L), Tuple.Create(1600L, 2000L) }, bundle.Cabinets);
            }
            Assert.Equal(InstallerKind.WixBundle, InstallerReader.Read(file).Kind);
        }

        [Fact]
        public void Reads_the_packages_of_a_bundle()
        {
            string manifest = Write("0", "<BurnManifest xmlns='any'>"
                + "<Payload Id='p1' FilePath='folder\\a.msi' SourcePath='a0'/><Payload Id='p2' FilePath='b.exe'/>"
                + "<Chain><MsiPackage Id='m'><PayloadRef Id='p1'/></MsiPackage><ExePackage Id='e'>"
                + "<PayloadRef Id='p2'/></ExePackage></Chain></BurnManifest>");
            var packages = WixBundle.ReadPackages(manifest);
            Assert.Equal(new[] { "Msi a.msi a0", "Exe b.exe " },
                packages.Select(package => package.Kind + " " + package.FileName + " " + package.StoredName));
        }

        [Theory]
        [InlineData("MZ")]
        [InlineData("not a program")]
        public void Does_not_trip_over_a_file_that_is_no_program(string text)
        {
            Assert.Equal(InstallerKind.Unknown, InstallerReader.Read(Write("setup.exe", text)).Kind);
        }

        [Fact]
        public void Does_not_trip_over_a_damaged_program()
        {
            byte[] whole = Samples.Program("rDlPtS");
            string file = Write("setup.exe", whole.Take(100).ToArray());
            Assert.Equal(InstallerKind.Unknown, InstallerReader.Read(file).Kind);
        }

        [Fact]
        public void Reads_an_MSI()
        {
            string file = Path.Combine(Root, "sample.msi");
            Samples.WriteMsi(file, Samples.MsiProperties(),
                "CREATE TABLE `Directory` (`Directory` CHAR(72) NOT NULL, `Parent` CHAR(72) PRIMARY KEY `Directory`)",
                "INSERT INTO `Directory` (`Directory`) VALUES ('INSTALLDIR')",
                "INSERT INTO `Property` (`Property`, `Value`) VALUES ('ALLUSERS', '1')");
            InstallerInfo info = InstallerReader.Read(file);
            Assert.Equal(InstallerKind.Msi, info.Kind);
            Assert.Equal("Sample App", info.Name.Value);
            Assert.Equal("1.2.3", info.Version.Value);
            Assert.Equal("Sample Inc.", info.Publisher.Value);
            Assert.Equal("x64", info.Architecture.Value);
            Assert.Equal("{11111111-2222-3333-4444-555555555555}", info.ProductCode);
            Assert.Equal("INSTALLDIR", info.InstallFolderProperty.Value);
            Assert.Equal("1", info.AllUsers);
            // The maker's own property comes before the ones that never need a change.
            Assert.Equal(new[] { "DESKTOPICON=1", "ALLUSERS=1" },
                ArgumentFinder.Find(info).Select(entry => entry.Text));
            Assert.Contains("every user", ArgumentFinder.Find(info)[1].Meaning);
            Assert.DoesNotContain(ArgumentFinder.Find(info), entry => entry.Text.StartsWith("ProductName"));
        }

        [Fact]
        public void Says_so_when_an_MSI_is_damaged()
        {
            byte[] start = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 1, 2, 3 };
            string file = Write("broken.msi", start);
            Assert.Throws<InstallerException>(() => InstallerReader.Read(file));
        }

        [Fact]
        public void Finds_words_that_look_like_arguments()
        {
            byte[] plain = Encoding.ASCII.GetBytes("x\0/silent\0--no-icon\0path/to\0/S\0http://a\0");
            byte[] wide = Encoding.Unicode.GetBytes("\0-quiet\0");
            Assert.Equal(new[] { "/silent", "--no-icon", "-quiet" }.OrderBy(text => text),
                ArgumentFinder.FindInText(plain.Concat(wide).ToArray()).OrderBy(text => text));
        }

        [Theory]
        [InlineData("1.2", "1.2.0.0")]
        [InlineData("v8.7.1 (build 5)", "8.7.1.0")]
        [InlineData("new", null)]
        public void Reads_versions_like_the_wrapper(string text, string expected)
        {
            Assert.Equal(expected, VersionText.Parse(text)?.ToString());
        }

        // The two versions as real installers have them, and which one Windows lists.
        [Theory]
        [InlineData("8.991", "8.9.9.1", "8.9.9.1")]
        [InlineData("8.71", "8.7.1.0", "8.7.1")]
        [InlineData("8.7", "8.7.0.0", "8.7")]
        [InlineData("2.47.1   ", "2.47.1.1   ", "2.47.1")]
        [InlineData("24.09", "24.09", "24.09")]
        [InlineData("5.10.3", "5.10.3.0", "5.10.3")]
        [InlineData("3,7,1,0", "3.7.1.0", "3.7.1.0")]
        [InlineData("3, 7, 1, 0", "", "3.7.1.0")]
        [InlineData(null, "31.0.0", "31.0.0")]
        [InlineData("2024.1", "20.24.1.0", "2024.1")]
        [InlineData("1.2.3", "1.0.0.0", "1.2.3")]
        [InlineData("2024", "2.0.2.4", "2024")]
        [InlineData("", null, "")]
        public void Picks_the_version_that_Windows_lists(string product, string file, string expected)
        {
            Assert.Equal(expected, VersionText.Choose(product, file));
        }

        [Fact]
        public void Takes_the_highest_version_from_a_patch()
        {
            MsiPatchInfo patch = MsiPatchInfo.Parse("<MsiPatch xmlns='any'>"
                + "<TargetProduct><TargetProductCode>{a}</TargetProductCode><UpdatedVersion>9.2</UpdatedVersion>"
                + "</TargetProduct><TargetProduct><TargetProductCode>{a}</TargetProductCode>"
                + "<UpdatedVersion>10.1</UpdatedVersion></TargetProduct></MsiPatch>");
            Assert.Equal("10.1", patch.UpdatedVersion);
            Assert.Equal(new[] { "{A}" }, patch.ProductCodes);
        }

        [Fact]
        public void Reads_the_setup_ini_that_Adobe_uses()
        {
            SetupIni ini = SetupIni.Parse("[Startup]\r\nRequireMSI=3.0\r\nCmdLine=/sall /rs TRANSFORMS=\"Acro.mst\"\r\n"
                + "[Product]\r\nPATCH=Update.msp\r\nmsi=Acro.msi\r\n");
            Assert.Equal("Acro.msi", ini.Msi);
            Assert.Equal(new[] { "Update.msp" }, ini.Patches);
            Assert.Equal(new[] { "Acro.mst" }, ini.Transforms);
        }

        [Fact]
        public void Uses_the_MSI_that_setup_ini_names()
        {
            Write("setup.ini", "[Product]\r\nmsi=two.msi\r\n");
            Write("setup.exe");
            foreach (string name in new[] { "one", "two" })
            {
                Samples.WriteMsi(Path.Combine(Root, name + ".msi"), Samples.MsiProperties("App " + name));
            }
            using (Source source = new SourceInspector(new Unpacker()).Inspect(Root))
            {
                Assert.Equal("two.msi", source.Main.FileName);
                Assert.Equal("App two", source.Facts.Name.Value);
            }
        }

        [Fact]
        public void Says_what_to_do_with_a_patch_without_its_MSI()
        {
            string patch = Path.Combine(Root, "Update.msp");
            File.WriteAllText(patch, "patch");
            var error = Assert.Throws<InstallerException>(() => new SourceInspector(new Unpacker()).Inspect(patch));
            Assert.Contains("Put both in one folder", error.Message);
        }

        [Fact]
        public void Asks_which_file_when_a_folder_holds_several()
        {
            Write("a.exe");
            Write("b.exe");
            var inspector = new SourceInspector(new Unpacker());
            var error = Assert.Throws<InstallerException>(() => inspector.Inspect(Root));
            Assert.Contains("a.exe, b.exe", error.Message);
            using (Source source = inspector.Inspect(Root, "B.EXE")) { Assert.Equal("b.exe", source.Main.FileName); }
        }

        [Theory]
        [InlineData("", "start.exe")]
        [InlineData("other.exe", null)]
        public void Runs_the_one_program_above_several_MSI_files(string second, string expected)
        {
            foreach (string name in new[] { "one", "two" })
            {
                Directory.CreateDirectory(Path.Combine(Root, name));
                // Only their names count here.
                File.WriteAllText(Path.Combine(Root, name, name + ".msi"), "");
            }
            Write("start.exe");
            if (second.Length > 0) { Write(second); }
            var inspector = new SourceInspector(new Unpacker());
            if (expected == null)
            {
                var error = Assert.Throws<InstallerException>(() => inspector.Inspect(Root));
                Assert.Equal(new[] { "other.exe", "start.exe", @"one\one.msi", @"two\two.msi" }, error.Choices);
                return;
            }
            using (Source source = inspector.Inspect(Root)) { Assert.Equal(expected, source.MainName); }
        }

        [Fact]
        public void Lists_what_else_could_start_the_install()
        {
            Directory.CreateDirectory(Path.Combine(Root, "sub"));
            Write(Path.Combine("sub", "a.exe"));
            Write("a.exe");
            using (Source source = new SourceInspector(new Unpacker()).Inspect(Root, @"sub\a.exe"))
            {
                Assert.Equal(@"sub\a.exe", source.MainName);
                Assert.Equal(new[] { "a.exe", @"sub\a.exe" }, source.Installers);
            }
        }

        [Fact]
        public void Says_what_it_could_not_read_inside()
        {
            string file = Write("setup.exe", Samples.Program("Nullsoft.NSIS.exehead", "MSCF\0\0\0\0 not a cabinet"));
            using (Source source = new SourceInspector(new Unpacker()).Inspect(file))
            {
                Assert.Empty(source.Inner);
                Assert.Contains(source.Notes, note => note.Contains("No MSI was found"));
            }
        }

        [Theory]
        [InlineData(0, "")]
        // Puts the start of the MSI on the border between two chunks that are read.
        [InlineData(1024 * 1024 - 3, "")]
        [InlineData(0, "cabinet")]
        [InlineData(0, "zip")]
        // The MSI is stored in the ZIP file as it is, so it could be found twice.
        [InlineData(0, "stored zip")]
        public void Finds_an_MSI_stored_in_an_EXE(int startsAt, string container)
        {
            string stored = Path.Combine(Root, "app.msi");
            Samples.WriteMsi(stored, Samples.MsiProperties());
            if (container == "cabinet") { stored = Samples.WriteCabinet(stored); }
            if (container.EndsWith("zip")) { stored = Samples.WriteZip(stored, container == "zip"); }
            byte[] program = Samples.Program("nothing");
            byte[] whole = program.Concat(new byte[Math.Max(0, startsAt - program.Length)])
                .Concat(File.ReadAllBytes(stored)).Concat(Encoding.ASCII.GetBytes("the end")).ToArray();

            using (Source source = new SourceInspector(new Unpacker()).Inspect(Write("setup.exe", whole)))
            {
                Assert.True(source.RunsInnerMsi);
                Assert.Equal(container.Length > 0 ? "app.msi" : "setup.msi", source.Main.FileName);
                Assert.Equal("Sample App", source.Facts.Name.Value);
                source.ChooseMain(runOuter: true);
                Assert.Same(source.Outer, source.Main);
                Assert.Equal("", source.Folder);
                source.ChooseMain(runOuter: false);
                Assert.Same(source.Inner[0], source.Main);
                Assert.Contains(source.Notes, note => note.Contains("were not read"));
                Assert.Single(FileStore.ListFiles(source.Folder));
            }
        }

        // Stands in for what Windows Installer reads: the product and the version, written in the file as text.
        private static MsiPatchInfo ReadSamplePatch(string path)
        {
            string[] text = File.ReadAllText(path).Split(' ');
            if (text[0] != "patch") { throw new InstallerException("Not a patch: " + path); }
            return MsiPatchInfo.Parse("<MsiPatch><TargetProduct><TargetProductCode>" + text[1]
                + "</TargetProductCode><UpdatedVersion>" + text[2] + "</UpdatedVersion></TargetProduct></MsiPatch>");
        }

        private InnerPackage FindInner(params string[] msiFiles)
        {
            return InnerPackage.Find(Root, msiFiles.Select(name => new InstallerInfo
            {
                Path = Write(name), FileName = Path.GetFileName(name), Kind = InstallerKind.Msi, ProductCode = "{A}"
            }).ToList(), ReadSamplePatch);
        }

        private void WriteIn(string folder, string name, string text)
        {
            Directory.CreateDirectory(Path.Combine(Root, folder));
            Write(Path.Combine(folder, name), text);
        }

        [Fact]
        public void Takes_the_MSI_and_the_patch_that_setup_ini_in_an_EXE_names()
        {
            WriteIn("app", "setup.ini", "[Product]\r\nPATCH=Update.msp\r\nmsi=App.msi\r\n");
            WriteIn("app", "update.msp", "patch {A} 26.1");
            WriteIn("app", "language.mst", "");
            WriteIn("runtime", "read.me", "");
            InnerPackage found = FindInner(@"app\app.msi", @"runtime\runtime.msi");
            Assert.Equal("app.msi", found.Msi.FileName);
            Assert.Equal(Path.Combine(Root, "app"), found.Folder);
            Assert.Equal(new[] { "update.msp" }, found.Patches);
            Assert.Equal(new[] { "language.mst" }, found.AllTransforms);
            Assert.Empty(found.Transforms);
            Assert.Equal("", found.Problem);
        }

        [Theory]
        [InlineData("[Product]\r\nmsi=app.msi\r\nPATCH=gone.msp", "gone.msp, which was not found")]
        [InlineData("[Product]\r\nmsi=app.msi\r\nPATCH=broken.msp", "broken.msp in the EXE can't be read")]
        // Without a setup.ini, for example because the EXE has another way to start the MSI.
        [InlineData("", "broken.msp in the EXE can't be read")]
        public void Says_so_when_a_patch_in_an_EXE_can_not_be_used(string ini, string expected)
        {
            if (ini.Length > 0) { Write("setup.ini", ini); }
            Write("broken.msp", "nothing");
            InnerPackage found = FindInner("app.msi");
            Assert.Contains(expected, found.Problem);
            Assert.Empty(found.Patches);
        }

        [Fact]
        public void Finds_the_patches_for_the_only_MSI_in_an_EXE()
        {
            WriteIn("part1", "read.me", "");
            WriteIn("part1", "own.msp", "patch {A} 1.1");
            WriteIn("part2", "own.msp", "patch {A} 1.2");
            WriteIn("part2", "other.msp", "patch {B} 9");
            InnerPackage found = FindInner(@"part1\app.msi");
            Assert.Equal(new[] { "own.msp", "own-2.msp" }, found.Patches);
            Assert.True(File.Exists(Path.Combine(Root, "part1", "own-2.msp")));
            Assert.Contains(found.Notes, note => note.Contains("other.msp is for another product"));
        }

        [Fact]
        public void Does_not_guess_between_two_MSI_files()
        {
            Write("setup.ini", "[Startup]\r\nProduct=Something\r\n");
            Assert.Null(FindInner("one.msi", "two.msi"));
        }

        [Theory]
        [InlineData(1, "", false)]
        [InlineData(1, "The patch can't be read.", true)]
        [InlineData(2, "", true)]
        public void Runs_the_EXE_when_the_MSI_alone_could_be_too_little(int count, string problem, bool runsExe)
        {
            Write("setup.ini", "[Product]\r\nmsi=app0.msi\r\nPATCH=" + (problem.Length > 0 ? "gone.msp" : "own.msp"));
            Write("own.msp", "patch {A} 2.0");
            string[] names = Enumerable.Range(0, count).Select(number => "app" + number + ".msi").ToArray();
            InnerPackage inner = FindInner(names);
            var source = new Source
            {
                Outer = new InstallerInfo { FileName = "setup.exe" }, InnerPackage = inner,
                Inner = names.Select(name => new InstallerInfo()).ToList()
            };
            Assert.Equal(runsExe, source.IsOuterSafer);
            source.ChooseMain(runOuter: true);
            Assert.Empty(source.Patches);
            Assert.Equal(problem.Length == 0, source.HasPatch);
            source.ChooseMain(runOuter: false);
            Assert.Equal(problem.Length == 0 ? new[] { "own.msp" } : new string[0], source.Patches);
            Assert.Single(source.Notes);
        }

        [Fact]
        public void Does_not_trip_over_half_an_MSI()
        {
            string stored = Path.Combine(Root, "app.msi");
            Samples.WriteMsi(stored, Samples.MsiProperties());
            byte[] half = File.ReadAllBytes(stored).Take(700).ToArray();
            string file = Write("setup.exe", Samples.Program("nothing").Concat(half).ToArray());
            using (Source source = new SourceInspector(new Unpacker()).Inspect(file)) { Assert.Empty(source.Inner); }
        }

        [Theory]
        [InlineData("a.msi", true)]
        [InlineData("folder\\a.msi", true)]
        [InlineData("..\\a.msi", false)]
        [InlineData("folder\\..\\..\\a.msi", false)]
        [InlineData("\\a.msi", false)]
        [InlineData("C:\\a.msi", false)]
        [InlineData("a.msi:hidden", false)]
        [InlineData("", false)]
        public void Never_unpacks_outside_its_folder(string name, bool isAllowed)
        {
            Assert.Equal(isAllowed, FileStore.GetSafeTarget(Root, name) != null);
        }

        [Fact]
        public void Refuses_a_helper_that_is_not_there()
        {
            Assert.Throws<InstallerException>(() => new Unpacker(Path.Combine(Root, "7z.exe")));
        }
    }
}
