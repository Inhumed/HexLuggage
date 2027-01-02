using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>
    /// Everything that has to be entered in Intune, in one file. A person can copy from it, and a later upload plugin
    /// can read it. The names follow Microsoft Graph where it has one.
    /// </summary>
    internal sealed class IntuneSettings
    {
        private readonly PackagesFolder packages;
        private readonly SavedPackage package;
        private readonly DeliveryAnswers answers;

        public IntuneSettings(PackagesFolder packages, SavedPackage package, DeliveryAnswers answers)
        {
            this.packages = packages;
            this.package = package;
            this.answers = answers;
        }

        public List<string> Warnings { get; } = new List<string>();
        public string SetupFile { get; private set; }
        public string DetectionScript { get; private set; } = "";
        public string InstallCommand { get; private set; }
        public string UninstallCommand { get; private set; }
        public JObject Content { get; private set; }

        /// <summary>Works everything out and checks it. Writes nothing.</summary>
        /// <param name="files">The files of the package, as paths inside it.</param>
        /// <param name="module">The text of Packaging.Detection.psm1.</param>
        /// <param name="process">The text of Packaging.Process.psm1.</param>
        public void Create(IReadOnlyList<string> files, string module, string process)
        {
            SetCommands(files);
            string tooShort = answers.GetTimeProblem();
            if (tooShort.Length > 0) { throw new PackageException(tooShort); }
            bool hasWrapper = package.Use == PackageUse.Wrapper;
            JToken rule = hasWrapper ? package.Detection : IntuneDetection.ReadEntered(answers);
            IntuneDetection detection = IntuneDetection.Create(rule, hasWrapper && !package.RunsExe, module,
                process, package.InstallsAsUser);
            DetectionScript = detection.Script;
            new IntuneLimits(GetRelatedNames, Warnings).Check(package.Name);
            Content = new JObject
            {
                ["schemaVersion"] = 1,
                ["package"] = new JObject
                {
                    ["name"] = package.Name, ["type"] = package.Type, ["version"] = package.Published.Id,
                    ["sha256"] = package.Published.Fingerprint
                },
                ["app"] = GetApp(),
                ["program"] = GetProgram(),
                ["requirements"] = GetRequirements(),
                ["requirementRules"] = IntuneRequirements.Create(package.Name, answers),
                ["detectionRules"] = detection.Rules,
                ["dependencies"] = GetRelated("dependencies", way => new JProperty("automaticallyInstall",
                    way != "check")),
                ["supersedence"] = GetReplaced(),
                ["scopeTags"] = GetNames("scopeTags"),
                ["assignments"] = new IntuneAssignments(answers, Warnings).Create()
            };
        }

        private void SetCommands(IReadOnlyList<string> files)
        {
            if (package.Use == PackageUse.Wrapper)
            {
                SetupFile = PackageDocs.ScriptName;
                string more = answers["extraArguments"];
                InstallCommand = PackageDocs.CommandStart + "Install -Execute" + (more.Length > 0 ? " " + more : "");
                UninstallCommand = PackageDocs.CommandStart + "Uninstall -Execute";
                if (!package.CanUninstall)
                {
                    Warnings.Add("This package has no way to uninstall, but Intune wants a command for it. An "
                        + "uninstall from Intune will fail with code 70014.");
                }
                return;
            }
            InstallCommand = answers["installCommand"];
            UninstallCommand = answers["uninstallCommand"];
            if (InstallCommand.Length == 0 || UninstallCommand.Length == 0)
            {
                throw new PackageException("Without the wrapper, Intune needs installCommand and uninstallCommand.");
            }
            SetupFile = FindSetupFile(files);
        }

        /// <summary>The file that the install command starts. For an MSI, Intune would use its own commands.</summary>
        private string FindSetupFile(IReadOnlyList<string> files)
        {
            string found = files.Where(file => !file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(file => file.Length)
                .FirstOrDefault(file => InstallCommand.IndexOf(file, StringComparison.OrdinalIgnoreCase) >= 0);
            return found ?? throw new PackageException("The install command names no file of the package that Intune "
                + "can start. An MSI on its own needs the wrapper, because Intune would use its own commands for it.");
        }

        private JObject GetApp()
        {
            return new JObject
            {
                ["displayName"] = answers["name"], ["description"] = answers["description"],
                ["publisher"] = answers["publisher"], ["displayVersion"] = package.AppVersion,
                ["developer"] = answers["developer"], ["owner"] = answers["owner"], ["notes"] = answers["notes"],
                ["informationUrl"] = answers["informationUrl"], ["privacyInformationUrl"] = answers["privacyUrl"],
                ["isFeatured"] = answers.IsYes("featured"), ["categories"] = GetNames("categories"),
                ["largeIcon"] = GetLogo(answers["logo"])
            };
        }

        /// <summary>The name of the picture, which is copied beside this file.</summary>
        private static JObject GetLogo(string file)
        {
            if (file.Length == 0) { return null; }
            bool isPng = file.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
            return new JObject { ["file"] = file, ["type"] = isPng ? "image/png" : "image/jpeg" };
        }

        private JObject GetProgram()
        {
            var restart = new Dictionary<string, string>
            {
                ["codes"] = "basedOnReturnCode", ["suppress"] = "suppress", ["allow"] = "allow", ["force"] = "force"
            };
            SortedDictionary<int, string> codes = package.Use == PackageUse.Wrapper ? IntuneReturnCodes.GetWrapper()
                : IntuneReturnCodes.GetUsual();
            foreach (KeyValuePair<string, string> more in answers.GetList("returnCodes"))
            {
                codes[int.Parse(more.Key)] = more.Value;
            }
            return new JObject
            {
                ["installCommandLine"] = InstallCommand, ["uninstallCommandLine"] = UninstallCommand,
                // The wrapper needs administrator rights.
                ["runAsAccount"] = package.Use == PackageUse.Wrapper ? "system" : answers["account"],
                ["maxRunTimeInMinutes"] = answers.GetNumber("installMinutes") ?? int.Parse(
                    answers.GetDefault("installMinutes")),
                ["deviceRestartBehavior"] = restart[answers["restart"]],
                ["allowAvailableUninstall"] = answers.IsYes("allowUninstall"),
                ["returnCodes"] = new JArray(codes.Select(code => new JObject
                {
                    ["returnCode"] = code.Key, ["type"] = code.Value
                }))
            };
        }

        private JObject GetRequirements()
        {
            return new JObject
            {
                ["allowedArchitectures"] = string.Join(",", answers.GetList("architectures")
                    .Select(entry => entry.Key.ToLowerInvariant())),
                ["minimumSupportedWindowsRelease"] = WindowsRelease.ToGraph(answers["minimumWindows"]),
                ["minimumFreeDiskSpaceInMB"] = answers.GetNumber("diskMB"),
                ["minimumMemoryInMB"] = answers.GetNumber("memoryMB"),
                ["minimumNumberOfProcessors"] = answers.GetNumber("processors"),
                ["minimumCpuSpeedInMHz"] = answers.GetNumber("processorMHz")
            };
        }

        private JArray GetNames(string key) => new JArray(answers.GetList(key).Select(entry => entry.Key));

        private IEnumerable<string> GetRelatedNames(string name, string key)
        {
            DeliveryAnswers its = name == package.Name ? answers
                : DeliveryAnswers.Read(packages, DeliveryFiles.FindRelated(packages, package, key, name));
            IEnumerable<string> names = its.GetList(key).Select(entry => entry.Key);
            return key == "replaces" && its["replacesOlder"] != "no" ? names.Concat(new[] { name }) : names;
        }

        /// <summary>The apps that this one replaces. Its own older version is another app in Intune.</summary>
        private JArray GetReplaced()
        {
            JArray list = GetRelated("replaces", way => new JProperty("uninstallPreviousVersion", way == "uninstall"));
            foreach (JToken other in list) { other["isOlderVersion"] = false; }
            string older = answers["replacesOlder"];
            if (older == "no") { return list; }
            if (SavedPackage.ListVersions(packages, package.Type, package.Name).Count < 2)
            {
                Warnings.Add("This is the first version that was published here, so there is no older one to replace. "
                    + "If Intune has an older app of it, add that one in Intune.");
                return list;
            }
            list.Add(new JObject
            {
                // Which app it is, and what it is called by then, is only known in Intune.
                ["package"] = package.Name, ["displayName"] = null, ["uninstallPreviousVersion"] = older == "uninstall",
                ["isOlderVersion"] = true
            });
            return list;
        }

        /// <summary>Other packages. Each one has to be published, so its name in Intune is known.</summary>
        private JArray GetRelated(string key, Func<string, JProperty> describe)
        {
            var list = new JArray();
            foreach (KeyValuePair<string, string> entry in answers.GetList(key))
            {
                SavedPackage other = DeliveryFiles.FindRelated(packages, package, key, entry.Key);
                var its = DeliveryAnswers.Read(packages, other);
                list.Add(new JObject
                {
                    new JProperty("package", other.Name), new JProperty("displayName", its["name"]),
                    describe(entry.Value)
                });
            }
            return list;
        }
    }
}
