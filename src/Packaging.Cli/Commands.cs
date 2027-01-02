using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Packaging.Installers;
using Packaging.Packages;
using Packaging.Plugins;

namespace Packaging.Cli
{
    /// <summary>What each command does. The work itself is in Packaging.Core.</summary>
    internal sealed partial class Commands
    {
        private const int Done = 0;
        private const int DoneWithProblems = 1;

        public static readonly string[] Switches = { "--create", "--run-exe", "--run-msi", "--replace",
            "--shortcut-on-request", "--shortcut-for-everyone", "--keep-installer-shortcut", "--allow-changes",
            "--without-wrapper", "--tool", "--build", "--skip-if-installed", "--add-to-path", "--accept-license",
            "--allow-repair", "--firewall-before-install", "--replace-firewall-rules", "--yes",
            "--install-as-user", "--refuse-when-app-open", "--install-after-wait", "--stop-for-restart" };

        public static readonly string[] ValueOptions =
        {
            "--main", "--app-name", "--app-version", "--name", "--type", "--packages", "--install-arguments",
            "--property", "--uninstall-name", "--uninstall-arguments", "--detect-file", "--minimum-version",
            "--also-detect", "--transform", "--timeout", "--desktop-shortcut", "--shortcut-name", "--unpacker",
            "--to", "--note", "--download-address", "--instructions", "--latest-version", "--set", "--clear",
            "--packing-tool", "--remove-after-run", "--install-folder", "--closed-folder", "--checksum-folder",
            "--refuse-when-open", "--refuse-when-busy", "--wait", "--free-space", "--try-again-hours",
            "--try-again-days", "--updater", "--updater-reason", "--template", "--leave-out", "--remove-older", "--script", "--firewall",
            "--copy-to", "--fingerprint", "--answer"
        };

        private readonly CommandLine line;
        private readonly UserSettings settings;
        private readonly string toolFolder;
        private readonly TextWriter output;

        private readonly PluginStore plugins;

        /// <summary>Gets lines for the tool's own log, with their level.</summary>
        public Action<string, string> WriteLog { private get; set; } = delegate { };

        /// <param name="line">What was typed.</param>
        /// <param name="settings">This person's settings.</param>
        /// <param name="toolFolder">The folder of this program, with the wrapper.</param>
        /// <param name="output">Gets what the command says.</param>
        /// <param name="plugins">The approved plugins. Null for the ones on this PC.</param>
        public Commands(CommandLine line, UserSettings settings, string toolFolder, TextWriter output,
            PluginStore plugins = null)
        {
            this.plugins = plugins ?? new PluginStore(PluginStore.DefaultFolder);
            this.line = line;
            this.settings = settings;
            this.toolFolder = toolFolder;
            this.output = output;
        }

        /// <summary>Scans each package. Null scans nothing, which is for the tests.</summary>
        internal VirusScanner Scanner { get; set; }

        public Func<int> Find(string name)
        {
            switch (name)
            {
                case "folder": return ChooseFolder;
                case "inspect": return Inspect;
                case "arguments": return ListArguments;
                case "build": return Build;
                case "update": return Update;
                case "rebuild": return Rebuild;
                case "updates": return ListUpdates;
                case "details": return ShowDetails;
                case "export": return Export;
                case "import": return Import;
                case "check": return Check;
                case "list": return List;
                case "publish": return Publish;
                case "rollback": return Rollback;
                case "status": return SetStatus;
                case "intune": return MakeIntuneFiles;
                case "intune-settings": return () => ShowDeliverySettings(isBmc: false);
                case "bmc": return MakeBmcRules;
                case "intune-defaults": return ShowIntuneDefaults;
                case "bmc-settings": return () => ShowDeliverySettings(isBmc: true);
                case "bmc-setup": return SetUpBmc;
                case "template": return RunTemplateCommand;
                case "intake": return RunIntakeCommand;
                case "plugin": return RunPluginCommand;
                case "": throw new UsageException("No command was given");
                default: throw new UsageException("Unknown command: " + name);
            }
        }

        private int ChooseFolder()
        {
            line.Allow("--create");
            string path = GetOnlyValue("a folder");
            PackagesFolder folder = line.Has("--create") ? PackagesFolder.Create(path) : PackagesFolder.Open(path);
            settings.SetPackagesFolder(folder.Path);
            output.WriteLine("Your Packages folder is now " + folder.Path);
            return Done;
        }

