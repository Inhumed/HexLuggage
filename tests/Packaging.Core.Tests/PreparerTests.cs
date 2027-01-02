using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Packaging.Installers;
using Packaging.Packages;
using Packaging.Plugins;
using Packaging.Preparer;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>The plugin that prepares installers by rules, with stand-ins for the files of the maker.</summary>
    public class PreparerTests : TemporaryFolder
    {
        private const string SetupIni = "[Startup]\r\nRequireOS=Windows 10\r\n\r\n[Product]\r\nmsi=AcroRead.msi\r\n"
            + "PATCH=Old.msp\r\nCmdLine=/sall\r\n\r\n[Windows 10]\r\nPlatformID=2\r\n";
        private const string Msi = "msi {A}|Adobe Acrobat Reader|Adobe|15.1.0";

        /// <summary>Reads what a stand-in says about itself, because only Windows can read a real MSI.</summary>
        private sealed class StandIns : InstallerFiles
        {
            public string Signer { get; set; } = "Adobe Inc.";
            public bool IsFullyRead { get; set; } = true;

            public override Signature ReadSignature(string path)
            {
                bool isSigned = Signer.Length > 0 && Path.GetFileName(path) != Unsigned;
                return new Signature
                {
                    State = isSigned ? SignatureState.Valid : SignatureState.NotSigned, Signer = Signer
                };
            }

            /// <summary>Files that nobody signed, by their name.</summary>
            public string Unsigned { get; set; } = "";

            public override InstallerInfo ReadInstaller(string path)
            {
                string[] parts = File.ReadAllText(path).Substring("msi ".Length).Split('|');
                return new InstallerInfo
                {
                    Path = path, FileName = Path.GetFileName(path), ProductCode = parts[0],
                    Name = Finding.From(parts[1], "test"), Publisher = Finding.From(parts[2], "test"),
                    Version = Finding.From(parts[3], "test"), OutsideCabinets = new[] { "Data1.cab" }
                };
            }

            /// <summary>Packages in Store format are real ones here, without a signature.</summary>
            public static void WriteStorePackage(string path, string name, string version)
            {
                File.Delete(path);
                using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
                using (var writer = new StreamWriter(archive.CreateEntry("AppxManifest.xml").Open()))
                {
                    writer.Write("<Package xmlns=\"urn:sample\"><Identity Name=\"" + name + "\" Publisher=\"CN=Sample\" "
                        + "Version=\"" + version + "\" /></Package>");
                }
            }

            public override MsiPatchInfo ReadPatch(string path)
            {
                string[] parts = File.ReadAllText(path).Split(' ');
                return MsiPatchInfo.Parse("<P><TargetProduct><TargetProductCode>" + parts[1] + "</TargetProductCode>"
                    + "<UpdatedVersion>" + parts[2] + "</UpdatedVersion></TargetProduct></P>");
            }

            /// <summary>Why Windows Sandbox can't be used.</summary>
            public string SandboxProblem { get; set; } = "";
            /// <summary>The files that the program found when it started.</summary>
            public string[] Seen { get; private set; }
            /// <summary>The folders that the program for Microsoft 365 Apps makes.</summary>
            public string[] DownloadedVersions { get; set; } = { "16.0.20430.20146" };
            /// <summary>What the download was asked for.</summary>
            public string Asked { get; private set; } = "";

            public override string GetDownloadProblem() => SandboxProblem;

            public override void Download(string program, string arguments, int minutes, string folder)
            {
                Asked = Path.GetFileName(program) + " " + arguments + " " + minutes;
                Seen = Directory.GetFiles(folder).Select(Path.GetFileName).OrderBy(name => name).ToArray();
                if (Path.GetFileName(program) == "setup.exe")
                {
                    foreach (string name in DownloadedVersions)
                    {
                        string data = Path.Combine(folder, "Office", "Data", name);
                        Directory.CreateDirectory(data);
                        File.WriteAllText(Path.Combine(data, "i640.cab"), "data");
                    }
                    return;
                }
                if (Path.GetFileName(program) == "vs_SSMS.exe")
                {
                    foreach (KeyValuePair<string, string> file in AlsoDownloads)
                    {
                        File.WriteAllText(Path.Combine(folder, file.Key), file.Value);
                    }
                    return;
                }
                if (Path.GetFileName(program) == "get-bad.exe") { throw new PackageException("It returned 5003."); }
                if (Path.GetFileName(program) == "get-locked.exe") { throw new IOException("It is in use."); }
                File.WriteAllText(Path.Combine(folder, "AcroRead.msi"), Msi);
                File.WriteAllText(Path.Combine(folder, "Data1.cab"), "data");
                foreach (KeyValuePair<string, string> file in AlsoDownloads)
                {
                    File.WriteAllText(Path.Combine(folder, file.Key), file.Value);
                }
            }

            public Dictionary<string, string> AlsoDownloads { get; } = new Dictionary<string, string>();

            public override bool Unpack(string file, string folder)
            {
                ZipFile.ExtractToDirectory(file, folder);
                return IsFullyRead;
            }
        }

        private readonly StandIns reader = new StandIns();
        private readonly List<string> progress = new List<string>();
        private readonly List<string> log = new List<string>();
        private readonly Dictionary<string, string> inside = new Dictionary<string, string>
        {
            ["Files/setup.ini"] = SetupIni, ["Files/AcroRead.msi"] = Msi, ["Files/Data1.cab"] = "data",
            ["Files/Old.msp"] = "patch {A} 24.1.0", ["read.me"] = ""
        };
        private string ownRules = "";

        private static string RulesFolder =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins", "Packager.PrepareInstaller", "Rules");

        private string Work => Path.Combine(Root, "Prepared");

        private string WriteDownload(string name = "AcroRdrDC_en_US.exe")
        {
            string path = Path.Combine(Root, name);
            using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                foreach (KeyValuePair<string, string> file in inside)
                {
                    using (var writer = new StreamWriter(archive.CreateEntry(file.Key).Open()))
                    {
                        writer.Write(file.Value);
                    }
                }
            }
            return path;
        }

        /// <summary>One question, through the same strict reader as in the tool.</summary>
        private PluginAnswer Ask(JToken state, params string[] answers)
        {
            var given = new JObject();
            for (int index = 0; index < answers.Length; index += 2) { given[answers[index]] = answers[index + 1]; }
            var question = new JObject
            {
                ["answers"] = given, ["state"] = state, ["settings"] = new JObject { ["rules"] = ownRules }
            };
            // As it would arrive in the plugin's own program.
            question = JObject.Parse(question.ToString());
            var pages = new PreparerPages(RulesFolder, new PreparedFolders(Work), reader, log.Add);
            return PluginAnswer.Read(pages.Answer(question, progress.Add)
                .ToString(Newtonsoft.Json.Formatting.None), "The answer");
        }

        private PluginAnswer Prepare(string update = "")
        {
            PluginAnswer start = Ask(null);
            PluginAnswer rule = Ask(start.State, "file", WriteDownload());
            Assert.Equal(PluginAnswerKind.Page, rule.Kind);
            return Ask(rule.State, "update", update);
        }

        private string WriteUpdate(string text, string name = "AcroRdrDCUpd25.msp")
        {
            string path = Path.Combine(Root, name);
            File.WriteAllText(path, text);
            return path;
        }

        [Fact]
        public void Puts_the_newest_update_in_the_place_of_the_old_one()
        {
            string update = WriteUpdate("patch {A} 25.1.0");
            PluginAnswer done = Prepare("\"" + update + "\"");
            Assert.Equal("success", done.Result);
            Assert.Equal("Adobe.AcrobatReader 25.1.0", done.IntakeName);
            Assert.StartsWith(Work, done.Folder);
            Assert.Equal(new[] { "AcroRdrDCUpd25.msp", "AcroRead.msi", "Data1.cab", "setup.ini" },
                Directory.GetFiles(done.Folder).Select(Path.GetFileName).OrderBy(name => name));
            Assert.Equal(SetupIni.Replace("Old.msp", "AcroRdrDCUpd25.msp"),
                File.ReadAllText(Path.Combine(done.Folder, "setup.ini")));
            Assert.True(File.Exists(update));
            Assert.Equal(5, progress.Count);
            Assert.Contains(log, line => line.StartsWith("Rule Adobe Acrobat Reader from the plugin, "));
            Assert.Contains(log, line => line.Contains("is signed by Adobe"));
            Assert.StartsWith("Prepared ", log.Last());
        }

        [Fact]
        public void Leaves_the_download_as_it_is_without_an_update()
        {
            PluginAnswer done = Prepare();
            Assert.Equal("Adobe.AcrobatReader 24.1.0", done.IntakeName);
            Assert.Equal(SetupIni, File.ReadAllText(Path.Combine(done.Folder, "setup.ini")));
            Assert.Equal(4, progress.Count);
        }

        [Theory]
        [InlineData("patch {B} 25.1.0", "AcroRdrUpd.msp", "Reader (AcroRead.msi). It has Old.msp now")]
        [InlineData("patch {A} 24.1.0", "AcroRdrUpd.msp", "already has 24.1.0")]
        [InlineData("patch {A} ", "AcroRdrUpd.msp", "doesn't say to which version")]
        [InlineData("patch {A} 25.1.0", "Other.msp", "named like AcroRdr*Upd*.msp or AcrobatDC*Upd*.msp")]
        public void Asks_again_for_an_update_that_does_not_fit(string text, string name, string expected)
        {
            PluginAnswer answer = Prepare(WriteUpdate(text, name));
            Assert.Equal(PluginAnswerKind.Problems, answer.Kind);
            Assert.Contains(expected, answer.Problems["update"]);
            Assert.Empty(Directory.GetDirectories(Work));
        }

        [Theory]
        [InlineData("Files/Data1.cab", null, "*.cab is missing")]
        [InlineData("Files/setup.ini", null, "setup.ini is missing")]
        [InlineData("Files/Old.msp", null, "Old.msp is missing")]
        [InlineData("Files/Old.msp", "patch {B} 24.1.0", "Old.msp is not for AcroRead.msi")]
        [InlineData("Files/AcroRead.msi", "msi {A}|Another App|Adobe|1.0", "The product is \"Another App\"")]
        [InlineData("Files/AcroRead.msi", "msi {A}|Adobe Acrobat Reader|Sample|1.0", "The maker is \"Sample\"")]
        [InlineData("More/setup.ini", "[Product]", "more than once")]
        public void Stops_when_the_download_is_not_as_expected(string file, string text, string expected)
        {
            if (text == null) { inside.Remove(file); }
            else { inside[file] = text; }
            PluginAnswer answer = Prepare();
            Assert.Equal("error", answer.Result);
            Assert.StartsWith("Adobe Acrobat Reader, step ", answer.Text);
            Assert.Contains(expected, answer.Text);
            Assert.Equal("", answer.IntakeName);
            Assert.Empty(Directory.GetDirectories(Work));
        }

        [Fact]
        public void Names_7_Zip_when_parts_could_not_be_opened()
        {
            inside.Remove("Files/setup.ini");
            reader.IsFullyRead = false;
            Assert.Contains("7-Zip", Prepare().Text);
        }

        [Theory]
        [InlineData("AcroRdrDC.exe", "Somebody Else", "signed by Somebody Else")]
        [InlineData("AcroRdrDC.exe", "", "Nobody signed this file")]
        [InlineData("setup.exe", "Adobe Inc.", "No rule is for a file with this name")]
        public void Takes_only_a_download_that_the_rule_is_for(string name, string signer, string expected)
        {
            reader.Signer = signer;
            PluginAnswer answer = Ask(Ask(null).State, "file", WriteDownload(name));
            Assert.Contains(expected, answer.Problems["file"]);
        }

        /// <summary>A folder as the combined download of Acrobat and Reader leaves it, with a file of our own.</summary>
        private string WriteFolder()
        {
            string folder = Path.Combine(Root, "Mine");
            Directory.CreateDirectory(Path.Combine(folder, "Transforms"));
            foreach (KeyValuePair<string, string> file in inside.Where(pair => pair.Key.StartsWith("Files/")))
            {
                File.WriteAllText(Path.Combine(folder, file.Key.Substring("Files/".Length)), file.Value);
            }
            File.WriteAllText(Path.Combine(folder, "Transforms", "setup.ini"), "ours");
            return folder;
        }

        [Fact]
        public void Puts_a_new_update_in_a_copy_of_a_folder_that_was_unpacked_before()
        {
            string folder = WriteFolder();
            PluginAnswer page = Ask(Ask(null).State, "file", "", "folder", folder);
            Assert.StartsWith("Copy the folder", page.Rows[2].Value);
            PluginAnswer done = Ask(page.State, "update", WriteUpdate("patch {A} 25.1.0", "AcrobatDCx64Upd25.msp"));
            Assert.Equal("Adobe.AcrobatReader 25.1.0", done.IntakeName);
            Assert.Equal("ours", File.ReadAllText(Path.Combine(done.Folder, "Transforms", "setup.ini")));
            Assert.Contains("PATCH=AcrobatDCx64Upd25.msp", File.ReadAllText(Path.Combine(done.Folder, "setup.ini")));
            Assert.False(File.Exists(Path.Combine(done.Folder, "Old.msp")));
            Assert.Equal(SetupIni, File.ReadAllText(Path.Combine(folder, "setup.ini")));
            Assert.True(File.Exists(Path.Combine(folder, "Old.msp")));
        }

        [Fact]
        public void Asks_for_the_update_when_it_starts_from_a_folder()
        {
            PluginAnswer page = Ask(Ask(null).State, "file", "", "folder", WriteFolder());
            Assert.Contains("Choose this file", Ask(page.State, "update", "").Problems["update"]);
        }

        [Theory]
        [InlineData("AcroRead.msi")]
        [InlineData("Old.msp")]
        public void Checks_who_signed_the_files_in_a_zip(string unsigned)
        {
            PluginAnswer page = Ask(Ask(null).State, "file", WriteDownload("Acrobat_DC_Web_x64_WWMUI.zip"));
            Assert.Equal("Adobe.AcrobatReader 24.1.0", Ask(page.State, "update", "").IntakeName);
            reader.Unsigned = unsigned;
            Assert.Contains(unsigned + ": Nobody signed this file", Ask(page.State, "update", "").Text);
        }

        [Fact]
        public void Says_that_a_zip_is_damaged()
        {
            string file = WriteDownload("Acrobat_DC_Web_x64_WWMUI.zip");
            reader.IsFullyRead = false;
            Assert.Contains("Download it again", Ask(Ask(Ask(null).State, "file", file).State, "update", "").Text);
        }

        [Theory]
        [InlineData("", "", "file", "or a folder below")]
        [InlineData("a.exe", "Mine", "file", "not both")]
        [InlineData("a.exe", "", "file", "not there")]
        [InlineData("", "Other", "folder", "not there")]
        [InlineData("", ".", "folder", "directly holds setup.ini")]
        public void Wants_one_download_or_one_folder(string file, string folder, string key, string expected)
        {
            WriteFolder();
            PluginAnswer answer = Ask(Ask(null).State, "file", file.Length == 0 ? "" : Path.Combine(Root, file),
                "folder", folder.Length == 0 ? "" : Path.Combine(Root, folder));
            Assert.Contains(expected, answer.Problems[key]);
        }

        [Theory]
        [InlineData("Files/AcroRead.msi", "msi {A}|Another App|Adobe|1.0", "No rule is for Another App by Adobe")]
        [InlineData("Files/AcroRead.msi", null, "no MSI")]
        public void Refuses_a_folder_of_another_product(string file, string text, string expected)
        {
            if (text == null) { inside.Remove(file); }
            else { inside[file] = text; }
            PluginAnswer answer = Ask(Ask(null).State, "file", "", "folder", WriteFolder());
            Assert.Contains(expected, answer.Problems["folder"]);
        }

        private string WriteOwnRule(string name)
        {
            ownRules = Path.Combine(Root, "Own rules");
            Directory.CreateDirectory(ownRules);
            string path = Path.Combine(ownRules, "sample.json");
            File.WriteAllText(path, @"{ ""schemaVersion"": 1, ""name"": """ + name + @""",
                ""intakeName"": ""Sample.App"",
                ""files"": [ ""sample*.exe"" ], ""signers"": [ ""Adobe Inc."" ], ""steps"": [ { ""do"": ""unpack"" },
                { ""do"": ""takeFolder"", ""with"": ""AcroRead.msi"" },
                { ""do"": ""check"", ""product"": ""*"", ""maker"": ""Adobe"" } ] }", new UTF8Encoding(false));
            return path;
        }

        [Fact]
        public void Follows_an_own_rule_only_as_it_was_shown()
        {
            WriteOwnRule("Sample App");
            PluginAnswer page = Ask(Ask(null).State, "file", WriteDownload("sample-1.exe"));
            Assert.Contains("sample.json in your own folder", page.Rows[1].Value);
            Assert.Equal("Sample.App 24.1.0", Ask(page.State).IntakeName);
            WriteOwnRule("Changed App");
            Assert.Contains("changed in the meantime", Ask(page.State).Text);
        }

        private void WriteDownloadRule(string arguments = "--layout {folder}", string files = "get-*.exe")
        {
            string path = WriteOwnRule("Sample App");
            string text = File.ReadAllText(path).Replace("sample*.exe", files).Replace("{ \"do\": \"unpack\" }",
                "{ \"do\": \"download\", \"arguments\": \"" + arguments + "\", \"minutes\": 90 }");
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        [Fact]
        public void Lets_the_program_of_the_maker_download_its_files()
        {
            WriteDownloadRule();
            PluginAnswer page = Ask(Ask(null).State, "file", WriteDownload("get-app.exe"));
            Assert.Contains("in Windows Sandbox, with internet", page.Rows[2].Value);
            Assert.EndsWith("--layout {folder}", page.Rows[2].Value);
            Assert.Equal("", reader.Asked);
            Assert.Equal("Sample.App 15.1.0", Ask(page.State).IntakeName);
            Assert.Equal("get-app.exe --layout {folder} 90", reader.Asked);
            Assert.Contains("Starting get-app.exe in Windows Sandbox with: --layout {folder}", log);
            Assert.Contains("get-app.exe ended, and 2 files are in the folder", log);
        }

        [Fact]
        public void Starts_no_program_of_somebody_else()
        {
            WriteDownloadRule();
            string file = WriteDownload("get-app.exe");
            PluginAnswer page = Ask(Ask(null).State, "file", file);
            // Changed after the page was shown.
            reader.Signer = "Somebody Else";
            Assert.Contains("signed by Somebody Else", Ask(page.State).Text);
            Assert.Contains("signed by Somebody Else", Ask(Ask(null).State, "file", file).Problems["file"]);
            Assert.Equal("", reader.Asked);
        }

        [Fact]
        public void Says_why_a_download_did_not_work()
        {
            WriteDownloadRule();
            Assert.Contains("step 1 (download): It returned 5003.",
                Ask(Ask(Ask(null).State, "file", WriteDownload("get-bad.exe")).State).Text);
            Assert.Empty(Directory.GetFileSystemEntries(Work));
            Assert.Contains("It is in use. (code 0x8",
                Ask(Ask(Ask(null).State, "file", WriteDownload("get-locked.exe")).State).Text);
            Assert.Contains(log, line => line.StartsWith("Error: ") && line.Contains("IOException"));
            reader.SandboxProblem = "Windows Sandbox is not on this PC.";
            Assert.Contains("not on this PC",
                Ask(Ask(null).State, "file", WriteDownload("get-app.exe")).Problems["file"]);
        }

        [Fact]
        public void Takes_files_that_were_downloaded_before_without_starting_anything()
        {
            WriteDownloadRule();
            reader.SandboxProblem = "Windows Sandbox is not on this PC.";
            string folder = Path.Combine(Root, "Before");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "AcroRead.msi"), Msi.Replace("Adobe Acrobat Reader", "Sample"));
            File.WriteAllText(Path.Combine(folder, "Data1.cab"), "data");
            PluginAnswer done = Ask(Ask(Ask(null).State, "file", "", "folder", folder).State);
            Assert.Equal("Sample.App 15.1.0", done.IntakeName);
            Assert.Equal("", reader.Asked);
            Assert.Contains("AcroRead.msi is signed by Adobe Inc.", log);
        }

        /// <summary>A product that a program installs, with its version in another file.</summary>
        private void WriteProgramRule(string check = "\"program\": \"get-app.exe\", \"versionFile\": \"Catalog.json\", "
            + "\"versionEntry\": \"info.shown\"")
        {
            WriteDownloadRule();
            string path = Path.Combine(ownRules, "sample.json");
            string text = File.ReadAllText(path)
                .Replace("{ \"do\": \"takeFolder\", \"with\": \"AcroRead.msi\" },", "")
                .Replace("\"product\": \"*\"", "\"product\": \"Installer*\", " + check);
            File.WriteAllText(path, text, new UTF8Encoding(false));
            reader.AlsoDownloads["get-app.exe"] = "msi |Installer|Adobe|17.2.0";
            reader.AlsoDownloads["Catalog.json"] = "{ \"info\": { \"shown\": \"22.1.3\" }, \"more\": [ 1 ] }";
        }

        private PluginAnswer DownloadProgram()
        {
            PluginAnswer page = Ask(Ask(null).State, "file", Path.Combine(Root, "get-app.exe"));
            return Ask(page.State);
        }

        [Fact]
        public void Takes_the_version_of_a_product_without_an_MSI_from_the_files_of_the_maker()
        {
            WriteProgramRule();
            WriteDownload("get-app.exe");
            PluginAnswer done = DownloadProgram();
            Assert.Equal("Sample.App 22.1.3", done.IntakeName);
            Assert.StartsWith("Sample App 22.1.3", done.Text);
            WriteProgramRule("\"program\": \"get-app.exe\"");
            Assert.Equal("Sample.App 17.2.0", DownloadProgram().IntakeName);
        }

        [Theory]
        [InlineData("get-app.exe", "msi |Another|Adobe|1.0", "The product is \"Another\"")]
        [InlineData("get-app.exe", "msi |Installer|Somebody|1.0", "The maker is \"Somebody\"")]
        [InlineData("get-app.exe", null, "get-app.exe is missing")]
        [InlineData("Catalog.json", null, "Catalog.json is missing")]
        [InlineData("Catalog.json", "{ \"info\": \"22.1.3\" }", "has no version in info.shown")]
        [InlineData("Catalog.json", "{ \"info\": { \"shown\": \"new\" } }", "has no version in info.shown")]
        [InlineData("Catalog.json", "{ \"info\"", "can't be read")]
        public void Stops_when_a_product_without_an_MSI_is_not_as_expected(string file, string text, string expected)
        {
            WriteProgramRule();
            WriteDownload("get-app.exe");
            if (text == null) { reader.AlsoDownloads.Remove(file); }
            else { reader.AlsoDownloads[file] = text; }
            PluginAnswer answer = DownloadProgram();
            Assert.Equal("error", answer.Result);
            Assert.Contains(expected, answer.Text);
        }

        [Fact]
        public void Finds_the_rule_for_a_folder_by_its_program_and_checks_who_signed_it()
        {
            WriteProgramRule();
            string folder = Path.Combine(Root, "Before");
            Directory.CreateDirectory(folder);
            foreach (KeyValuePair<string, string> file in reader.AlsoDownloads)
            {
                File.WriteAllText(Path.Combine(folder, file.Key), file.Value);
            }
            PluginAnswer page = Ask(Ask(null).State, "file", "", "folder", folder);
            Assert.Equal("Sample.App 22.1.3", Ask(page.State).IntakeName);
            reader.Unsigned = "get-app.exe";
            Assert.Contains("get-app.exe: Nobody signed this file", Ask(page.State).Text);
            File.WriteAllText(Path.Combine(folder, "get-app.exe"), "msi |Another|Adobe|1.0");
            Assert.Contains("No rule is for Another by Adobe",
                Ask(Ask(null).State, "file", "", "folder", folder).Problems["folder"]);
        }

        [Theory]
        [InlineData("\"program\": \"get-app.exe\", \"versionFile\": \"a.json\"", "both versionFile and versionEntry")]
        [InlineData("\"versionFile\": \"a.json\", \"versionEntry\": \"a\"", "together with a program")]
        [InlineData("\"program\": \"..\\\\get-app.exe\"", "without a folder")]
        public void Refuses_a_check_that_could_not_be_right(string check, string expected)
        {
            WriteProgramRule(check);
            Assert.Contains(expected, Ask(null).Text);
        }

        [Theory]
        [InlineData("--quiet", "get-*.exe", "the arguments need {folder}")]
        [InlineData("--layout {folder}", "get-*.zip", "can't start a .zip")]
        public void Refuses_a_download_that_could_not_be_right(string arguments, string files, string expected)
        {
            WriteDownloadRule(arguments, files);
            Assert.Contains(expected, Ask(null).Text);
        }

        [Fact]
        public void Prepares_SQL_Server_Management_Studio()
        {
            // The names and the two versions are those of Microsoft's files of December 2026.
            reader.Signer = "Microsoft Corporation";
            foreach (string name in new[] { "Layout.json", "ChannelManifest.json", "vs_installer.opc", "vs_setup.exe" })
            {
                reader.AlsoDownloads[name] = "{}";
            }
            reader.AlsoDownloads["vs_SSMS.exe"] = "msi |Microsoft SQL Server Management Studio|Microsoft Corporation|"
                + "18.13.12514.329";
            reader.AlsoDownloads["Catalog.json"] = "{ \"info\": { \"id\": \"SSMS/22.13.2+12514.329\", "
                + "\"productDisplayVersion\": \"22.13.2\" } }";
            PluginAnswer page = Ask(Ask(null).State, "file", WriteDownload("vs_SSMS.exe"));
            PluginAnswer done = Ask(page.State);
            Assert.Equal("Microsoft.SSMS 22.13.2", done.IntakeName);
            PreparedInstaller left = PreparedInstaller.TryRead(done.Folder);
            Assert.Equal("vs_SSMS.exe 22.13.2 Microsoft Corporation", left.Main + " " + left.Version + " "
                + left.Publisher);
            Assert.StartsWith("--noWeb --quiet", left.InstallArguments);
            Assert.Equal("vs_SSMS.exe --layout {folder} --lang en-US --quiet --wait 180", reader.Asked);
        }

        private const string TeamsProgram = "msi |Microsoft Teams Direct Installer|Microsoft Corporation|1.0.2508703";

        private PluginAnswer PrepareTeams(string app = "MSTeams", string version = "26334.1708.5530.6563",
            string name = "MSTeams-x64 (1).msix")
        {
            reader.Signer = "Microsoft Corporation";
            string program = Path.Combine(Root, "teamsbootstrapper.exe"), package = Path.Combine(Root, name);
            File.WriteAllText(program, TeamsProgram);
            StandIns.WriteStorePackage(package, app, version);
            return Ask(Ask(Ask(null).State, "file", program).State, "package", package);
        }

        [Fact]
        public void Prepares_Microsoft_Teams()
        {
            PluginAnswer done = PrepareTeams();
            Assert.Equal("Microsoft.Teams 26334.1708.5530.6563", done.IntakeName);
            Assert.Equal(new[] { "MSTeams-x64.msix", "Packager.Prepared.json", "teamsbootstrapper.exe" },
                Directory.GetFiles(done.Folder).Select(Path.GetFileName).OrderBy(file => file));
            PreparedInstaller left = PreparedInstaller.TryRead(done.Folder);
            Assert.Equal("teamsbootstrapper.exe MSTeams -x", left.Main + " " + left.StoreApp + " "
                + left.UninstallArguments);
            Assert.Equal("-p -o \"{files}\\MSTeams-x64.msix\"", left.InstallArguments);
            Assert.Equal("Microsoft Teams Meeting Add-in for Microsoft Office", Assert.Single(left.AlsoRemove));
            Assert.Equal("", reader.Asked);
            Assert.Contains("MSTeams-x64.msix is signed by Microsoft Corporation", log);
        }

        [Theory]
        [InlineData("Other.App", "1.0.0.0", "MSTeams-x64.msix", "The app in MSTeams-x64.msix is \"Other.App\"")]
        [InlineData("MSTeams", "new", "MSTeams-x64.msix", "MSTeams-x64.msix is damaged")]
        public void Takes_only_Teams_itself(string app, string version, string name, string expected)
        {
            PluginAnswer answer = PrepareTeams(app, version, name);
            Assert.Equal("error", answer.Result);
            Assert.Contains(expected, answer.Text);
        }

        [Fact]
        public void Puts_a_newer_Teams_in_a_copy_of_the_folder_from_before()
        {
            string before = PrepareTeams().Folder;
            string newer = Path.Combine(Root, "MSTeams-x64.msix");
            StandIns.WriteStorePackage(newer, "MSTeams", "26400.1.2.3");
            JToken rule = Ask(Ask(null).State, "file", "", "folder", before).State;
            Assert.Contains("Without it, the folder stays", Ask(rule, "package", "").Problems["package"]);
            Assert.Equal("Microsoft.Teams 26400.1.2.3", Ask(rule, "package", newer).IntakeName);
            Assert.Contains("named like MSTeams-x64*.msix", Ask(rule, "package", Path.Combine(before,
                "teamsbootstrapper.exe")).Problems["package"]);
            reader.Unsigned = "MSTeams-x64.msix";
            Assert.Contains("Nobody signed", Ask(rule, "package", newer).Problems["package"]);
        }

        [Theory]
        [InlineData("\"storeApp\": \"MSTeams\"", "\"versionFolder\": \"a\"", "both storePackage and storeApp")]
        [InlineData("\"storeApp\": \"MSTeams\"", "\"storeApp\": \"MSTeams\", \"versionFolder\": \"a\"", "only have one")]
        [InlineData("\"uninstallArguments\": \"-x\",", "", "needs a package with uninstallArguments")]
        [InlineData("\"storePackage\": \"MSTeams-x64.msix\"", "\"storePackage\": \"..\\\\a.msix\"", "without a folder")]
        public void Refuses_a_rule_for_Store_format_that_could_not_be_right(string from, string to, string expected)
        {
            string text = File.ReadAllText(Path.Combine(RulesFolder, "microsoft-teams.json"));
            Assert.Contains(from, text);
            Assert.Contains(expected, Assert.Throws<PackageException>(() => Rule.Parse(text.Replace(from, to), "It"))
                .Message);
        }

        /// <summary>The tool from Microsoft that downloads the apps, with stand-ins in it.</summary>
        private string WriteOfficeTool()
        {
            reader.Signer = "Microsoft Corporation";
            inside.Clear();
            inside["setup.exe"] = "msi |Microsoft Office|Microsoft Corporation|16.0.1";
            return WriteDownload("officedeploymenttool_1-2.exe");
        }

        private PluginAnswer PrepareOffice(string configuration = "")
        {
            string file = Path.Combine(Root, "officedeploymenttool_1-2.exe");
            PluginAnswer page = Ask(Ask(null).State, "file", File.Exists(file) ? file : WriteOfficeTool());
            return Ask(page.State, "configuration", configuration);
        }

        [Fact]
        public void Lets_a_program_from_the_download_get_the_rest()
        {
            PluginAnswer done = PrepareOffice();
            Assert.Equal("success", done.Result);
            Assert.Equal("/configure \"{files}\\Install.xml\"",
                PreparedInstaller.TryRead(done.Folder).InstallArguments);
            Assert.Equal("Microsoft.365Apps 16.0.20430.20146", done.IntakeName);
            Assert.Equal("setup.exe /download Install.xml 180", reader.Asked);
            Assert.Equal(new[] { "Install.xml", "setup.exe" }, reader.Seen);
            string text = File.ReadAllText(Path.Combine(done.Folder, "Install.xml"));
            Assert.Contains("<Display Level=\"None\" />", text);
            Assert.DoesNotContain("AcceptEULA", text);
        }

        [Fact]
        public void Keeps_an_own_configuration_apart_from_what_would_not_work()
        {
            string own = Path.Combine(Root, "Ours.xml");
            File.WriteAllText(own, "<Configuration>\r\n  <Add SourcePath=\"\\\\server\\share\" Channel=\"Current\">"
                + "<Product ID=\"VisioProRetail\" /></Add>\r\n  <Display Level=\"Full\" AcceptEULA=\"TRUE\" />\r\n"
                + "</Configuration>");
            string before = File.ReadAllText(own);
            string text = File.ReadAllText(Path.Combine(PrepareOffice(own).Folder, "Install.xml"));
            Assert.Equal("<Configuration>\n  <Add Channel=\"Current\"><Product ID=\"VisioProRetail\" /></Add>\n"
                + "  <Display Level=\"None\" AcceptEULA=\"TRUE\" />\n</Configuration>", text.Replace("\r\n", "\n"));
            Assert.Equal(before, File.ReadAllText(own));
            File.WriteAllText(own, "<Configuration><Add /></Configuration>");
            Assert.Contains("<Display Level=\"None\" />",
                File.ReadAllText(Path.Combine(PrepareOffice(own).Folder, "Install.xml")));
        }

        [Theory]
        [InlineData("<Configuration>")]
        [InlineData("<!DOCTYPE a [ <!ENTITY b SYSTEM \"file:///c:/x\"> ]><Configuration>&b;</Configuration>")]
        public void Starts_nothing_with_a_configuration_that_can_not_be_read(string text)
        {
            string own = Path.Combine(Root, "Ours.xml");
            File.WriteAllText(own, text);
            PluginAnswer answer = PrepareOffice(own);
            Assert.Contains("Install.xml can't be read", answer.Text);
            Assert.Equal("", reader.Asked);
        }

        [Fact]
        public void Starts_no_program_in_the_download_that_somebody_else_signed()
        {
            WriteOfficeTool();
            reader.Unsigned = "setup.exe";
            Assert.Contains("setup.exe: Nobody signed this file", PrepareOffice().Text);
            Assert.Equal("", reader.Asked);
        }

        [Theory]
        [InlineData("no folder named after the version", "Other")]
        [InlineData("more than one version", "16.0.1.1", "16.0.1.2")]
        public void Wants_exactly_one_version(string expected, params string[] versions)
        {
            reader.DownloadedVersions = versions;
            Assert.Contains(expected, PrepareOffice().Text);
        }

        [Fact]
        public void Takes_a_folder_with_everything_as_it_is()
        {
            string folder = Path.Combine(Root, "Before");
            CopyAll(PrepareOffice().Folder, folder);
            File.WriteAllText(Path.Combine(folder, "Install.xml"), "ours");
            reader.SandboxProblem = "Windows Sandbox is not on this PC.";
            reader.DownloadedVersions = new[] { "16.0.99999.1" };
            PluginAnswer done = Ask(Ask(Ask(null).State, "file", "", "folder", folder).State, "configuration", "");
            Assert.Equal("Microsoft.365Apps 16.0.20430.20146", done.IntakeName);
            Assert.Equal("ours", File.ReadAllText(Path.Combine(done.Folder, "Install.xml")));
        }

        private static void CopyAll(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(from))
            {
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
            }
            foreach (string folder in Directory.GetDirectories(from))
            {
                CopyAll(folder, Path.Combine(to, Path.GetFileName(folder)));
            }
        }

        [Theory]
        [InlineData("\"program\": \"setup.exe\", \"arguments\"", "\"arguments\"", "need {folder}")]
        [InlineData("{ \"do\": \"unpack\" },", "", "must start with")]
        [InlineData("\"when\": \"configuration\"", "\"when\": \"other\"", "uses other before")]
        [InlineData("\"files\": [ \"*.xml\" ]", "\"files\": [ \"*.exe\" ]", "needs signers")]
        [InlineData("\"saveAs\": \"Install.xml\"", "\"saveAs\": \"..\\\\Install.xml\"", "without a folder")]
        [InlineData("\"name\": \"Level\"", "\"name\": \"a b\"", "can't be used")]
        [InlineData("\"versionFolder\": \"Office", "\"versionFolder\": \"..", "versionFolder must be")]
        [InlineData("\"versionFolder\": \"Office", "\"versionFolder\": \"C:", "versionFolder must be")]
        [InlineData("\"installArguments\"", "\"command\"", "unknown entry command")]
        public void Refuses_a_rule_that_could_start_or_change_something_else(string from, string to, string expected)
        {
            string text = File.ReadAllText(Path.Combine(RulesFolder, "microsoft-365-apps.json"));
            Assert.Contains(from, text);
            var error = Assert.Throws<PackageException>(() => Rule.Parse(text.Replace(from, to), "The rule"));
            Assert.Contains(expected, error.Message);
        }

        [Fact]
        public void Deletes_results_of_earlier_days()
        {
            string old = new PreparedFolders(Work).Create();
            File.SetLastWriteTime(old + ".prepared", DateTime.Now.AddDays(-2));
            string folder = Prepare().Folder;
            Assert.False(Directory.Exists(old));
            Assert.True(Directory.Exists(folder));
        }

        [Theory]
        [InlineData("\"unpack\"", "\"run\"", "doesn't know: run")]
        [InlineData("\"with\"", "\"folder\"", "folder")]
        [InlineData("\"setup.ini\" }", "\"..\\\\setup.ini\" }", "without a folder")]
        [InlineData("\"with\": \"setup.ini\"", "\"with\": \"..\"", "without a folder")]
        [InlineData("\"when\": \"update\"", "\"when\": \"other\"", "uses other before")]
        [InlineData("\"key\": \"update\"", "\"key\": \"Up date\"", "small letter")]
        [InlineData("\"value\": \"{update}\"", "\"value\": \"a\\nb\"", "can't be used")]
        [InlineData("\"schemaVersion\": 1", "\"schemaVersion\": 2", "schemaVersion must be 1")]
        [InlineData("{ \"do\": \"unpack\" },", "", "must start with")]
        public void Refuses_a_rule_with_a_mistake(string from, string to, string expected)
        {
            string text = File.ReadAllText(Path.Combine(RulesFolder, "adobe-acrobat-reader.json"));
            Assert.Contains(from, text);
            var error = Assert.Throws<PackageException>(() => Rule.Parse(text.Replace(from, to), "The rule"));
            Assert.Contains(expected, error.Message);
        }

        [Theory]
        [InlineData("[A]\r\nx=1\r\n[B]\r\nX = 2\r\n", "[A]\r\nx=1\r\n[B]\r\nx=9\r\n")]
        [InlineData("[A]\nx=1\n[B]\n[C]\nx=3", "[A]\nx=1\n[B]\nx=9\n[C]\nx=3")]
        public void Changes_only_the_line_in_the_right_part(string text, string expected)
        {
            Assert.Equal(expected, IniText.SetIn(text, "b", "x", "9"));
        }

        [Fact]
        public void Keeps_the_encoding_of_an_ini_file()
        {
            string path = Path.Combine(Root, "a.ini");
            foreach (byte[] mark in new[] { new byte[0], new byte[] { 0xEF, 0xBB, 0xBF } })
            {
                byte[] name = { (byte)'n', (byte)'=', 0xC3, 0xA9, (byte)'\n' };
                byte[] start = mark.Concat(Encoding.ASCII.GetBytes("[A]\n")).ToArray();
                File.WriteAllBytes(path, start.Concat(name).ToArray());
                IniText.Set(path, "A", "x", "1");
                Assert.Equal(start.Concat(Encoding.ASCII.GetBytes("x=1\n")).Concat(name), File.ReadAllBytes(path));
            }
        }

        [Fact]
        public void Has_a_manifest_that_the_tool_accepts()
        {
            Plugin plugin = Plugin.Read(Path.GetDirectoryName(RulesFolder));
            Assert.Equal("Packager.PrepareInstaller", plugin.Id);
            Assert.All(Rule.ReadAll(RulesFolder, true), rule => Assert.DoesNotContain(' ', rule.IntakeName));
        }
    }
}
