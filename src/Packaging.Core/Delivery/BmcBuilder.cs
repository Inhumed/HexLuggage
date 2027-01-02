using System;
using System.Collections.Generic;
using System.Linq;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>What was made for BMC, or what is still missing.</summary>
    public sealed class BmcResult
    {
        /// <summary>The version of the package.</summary>
        public string Version { get; internal set; }
        public BmcChecksum Checksum { get; internal set; }
        /// <summary>False when the checksum was asked for, because the rules can't be made without it.</summary>
        public bool IsMade => Folder.Length > 0;
        public string Folder { get; internal set; } = "";
        /// <summary>Where the package has to go on each PC. BMC needs the same path for it.</summary>
        public string Target { get; internal set; }
        public IReadOnlyList<BmcRule> Rules { get; internal set; }
        /// <summary>The links that a person makes in BMC, such as "[Install] A.B needs [Install] C.D".</summary>
        public IReadOnlyList<string> Links { get; internal set; }
        /// <summary>What a person enters in the schedule of a rule. Empty for a package without the wrapper.</summary>
        public string Schedule { get; internal set; } = "";
        public IReadOnlyList<string> Warnings { get; internal set; }
    }

    /// <summary>
    /// Makes one operational rule for each action of the live package. BMC itself packs and publishes the package.
    /// </summary>
    public sealed class BmcBuilder
    {
        /// <summary>What comes after the package's name in the name of the folder with the rules.</summary>
        internal const string Suffix = "_bmc";

        private readonly PackagesFolder packages;
        private readonly BmcSettings settings;
        private readonly BmcChecksums checksums;

        public BmcBuilder(PackagesFolder packages)
        {
            this.packages = packages;
            settings = BmcSettings.Read(packages);
            checksums = new BmcChecksums(settings);
        }

        /// <summary>Looks up the checksum of the live package. Changes nothing.</summary>
        public BmcChecksum FindChecksum(string type, string name)
        {
            return checksums.Find(name, PackageRecord.Open(packages.GetBuilt(type, name)).LiveSince);
        }

        /// <summary>
        /// False when the script found another checksum for the live package than the rules have. While it has none,
        /// nobody can tell, and the rules count as good.
        /// </summary>
        internal bool AreRulesCurrent(string type, string name, string folder)
        {
            BmcChecksum now = FindChecksum(type, name);
            return now.State != ChecksumState.Current || FileStore.ListFiles(folder)
                .Where(file => file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                .All(file => FileStore.ReadText(FileStore.Combine(folder, file))
                    .IndexOf(now.Checksum, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>
        /// Makes the rules when the checksum of the live package is known. Otherwise it asks the script for it.
        /// </summary>
        public BmcResult Build(string type, string name)
        {
            string home = packages.GetBuilt(type, name);
            // Says it in plain words when the package was not published.
            DeliveryFiles.FindLive(packages, type, name);
            BmcResult result = null;
            DeliveryFiles.Make(home, work => result = Build(home, type, name, work));
            return result;
        }

        private BmcResult Build(string home, string type, string name, string work)
        {
            SavedPackage live = DeliveryFiles.FindLive(packages, type, name);
            var answers = DeliveryAnswers.Read(packages, live);
            var warnings = new List<string>();
            IReadOnlyList<BmcRule> rules = CreateRules(live, answers);
            var result = new BmcResult
            {
                Version = live.Published.Id, Checksum = FindChecksum(type, name), Rules = rules, Warnings = warnings,
                Links = CreateLinks(live, answers, warnings), Target = GetTarget(live, answers),
                Schedule = live.Use == PackageUse.Wrapper ? live.Start.Schedule : ""
            };
            if (answers.IsYes("closedFolder") && live.Start.Busy.Contains(StartConditions.Presentation))
            {
                warnings.Add("The check for a presentation runs as the signed-in user, who can't open the folder of "
                    + "this package. So it is left out, and the log says so.");
            }
            if (result.Checksum.State != ChecksumState.Current)
            {
                checksums.Request(name, PackageRecord.Open(home).LiveSince);
                string problem = checksums.GetScriptProblem();
                if (problem.Length > 0) { warnings.Add(problem); }
                return result;
            }
            string notes = "Package " + live.Name + " " + live.Published.Id + ", fingerprint "
                + live.Published.Fingerprint;
            string stage = FileStore.Combine(work, "stage");
            foreach (BmcRule rule in rules)
            {
                FileStore.WriteText(FileStore.Combine(stage, rule.FileName),
                    rule.ToXml(BmcChecksums.GetPackageName(name), notes, result.Checksum));
            }
            result.Folder = DeliveryFiles.Save(stage, home, live, Suffix, "Made the rules for BMC",
                "Checksum " + result.Checksum.Checksum);
            return result;
        }

        private IReadOnlyList<BmcRule> CreateRules(SavedPackage live, DeliveryAnswers answers)
        {
            string folder = GetTarget(live, answers);
            int[] codes = GetSuccessCodes(answers);
            if (live.Use != PackageUse.Wrapper)
            {
                string install = answers["installCommand"];
                if (install.Length == 0)
                {
                    throw new PackageException("Without the wrapper, BMC needs installCommand.");
                }
                var plain = new List<BmcRule> { new BmcRule("Install", live.Name, RunIn(folder, install), codes) };
                string uninstall = answers["uninstallCommand"];
                if (uninstall.Length > 0)
                {
                    plain.Add(new BmcRule("Uninstall", live.Name, RunIn(folder, uninstall), codes));
                }
                return plain;
            }
            return PackageCommands.List(live, GetStart(live, answers), answers["extraArguments"]).Select(command =>
                new BmcRule(command.Key, live.Name, command.Value, command.Key == "Detect" ? new[] { 0 } : codes))
                .ToList();
        }

        /// <summary>
        /// The command up to the action. It has the full path, because BMC's documentation doesn't say which folder a
        /// command starts in.
        /// </summary>
        internal string GetStart(SavedPackage live, DeliveryAnswers answers)
        {
            return PackageDocs.ProgramStart + "\"" + GetTarget(live, answers) + "\\" + PackageDocs.ScriptName
                + "\" -Action ";
        }

        /// <summary>Where the package goes on each PC.</summary>
        private string GetTarget(SavedPackage live, DeliveryAnswers answers)
        {
            string problem = answers.GetClosedFolderProblem();
            if (problem.Length > 0) { throw new PackageException(problem); }
            return string.Join("\\", answers.IsYes("closedFolder") ? settings.ClosedFolder : settings.InstallFolder,
                live.Type, live.Name);
        }

        /// <summary>Starts a command in the package's folder. The code of the command stays the same.</summary>
        private static string RunIn(string folder, string command)
        {
            return "cmd.exe /d /s /c \"cd /d \"" + folder + "\" && " + command + "\"";
        }

        /// <summary>BMC only knows success and failure, so a restart that is needed counts as success.</summary>
        private static int[] GetSuccessCodes(DeliveryAnswers answers)
        {
            SortedDictionary<int, string> all = IntuneReturnCodes.GetUsual();
            foreach (KeyValuePair<string, string> more in answers.GetList("returnCodes"))
            {
                all[int.Parse(more.Key)] = more.Value;
            }
            string[] good = { "success", "softReboot", "hardReboot" };
            return all.Where(code => good.Contains(code.Value)).Select(code => code.Key).ToArray();
        }

        /// <summary>We don't know how BMC writes a dependency in a rule, so a person adds it in BMC.</summary>
        private IReadOnlyList<string> CreateLinks(SavedPackage live, DeliveryAnswers answers, List<string> warnings)
        {
            var links = new List<string>();
            foreach (KeyValuePair<string, string> entry in answers.GetList("dependencies"))
            {
                SavedPackage other = DeliveryFiles.FindRelated(packages, live, "dependencies", entry.Key);
                links.Add("[Install] " + live.Name + " needs [Install] " + other.Name);
                if (other.Use == PackageUse.Wrapper && !other.ReadOptions().SkipInstalled)
                {
                    warnings.Add(other.Name + " installs again on a PC that has it already. To avoid that, open it, "
                        + "tick \"Skip the install\" on the Detection tab, and publish it again.");
                }
            }
            return links;
        }
    }
}