        private int Inspect()
        {
            line.Allow("--main", "--run-exe", "--run-msi", "--unpacker");
            using (Source source = ReadSource())
            {
                WriteInstaller("Chosen file", source.Outer);
                foreach (InstallerInfo inner in source.Inner) { WriteInstaller("MSI inside", inner); }
                output.WriteLine();
                Write("Runs", source.Main.FileName);
                Write("Version", Describe(source.Version));
                foreach (string patch in source.Patches) { Write("Patch", patch); }
                foreach (string transform in source.Transforms) { Write("Transform", transform); }
                WriteNotes(source);
            }
            return Done;
        }

        private int ListArguments()
        {
            line.Allow();
            InstallerInfo info = InstallerReader.Read(GetOnlyValue("an installer"));
            IReadOnlyList<ArgumentEntry> entries = ArgumentFinder.Find(info);
            output.WriteLine(info.FileName + ": " + DescribeKind(info));
            foreach (IGrouping<string, ArgumentEntry> group in entries.GroupBy(entry => entry.Source))
            {
                output.WriteLine();
                output.WriteLine(group.Key + (group.First().IsCertain ? "" : " (possible, not proven)"));
                foreach (ArgumentEntry entry in group)
                {
                    output.WriteLine("  " + entry.Text + (entry.Meaning.Length > 0 ? "   " + entry.Meaning : ""));
                }
            }
            if (entries.Count == 0) { output.WriteLine("None found. The installer may still accept some."); }
            return Done;
        }

        private int Build()
        {
            PackagesFolder packages = OpenPackages();
            PackageOptions options = ReadOptions();
            if (options.Use != PackageUse.Wrapper) { return BuildPlain(packages, options); }
            using (Source source = ReadSource())
            {
                UpdaterRules rules = UpdaterRules.Load(toolFolder, packages.Path);
                UpdaterRule rule = rules.Find(source, options.AppName);
                options.Updater = ReadUpdater(rule);
                ApplyTemplate(packages, options, source, rule);
                CheckStart(options);
                PackagePlan plan = PackagePlan.Create(source, options);
                BuildResult result = new PackageBuilder(packages, OpenWrapper(), Scanner)
                    .Build(source, plan, options.Replace);
                Write("Package", plan.Name);
                Write("Signed by", DescribeSignature(source.Outer.Signature));
                foreach (KeyValuePair<string, Finding> pair in plan.Findings.Where(pair => pair.Key != "name"))
                {
                    Write(char.ToUpperInvariant(pair.Key[0]) + pair.Key.Substring(1), Describe(pair.Value));
                }
                WriteNotes(source);
                WriteUpdaterNotes(options.Updater, rules);
                string forUser = options.InstallAsUser ? PackagePlan.GetUserWarning(source.Main) : "";
                if (forUser.Length > 0) { WriteNote(forUser); }
                if (plan.Findings["uninstall"].Certainty == Certainty.Missing)
                {
                    WriteNote("No way to uninstall is known, so the package does not offer Uninstall.");
                }
                WriteCheck(result.Check);
                output.WriteLine();
                output.WriteLine("Built: " + result.PackageFolder);
                output.WriteLine("Next: test it on a test PC, then publish it. Values marked (suggested) need a look.");
                return Done;
            }
        }

        private int BuildPlain(PackagesFolder packages, PackageOptions options)
        {
            // The wrapper does the rest of what build can do.
            line.Allow("--packages", "--type", "--name", "--app-name", "--app-version", "--replace",
                "--without-wrapper", "--tool");
            return BuildPlain(packages, PlainSource.Read(GetOnlyValue("a file or folder")), options);
        }

        private int BuildPlain(PackagesFolder packages, PlainSource source, PackageOptions options)
        {
            BuildResult result = new PackageBuilder(packages, OpenWrapper(), Scanner).BuildPlain(source, options);
            if (source.Main != null) { Write("Signed by", DescribeSignature(source.Main.Signature)); }
            WriteCheck(result.Check);
            output.WriteLine("Built: " + result.PackageFolder);
            output.WriteLine("Next: test it, then publish it. The files are exactly as you made them.");
            return Done;
        }

        private int Check()
        {
            line.Allow();
            CheckResult result = new PackageChecker(OpenWrapper()).Check(GetOnlyValue("a package folder"));
            foreach (string problem in result.Problems) { output.WriteLine("Problem: " + problem); }
            WriteCheck(result);
            output.WriteLine(result.Problems.Count == 0 ? "The package is complete and unchanged."
                : "The package has " + result.Problems.Count + " problem(s).");
            return result.Problems.Count == 0 ? Done : DoneWithProblems;
        }

        private PackagesFolder OpenPackages() => PackagesFolder.Open(GetPackagesPath());

        private PackagePublisher CreatePublisher(PackagesFolder packages)
        {
            return new PackagePublisher(packages, new PackageChecker(OpenWrapper()), Scanner);
        }

        private Source ReadSource()
        {
            if (line.Has("--run-exe") && line.Has("--run-msi"))
            {
                throw new UsageException("--run-exe and --run-msi don't go together");
            }
            Source source = ReadSource(GetOnlyValue("an installer or folder"));
            if (line.Has("--run-exe")) { source.ChooseMain(runOuter: true); }
            else if (line.Has("--run-msi")) { source.ChooseMain(runOuter: false); }
            bool runsMsi = source.Main.Kind == InstallerKind.Msi;
            string wrong = line.Has("--run-msi") && !runsMsi ? "--run-msi: no MSI was found that can run instead of "
                : line.Has("--run-exe") && runsMsi ? "--run-exe: there is no EXE that can run instead of " : "";
            if (wrong.Length == 0) { return source; }
            string name = source.Main.FileName;
            source.Dispose();
            throw new InstallerException(wrong + name + ".");
        }

        private Source ReadSource(string path)
        {
            string main = line.Get("--main") ?? "";
            if (main.Length > 0 && !Directory.Exists(path)
                && !main.Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))
            {
                throw new UsageException("--main names a file in a folder, so choose the folder instead of one file");
            }
            return CreateInspector().Inspect(path, main);
        }

        private SourceInspector CreateInspector() => new SourceInspector(new Unpacker(FindHelper()));

        private string FindHelper()
        {
            string chosen = line.Get("--unpacker");
            if (chosen == null) { return settings.FindSevenZip(); }
            return chosen.Equals("none", StringComparison.OrdinalIgnoreCase) ? null : chosen;
        }

        private WrapperFiles OpenWrapper() => new WrapperFiles(Path.Combine(toolFolder, "Package"));

        private string GetPackagesPath()
        {
            string path = line.Get("--packages") ?? settings.GetPackagesFolder();
            if (path.Length > 0) { return path; }
            throw new PackageException("Choose your Packages folder first: packager folder <path> --create");
        }

        private StartConditions ReadStart()
        {
            var usual = new StartConditions();
            return new StartConditions
            {
                WhenAppOpen = line.Has("--refuse-when-app-open"),
                WaitMinutes = ReadNumber("--wait") ?? usual.WaitMinutes,
                GoOnAfterWait = line.Has("--install-after-wait"),
                Busy = line.GetAll("--refuse-when-busy").Select(ReadBusyCheck).ToArray(),
                FreeSpaceMB = ReadNumber("--free-space"),
                StopForRestart = line.Has("--stop-for-restart"),
                RetryHours = ReadNumber("--try-again-hours") ?? usual.RetryHours,
                RetryDays = ReadNumber("--try-again-days") ?? usual.RetryDays
            };
        }

        private static string ReadBusyCheck(string text)
        {
            return StartConditions.BusyChecks.FirstOrDefault(check =>
                check.Equals(text, StringComparison.OrdinalIgnoreCase)) ?? throw new UsageException(
                    "--refuse-when-busy needs presentation, microphone or battery");
        }

        private UpdaterChoice ReadUpdater(UpdaterRule rule)
        {
            string answer = line.Get("--updater");
            string reason = line.Get("--updater-reason") ?? "";
            if (answer == null)
            {
                if (reason.Length > 0) { throw new UsageException("--updater-reason needs --updater on"); }
                return UpdaterChoice.Suggest(rule);
            }
            if (!UpdaterAnswers.TryGetValue(answer, out UpdaterAnswer known))
            {
                throw new UsageException("--updater needs " + string.Join(", ", UpdaterAnswers.Keys));
            }
            bool staysOn = known == UpdaterAnswer.LeaveOn;
            if (staysOn != reason.Length > 0)
            {
                throw new UsageException(staysOn ? "--updater on needs --updater-reason"
                    : "--updater-reason needs --updater on");
            }
            return new UpdaterChoice { Answer = known, Reason = reason, Rule = rule };
        }

        private static readonly Dictionary<string, UpdaterAnswer> UpdaterAnswers =
            new Dictionary<string, UpdaterAnswer>(StringComparer.OrdinalIgnoreCase)
            {
                ["off"] = UpdaterAnswer.TurnOff, ["none"] = UpdaterAnswer.None, ["policy"] = UpdaterAnswer.Policy,
                ["on"] = UpdaterAnswer.LeaveOn
            };

        private void WriteUpdaterNotes(UpdaterChoice updater, UpdaterRules rules)
        {
            foreach (string problem in rules.Problems) { WriteNote("A rule for updaters was left out. " + problem); }
            if (updater.Answer == UpdaterAnswer.Unknown)
            {
                WriteNote("The tool doesn't know whether this app updates itself. Look, and use --updater to say what "
                    + "the package does about it.");
            }
            if (updater.Answer != UpdaterAnswer.TurnOff) { return; }
            WriteNote("The package turns off the app's own updates. " + UpdaterChoice.Warning);
            if (updater.Rule.Note.Length > 0) { WriteNote(updater.Rule.Note); }
        }

        private int? ReadNumber(string option)
        {
            string text = line.Get(option);
            if (text == null) { return null; }
            return int.TryParse(text, out int number) ? number : throw new UsageException(option + " needs a number");
        }

        private void CheckStart(PackageOptions options)
        {
            bool canWait = options.Start.WhenAppOpen || options.Start.Busy.Count > 0 || options.CopyTo.Length > 0
                || options.RefuseWhenOpen.Length > 0;
            // From a template, a wait without a reason is fine. The package then leaves it out.
            if (line.Has("--wait") && options.Start.WaitMinutes > 0 && !canWait)
            {
                throw new UsageException("--wait needs --refuse-when-app-open, --refuse-when-open or "
                    + "--refuse-when-busy");
            }
            if (line.Has("--install-after-wait") && options.Start.WaitMinutes == 0)
            {
                throw new UsageException("--install-after-wait needs --wait");
            }
        }

        private PackageOptions ReadOptions()
        {
            string wrong = new[] { "--create", "--to", "--note", "--allow-changes", "--build", "--download-address",
                "--instructions", "--latest-version", "--set", "--clear", "--packing-tool", "--install-folder",
                "--closed-folder", "--checksum-folder", "--fingerprint", "--answer", "--yes", "--leave-out" }
                .FirstOrDefault(line.Has);
            if (wrong != null) { throw new UsageException(wrong + " does not work with build"); }
            var options = new PackageOptions
            {
                Name = line.Get("--name") ?? "",
                AppName = line.Get("--app-name") ?? "",
                AppVersion = line.Get("--app-version") ?? "",
                InstallArguments = line.Get("--install-arguments"),
                UninstallName = line.Get("--uninstall-name") ?? "",
                UninstallArguments = line.Get("--uninstall-arguments") ?? "",
                DetectFile = line.Get("--detect-file") ?? "",
                MinimumVersion = line.Get("--minimum-version") ?? "",
                AlsoDetect = line.GetAll("--also-detect"),
                RemoveAfterRun = line.GetAll("--remove-after-run"),
                InstallAsUser = line.Has("--install-as-user"),
                SkipInstalled = line.Has("--skip-if-installed"),
                AllowRepair = line.Has("--allow-repair"),
                RefuseWhenOpen = line.Get("--refuse-when-open") ?? "",
                Start = ReadStart(),
                RemoveOlder = line.Get("--remove-older") ?? "",
                Scripts = line.GetAll("--script"),
                FirewallRules = line.GetAll("--firewall"),
                FirewallBeforeInstall = line.Has("--firewall-before-install"),
                ReplaceFirewallRules = line.Has("--replace-firewall-rules"),
                CopyTo = line.Get("--copy-to") ?? "",
                AddToPath = line.Has("--add-to-path"),
                AcceptLicense = line.Has("--accept-license"),
                ShortcutTarget = line.Get("--desktop-shortcut") ?? "",
                ShortcutName = line.Get("--shortcut-name") ?? "",
                ShortcutOnRequest = line.Has("--shortcut-on-request"),
                ShortcutForEveryone = line.Has("--shortcut-for-everyone"),
                KeepInstallerShortcut = line.Has("--keep-installer-shortcut"),
                Replace = line.Has("--replace")
            };
            if (line.Has("--without-wrapper")) { options.Use = PackageUse.Plain; }
            if (line.Has("--tool")) { options.Use = PackageUse.Tool; }
            options.Type = line.Get("--type") ?? options.Type;
            if (options.AddToPath && options.CopyTo.Length == 0)
            {
                throw new UsageException("--add-to-path needs --copy-to");
            }
            string rulesOption = new[] { "--firewall-before-install", "--replace-firewall-rules" }
                .FirstOrDefault(line.Has);
            if (rulesOption != null && options.FirewallRules.Count == 0)
            {
                throw new UsageException(rulesOption + " needs --firewall");
            }
            string[] shortcutOptions =
            {
                "--shortcut-on-request", "--shortcut-for-everyone", "--keep-installer-shortcut"
            };
            string alone = shortcutOptions.FirstOrDefault(line.Has)
                ?? (options.ShortcutName.Length > 0 ? "--shortcut-name" : null);
            if (alone != null && options.ShortcutTarget.Length == 0)
            {
                throw new UsageException(alone + " needs --desktop-shortcut");
            }
            options.TimeoutMinutes = ReadNumber("--timeout") ?? options.TimeoutMinutes;
            foreach (string property in line.GetAll("--property"))
            {
                int equals = property.IndexOf('=');
                if (equals < 1) { throw new UsageException("--property needs NAME=value"); }
                options.Properties[property.Substring(0, equals)] = property.Substring(equals + 1);
            }
            IReadOnlyList<string> transforms = line.GetAll("--transform");
            if (transforms.Count == 0) { return options; }
            bool isNone = transforms.Count == 1 && transforms[0].Equals("none", StringComparison.OrdinalIgnoreCase);
            options.Transforms = isNone ? new string[0] : transforms;
            return options;
        }

        private string GetOnlyValue(string what)
        {
            if (line.Values.Count == 1) { return line.Values[0]; }
            throw new UsageException(line.Command + " needs " + what
                + (line.Values.Count > 1 ? ", only one. Put quotes around a path with spaces" : ""));
        }

        private void WriteInstaller(string title, InstallerInfo info)
        {
            output.WriteLine();
            output.WriteLine(title + ": " + info.FileName);
            Write("Kind", DescribeKind(info));
            Write("Name", Describe(info.Name));
            Write("Version", Describe(info.Version));
            Write("Publisher", Describe(info.Publisher));
            Write("Platform", Describe(info.Architecture));
            Write("Signed by", DescribeSignature(info.Signature));
            if (info.ProductCode.Length > 0) { Write("Product code", info.ProductCode); }
            if (info.BundleId.Length > 0) { Write("Bundle code", info.BundleId); }
            if (info.Kind == InstallerKind.Msi) { Write("Install folder", Describe(info.InstallFolderProperty)); }
            Write("SHA-256", info.Sha256);
        }

        private void WriteNotes(Source source)
        {
            foreach (string note in source.Notes) { WriteNote(note); }
        }

        private void WriteNote(string text) => Write("Note", text);

        private void WriteCheck(CheckResult result)
        {
            foreach (string warning in result.Warnings) { output.WriteLine("Warning: " + warning); }
            Write("Files", result.FileCount + ", longest path inside the package " + result.LongestPath
                + " characters");
        }

        private void Write(string name, string value) => output.WriteLine("  {0,-16} {1}", name, value);

        private static string Describe(Finding finding)
        {
            if (finding.Certainty == Certainty.Missing) { return "(not found)"; }
            string note = finding.Certainty == Certainty.Suggested ? "suggested, " : "";
            return finding.Value + "  (" + note + "from " + finding.Source + ")";
        }

        private static string DescribeSignature(Signature signature)
        {
            switch (signature.State)
            {
                case SignatureState.Valid: return signature.Signer + " (valid)";
                case SignatureState.NotValid: return signature.Signer + " (NOT VALID: don't use this file)";
                default: return "nobody";
            }
        }

        private static string DescribeKind(InstallerInfo info)
        {
            switch (info.Kind)
            {
                case InstallerKind.Msi: return "MSI";
                case InstallerKind.MsiPatch: return "MSI patch";
                case InstallerKind.WixBundle: return "WiX bundle";
                case InstallerKind.InnoSetup: return "Inno Setup";
                case InstallerKind.Nsis: return "NSIS";
                case InstallerKind.InstallShield: return "InstallShield";
                default: return "unknown";
            }
        }
    }
}
