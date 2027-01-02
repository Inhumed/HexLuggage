using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Installers;

namespace Packaging.Packages
{
    /// <summary>A package in Generated, or a published version, with the choices it was made with.</summary>
    public sealed class SavedPackage
    {
        internal const string DefinitionName = "Definition.json";
        private const string NoChoices = "This file doesn't hold the choices of a package. Choose a file that was made "
            + "with Export choices.";

        // Empty until it is read, and when it can't be read. The list shows such a package too.
        private JObject definition = new JObject();
        // The folder with the package itself. Null when only its choices were imported.
        private string package;
        private string home;

        private SavedPackage() { }

        public string Name { get; private set; }
        public string Type { get; private set; }
        public string AppName { get; private set; } = "";
        public string AppVersion { get; private set; } = "";
        /// <summary>When it was built, or published.</summary>
        public DateTime MadeAt { get; private set; }
        /// <summary>The published version, or null for a build in Generated.</summary>
        public PublishedVersion Published { get; private set; }
        /// <summary>What people did with this version, such as publishing or approving it. The oldest first.</summary>
        internal IReadOnlyList<HistoryEntry> History { get; private set; } = new HistoryEntry[0];
        /// <summary>Why the package can't be opened. Empty when it can.</summary>
        public string Problem { get; private set; } = "";

        public PackageUse Use { get; private set; }

        /// <summary>Where the installer comes from, and the packager's notes.</summary>
        public PackageDetails Details { get; private set; } = new PackageDetails();

        /// <summary>True when the packager wrote down a version that is newer than this one.</summary>
        public bool HasNewerVersion
        {
            get
            {
                Version latest = VersionText.Parse(Details.LatestVersion);
                if (latest == null) { return false; }
                Version own = VersionText.Parse(ListedVersion);
                return own != null && latest > own;
            }
        }

        /// <summary>
        /// The version to compare with others. Packages from before 2027 can say 8.71 for the installer of 8.7.1, which
        /// would be newer than 8.9.9.1. So this looks at the installer in the package again.
        /// </summary>
        internal string ListedVersion
        {
            get
            {
                if (IsImported || Problem.Length > 0 || Use != PackageUse.Wrapper || !RunsExe
                    || WasChosen("version") || AppVersion.Length == 0)
                {
                    return AppVersion;
                }
                string installer = FileStore.Combine(FilesFolder, MainFile);
                if (!FileStore.FileExists(installer)) { return AppVersion; }
                return VersionText.Choose(AppVersion, FileVersionInfo.GetVersionInfo(installer).FileVersion);
            }
        }

        /// <summary>Why there is no need to publish this build. Empty when it differs from every version.</summary>
        public string NothingNew { get; private set; } = "";

        // The live version for a build in Generated, and the build for a live version. Null when there is only one.
        private SavedPackage other;

        /// <summary>Which build these choices are from, as a part of a sentence.</summary>
        public string Origin => IsImported ? "the file with choices"
            : Published == null ? "the build of " + AppVersion + " in Generated"
            : (Published.IsLive ? "the live version " : "the past version ") + Published.Id;

        /// <summary>
        /// Says which choices are different in the package's other build: the live version, or the one in Generated.
        /// Empty when there is no other build, or when it has the same choices.
        /// </summary>
        public string NotUsed
        {
            get
            {
                if (other == null) { return ""; }
                string subject = char.ToUpperInvariant(other.Origin[0]) + other.Origin.Substring(1);
                try
                {
                    IReadOnlyList<string> names = OtherChoices.Find(this, other);
                    return names.Count == 0 ? "" : subject + " has other choices, which are not used: "
                        + string.Join(", ", names) + ".";
                }
                catch (Exception error) when (error is PackageException || IsUnreadable(error))
                {
                    return subject + " may have other choices, which are not used. They can't be read: "
                        + error.Message;
                }
            }
        }

        /// <summary>True when these are only the choices, read from a file that Export made.</summary>
        public bool IsImported => package == null;

        /// <summary>The name of the installer that the packager chose, which can be an EXE around the MSI.</summary>
        public string InstallerFile => (string)definition["installer"]?["file"] ?? "";
        internal string InstallerHash => (string)definition["installer"]?["sha256"] ?? "";
        internal string InstallerKind => (string)definition["installer"]?["kind"] ?? "";
        internal string Signer => (string)definition["installer"]?["signer"] ?? "";
        internal string Architecture => (string)definition["installer"]?["architecture"] ?? "";
        internal string ProductCode => (string)MainDetection?["productCode"] ?? "";
        internal string Publisher => (string)definition["publisher"] ?? "";
        /// <summary>One detection rule, or a list of them, as in Package.json.</summary>
        internal JToken Detection => Settings["detection"];
        /// <summary>The rule for the app itself. The others only say what must be there too.</summary>
        private JToken MainDetection => Detection is JArray list ? list.First : Detection;
        internal IEnumerable<JToken> Steps => Settings?["steps"] as JArray ?? new JArray();
        internal bool CanUninstall => Actions.Contains("Uninstall");
        public bool CanRepair => Actions.Contains("Repair");
        /// <summary>The installer runs as the signed-in user, so the app belongs to that user only.</summary>
        public bool InstallsAsUser => Use == PackageUse.Wrapper && (string)Main["runAs"] == "User";
        /// <summary>The installer or one of the scripts runs as the signed-in user, who then has to read it.</summary>
        public bool HasUserStep => Use == PackageUse.Wrapper && Steps.Any(step => (string)step["runAs"] == "User");
        /// <summary>It brings files that the wrapper removes from the PC after the run.</summary>
        public bool HasSecretFiles => Use == PackageUse.Wrapper && Settings["removeAfterRun"] != null;
        internal IEnumerable<string> Actions => Settings["actions"].Values<string>();
        internal JObject Installer => definition["installer"] as JObject;

        /// <summary>True when the packager entered this value, and it was not read from the installer.</summary>
        internal bool WasChosen(string finding) => (string)definition["findings"]?[finding]?["source"] == "you";

        private JObject Settings => (JObject)definition["settings"];

        /// <summary>The free space in MB that the package asks for. Empty when it doesn't check that.</summary>
        internal string NeededSpace => (string)Settings["checks"]?["freeSpaceMB"] ?? "";

        /// <summary>When the package may begin, and when to try again.</summary>
        public StartConditions Start => StartConditions.Read(Settings ?? new JObject(), definition["tryAgain"],
            WasChosen("free space"));

        /// <summary>What Defender said about the build. Null for a package from before there was a scan.</summary>
        public VirusScan Scan => VirusScan.Read(definition["virusScan"]);

        /// <summary>The template that the package started with. Empty for none.</summary>
        public string Template => (string)(definition["template"] as JObject)?["name"] ?? "";

        /// <summary>What the package does about the app's own updater.</summary>
        public UpdaterChoice Updater => UpdaterChoice.Read(definition["updater"],
            FindSteps(UpdaterChoice.StepKind).FirstOrDefault());
        private JToken Main => FindStep(step => (string)step["when"] == "Main");
        // Without the wrapper, the package is nothing but the packager's own files.
        /// <summary>The folder with Invoke-Package.ps1, or with the files of a package without the wrapper.</summary>
        public string PackageFolder => package;

        private string FilesFolder => Use == PackageUse.Wrapper ? FileStore.Combine(package, "Files") : package;

        /// <summary>The MSI that the package runs. Empty when it runs an EXE, or when there are no files.</summary>
        internal string MsiPath => IsImported || Use != PackageUse.Wrapper || RunsExe ? ""
            : FileStore.Combine(FilesFolder, MainFile);

        /// <summary>True when the package runs or copies an EXE, also when that EXE holds an MSI.</summary>
        public bool RunsExe => (string)Main["kind"] != "Msi";

        /// <summary>True when the package copies a program that has no installer.</summary>
        public bool CopiesProgram => Use == PackageUse.Wrapper && (string)Main["kind"] == "Copy";

        /// <summary>The file in the package that starts the install, inside SourcePath when that is a folder.</summary>
        public string MainFile => ((string)Main["file"]).Replace('\\', Path.DirectorySeparatorChar);

        /// <summary>The folder to look at, also when the package can't be opened.</summary>
        public string GetFolder(PackagesFolder packages)
        {
            string built = packages.GetBuilt(Type, Name);
            return Published?.IsLive == true ? FileStore.Combine(built, "Current") : home ?? built;
        }

        /// <summary>True when the package has another version of the wrapper, so building it again helps.</summary>
        public bool HasOtherWrapper(WrapperFiles wrapper)
        {
            return Use == PackageUse.Wrapper && !IsImported && Problem.Length == 0 && !wrapper.IsIn(package);
        }

        /// <summary>The modules that remove what the build and the published versions of a package added.</summary>
        internal static IReadOnlyList<string> ListModulesForLater(PackagesFolder packages, string type, string name)
        {
            return ListVersions(packages, type, name).Concat(new[] { FindBuild(packages, type, name) })
                .Where(saved => saved?.package != null).SelectMany(saved => WrapperFiles.ListForLater(saved.package))
                .Distinct().ToList();
        }

        /// <summary>The installer in the package. A folder when there are more files than one.</summary>
        public string SourcePath
        {
            get
            {
                IReadOnlyList<string> files = FileStore.ListFiles(FilesFolder);
                return files.Count == 1 ? FileStore.Combine(FilesFolder, files[0]) : FilesFolder;
            }
        }

        /// <summary>False when it was published or moved since it was read, or when the share can't be reached.</summary>
        public bool HasFiles => IsImported || FileStore.FolderExists(FilesFolder);

        /// <summary>Lists the builds in Generated and the live versions in Built, the newest first.</summary>
        public static IReadOnlyList<SavedPackage> List(PackagesFolder packages)
        {
            var found = new List<SavedPackage>();
            foreach (string type in PackagesFolder.Types)
            {
                foreach (string name in ListNames(packages.GetGenerated, type))
                {
                    SavedPackage build = FindBuild(packages, type, name);
                    if (build == null) { continue; }
                    build.Details = PackageDetails.Read(packages, type, name);
                    build.NothingNew = build.FindNothingNew(packages.GetBuilt(type, name));
                    found.Add(build);
                }
                foreach (string name in ListNames(packages.GetBuilt, type))
                {
                    SavedPackage live = ReadLive(packages, type, name);
                    if (live == null) { continue; }
                    live.Details = PackageDetails.Read(packages, type, name);
                    found.Add(live);
                }
            }
            foreach (SavedPackage[] pair in found.Where(saved => saved.Problem.Length == 0)
                .GroupBy(saved => saved.Type + "|" + saved.Name).Select(group => group.ToArray()))
            {
                if (pair.Length != 2) { continue; }
                pair[0].other = pair[1];
                pair[1].other = pair[0];
            }
            return found.OrderByDescending(saved => saved.MadeAt).ToList();
        }

        /// <summary>
        /// Lists the packages to go on from, one for each name: the build in Generated, or the live version when there
        /// is none. That build is the newest work, and an update from the live version would lose its choices.
        /// </summary>
        public static IReadOnlyList<SavedPackage> ListNewest(PackagesFolder packages)
        {
            return List(packages).Where(saved => saved.Problem.Length == 0)
                .GroupBy(saved => saved.Type + "|" + saved.Name)
                .Select(group => group.OrderBy(saved => saved.Published != null).First()).ToList();
        }

        /// <summary>Lists every published version of one package, the newest first.</summary>
        public static IReadOnlyList<SavedPackage> ListVersions(PackagesFolder packages, string type, string name)
        {
            string home = packages.GetBuilt(type, name);
            PackageRecord record = PackageRecord.Open(home);
            if (record == null) { return new SavedPackage[0]; }
            PackageDetails details = PackageDetails.Read(packages, type, name);
            SavedPackage build = FindBuild(packages, type, name);
            return record.Versions.Select(version =>
            {
                SavedPackage saved = Read(home, type, name, record, version);
                saved.Details = details;
                // Going on from any of them would replace that build, so its choices count for each one.
                if (build?.Problem.Length == 0 && saved.Problem.Length == 0) { saved.other = build; }
                return saved;
            }).ToList();
        }

        /// <summary>Reads a build again, because somebody may have built it since the list was made.</summary>
        public SavedPackage ReadAgain()
        {
            // A published version never changes.
            if (Published != null || IsImported) { return this; }
            if (!FileStore.FileExists(FileStore.Combine(home, DefinitionName)))
            {
                throw new PackageException("This build is not in Generated any more. Somebody may have published it.");
            }
            SavedPackage now = ReadBuild(home, Type, Name);
            now.Details = Details;
            now.other = other;
            return now;
        }

        /// <summary>The choices and the details as one text, without the installer and without any full path.</summary>
        public string Export()
        {
            var export = (JObject)definition.DeepClone();
            // The hashes of files that don't go along.
            export.Remove("files");
            export["details"] = Details.ToJson();
            return export.ToString();
        }

        /// <summary>Reads the choices from a file that Export made. The installer comes later.</summary>
        public static SavedPackage Import(string path)
        {
            if (!FileStore.FileExists(path)) { throw new PackageException("There is no such file: " + path); }
            var saved = new SavedPackage();
            try
            {
                saved.ReadDefinition(FileStore.ReadText(path));
                saved.Name = (string)saved.definition["name"] ?? "";
                saved.Type = PackagesFolder.Types.FirstOrDefault(type => type == (string)saved.definition["type"]);
                bool isComplete = PackageName.IsValid(saved.Name) && saved.Type != null
                    && (saved.Use != PackageUse.Wrapper || saved.HasSettings);
                if (!isComplete) { throw new PackageException(NoChoices); }
                saved.Details = PackageDetails.FromJson(saved.definition["details"] as JObject ?? new JObject());
                // Fails here, and not halfway through the steps, when an entry is not what it should be.
                saved.ReadOptions();
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                throw new PackageException("This file can't be read: " + error.Message, error);
            }
            catch (Exception error) when (IsUnreadable(error) || error is FormatException
                || error is OverflowException || error is InvalidCastException)
            {
                throw new PackageException(NoChoices, error);
            }
            return saved;
        }

        private static IReadOnlyList<string> ListNames(Func<string, string, string> getFolder, string type)
        {
            // The parent of every package of this type.
            return FileStore.ListFolders(Path.GetDirectoryName(getFolder(type, "x")));
        }

        /// <summary>One damaged record must not hide the other packages, so it becomes a problem in the list.</summary>
        private static SavedPackage ReadLive(PackagesFolder packages, string type, string name)
        {
            string home = packages.GetBuilt(type, name);
            try
            {
                PackageRecord record = PackageRecord.Open(home);
                return record?.Live == null ? null : Read(home, type, name, record, record.Live);
            }
            catch (PackageException error)
            {
                return new SavedPackage { Name = name, Type = type, Problem = error.Message };
            }
        }

        /// <summary>Compares only what was written down, because hashing every file would make the list slow.</summary>
        private string FindNothingNew(string built)
        {
            if (Problem.Length > 0) { return ""; }
            try
            {
                PackageRecord record = PackageRecord.Open(built);
                if (record == null) { return ""; }
                PublishedVersion same = record.FindSame(Use == PackageUse.Wrapper
                    ? FileHashes.GetFingerprint(package, Use)
                    : FileHashes.GetFingerprint(definition["files"] as JObject ?? new JObject()));
                return same == null ? "" : same.IsLive ? "It is the same as the live version " + same.Id
                    : "It is the same as the past version " + same.Id + ". Make that one live again";
            }
            // The list shows a damaged record at the live version, and publishing checks again.
            catch (Exception error) when (error is PackageException || IsUnreadable(error)) { return ""; }
        }

        /// <summary>The build in Generated, also when it is damaged. Null when there is none.</summary>
        private static SavedPackage FindBuild(PackagesFolder packages, string type, string name)
        {
            string home = packages.GetGenerated(type, name);
            return FileStore.FileExists(FileStore.Combine(home, DefinitionName)) ? ReadBuild(home, type, name) : null;
        }

        private static SavedPackage ReadBuild(string home, string type, string name)
        {
            return Read(home, FileStore.Combine(FileStore.Combine(home, "Build"), name), type, name);
        }

        private static SavedPackage Read(string home, string type, string name, PackageRecord record,
            PublishedVersion version)
        {
            string archive = PackagePublisher.GetArchive(home, version.Id);
            SavedPackage saved = Read(archive, FileStore.Combine(archive, name), type, name);
            saved.Published = version;
            saved.History = record.History.Where(entry => entry.Version == version.Id).ToList();
            saved.AppName = version.AppName;
            saved.AppVersion = version.AppVersion;
            saved.MadeAt = version.PublishedAt;
            return saved;
        }

        private static SavedPackage Read(string home, string package, string type, string name)
        {
            string file = FileStore.Combine(home, DefinitionName);
            var saved = new SavedPackage
            {
                Name = name, Type = type, MadeAt = FileStore.GetTime(file), package = package, home = home
            };
            try
            {
                saved.ReadDefinition(FileStore.ReadText(file));
                if (saved.Use != PackageUse.Wrapper)
                {
                    if (!FileStore.FolderExists(package)) { saved.Problem = "Its files are not there any more."; }
                }
                else if (!saved.HasSettings)
                {
                    saved.Problem = DefinitionName + " is not complete.";
                }
                else if (!FileStore.FileExists(FileStore.Combine(saved.FilesFolder, saved.MainFile)))
                {
                    saved.Problem = "Its installer is not in the package any more.";
                }
            }
            catch (Exception error) when (IsUnreadable(error))
            {
                saved.Problem = DefinitionName + " can't be read: " + error.Message;
            }
            return saved;
        }

        private bool HasSettings => definition["settings"] is JObject && (string)Main?["file"] != null;

        private void ReadDefinition(string text)
        {
            definition = JObject.Parse(text);
            AppName = (string)definition["app"] ?? "";
            AppVersion = (string)definition["version"] ?? "";
            Use = FileHashes.ReadUse(definition["use"]);
        }

        private static bool IsUnreadable(Exception error)
        {
            return error is JsonException || error is IOException || error is ArgumentException
                || error is UnauthorizedAccessException || error is InvalidOperationException;
        }

        /// <summary>The choices that make the same package again.</summary>
        public PackageOptions ReadOptions()
        {
            if (Use != PackageUse.Wrapper)
            {
                return new PackageOptions
                {
                    Use = Use, Name = Name, Type = Type, AppName = AppName, AppVersion = AppVersion
                };
            }
            JToken detection = MainDetection;
            JToken uninstall = Main["uninstall"];
            var options = new PackageOptions
            {
                Name = Name, Type = Type, AppName = AppName, AppVersion = AppVersion,
                InstallArguments = RunsExe && !CopiesProgram ? (string)Main["arguments"]?["Install"] ?? "" : null,
                UninstallName = (string)uninstall?["namePattern"] ?? "",
                // A WiX bundle always has arguments too, but mostly the tool filled those in.
                UninstallArguments = uninstall?["namePattern"] != null || WasChosen("uninstall")
                    ? (string)uninstall?["arguments"] ?? "" : "",
                DetectFile = (string)detection?["file"] ?? "",
                MinimumVersion = (string)detection?["minimumVersion"] ?? "",
                // The package itself adds the second rule for a copied program.
                AlsoDetect = Detection is JArray list
                    ? list.Skip(CopiesProgram ? 2 : 1).Select(DetectionRule.Write).ToArray() : new string[0],
                InstallAsUser = InstallsAsUser,
                SkipInstalled = Settings["skipInstallFrom"] != null,
                AllowRepair = CanRepair,
                RefuseWhenOpen = string.Join("; ", (Settings["refuseWhenOpen"] ?? new JArray()).Values<string>()),
                Start = Start,
                Updater = Updater,
                Template = Template,
                TemplateAnswers = (definition["template"] as JObject)?["answers"] as JObject ?? new JObject(),
                RemoveAfterRun = (Settings["removeAfterRun"] ?? new JArray())
                    .Select(entry => Regex.Replace((string)entry["file"], @"^Files\\", "")).ToArray(),
                FirewallRules = FindSteps("Firewall").SelectMany(step => step["rules"]).Select(FirewallRule.Write)
                    // Added before the install, they are in the step for the uninstall too.
                    .Distinct().ToArray(),
                FirewallBeforeInstall = FindSteps("Firewall").Any(step => (string)step["when"] == "Before"),
                ReplaceFirewallRules = FindSteps("Firewall").Any(step => (bool?)step["replaceOthers"] == true),
                Scripts = FindSteps("Script").Where(step => (string)step["when"] != "Main")
                    .Select(step => PackageScript.Write(step, package)).ToArray(),
                // Left empty, setup.ini decides again.
                Transforms = WasChosen("transforms")
                    ? (Main["transforms"] ?? new JArray()).Values<string>().ToArray() : null,
                CopyTo = CopiesProgram ? (string)Main["folder"] ?? "" : "",
                AddToPath = (bool?)Main["addToPath"] == true,
                AcceptLicense = FindSteps("UserSetting").Any(),
                TimeoutMinutes = (int?)Main["timeoutMinutes"] ?? new PackageOptions().TimeoutMinutes,
                Replace = true
            };
            // Its own version is always the lowest one that counts, unless the packager entered another.
            if ((CopiesProgram || detection?["provisionedApp"] != null) && options.MinimumVersion == AppVersion)
            {
                options.MinimumVersion = "";
            }
            foreach (JProperty property in (Main["properties"] as JObject ?? new JObject()).Properties())
            {
                options.Properties[property.Name] = (string)property.Value;
            }
            // The package adds this one itself.
            if (InstallsAsUser && (string)Main["properties"]?[PackagePlan.ForOneUser] == "1")
            {
                options.Properties.Remove(PackagePlan.ForOneUser);
            }
            var older = (string)FindSteps("RemoveOldVersions").FirstOrDefault()?["namePattern"];
            if (older != null)
            {
                // The app's own name is worked out again, because an update can change it.
                IEnumerable<string> own = options.UninstallName.Length > 0 ? new[] { options.UninstallName }
                    : NamePattern.ListEarlierSuggestions(AppName, Publisher)
                        .Concat(new[] { NamePattern.Suggest(AppName, Publisher) });
                options.RemoveOlder = own.Contains(older) ? PackageOptions.OwnName : older;
            }
            JToken shortcut = FindSteps("Shortcut").FirstOrDefault();
            if (shortcut == null) { return options; }
            options.ShortcutName = (string)shortcut["name"] ?? "";
            options.ShortcutTarget = (string)shortcut["target"] ?? PackageOptions.FindProgram;
            if (CopiesProgram && options.ShortcutTarget == options.CopyTo + "\\" + (string)Main["file"])
            {
                options.ShortcutTarget = PackageOptions.FindProgram;
            }
            // Packages from before each user got their own shortcut don't say where it goes.
            options.ShortcutForEveryone = (string)shortcut["desktop"] != "EachUser";
            options.KeepInstallerShortcut = (bool?)shortcut["removeInstallerShortcut"] != true;
            options.ShortcutOnRequest = (bool?)shortcut["onRequest"] == true;
            return options;
        }

        /// <summary>
        /// Lists the installer's files that are not the same as when the package was built. Building again would
        /// otherwise accept them without a word.
        /// </summary>
        public IReadOnlyList<string> FindChangedFiles()
        {
            string file = FileStore.Combine(package, PackageChecker.SettingsName);
            JObject holder = Use == PackageUse.Wrapper ? JObject.Parse(FileStore.ReadText(file)) : definition;
            JObject listed = holder["files"] as JObject ?? new JObject();
            if (Use != PackageUse.Wrapper) { return FindChangedFiles(listed, ""); }
            return FindChangedFiles(listed, "Files\\")
                .Concat(FindChangedFiles(listed, PackageScript.FolderName + "\\")).ToList();
        }

        /// <param name="listed">What each file was when the package was built.</param>
        /// <param name="start">The folder in the package to look in, or empty for all of it.</param>
        private IReadOnlyList<string> FindChangedFiles(JObject listed, string start)
        {
            string folder = start.Length == 0 ? package : FileStore.Combine(package, start.TrimEnd('\\'));
            Dictionary<string, string> expected = listed.Properties()
                .Where(entry => entry.Name.StartsWith(start, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(entry => entry.Name.Substring(start.Length), entry => (string)entry.Value,
                    StringComparer.OrdinalIgnoreCase);
            var changed = new List<string>();
            foreach (string path in FileStore.FolderExists(folder) ? FileStore.ListFiles(folder) : new string[0])
            {
                string name = PackageChecker.ToPackagePath(path);
                bool isSame = expected.TryGetValue(name, out string hash) && string.Equals(hash,
                    FileStore.GetHash(FileStore.Combine(folder, path)), StringComparison.OrdinalIgnoreCase);
                if (!isSame) { changed.Add(name); }
                expected.Remove(name);
            }
            changed.AddRange(expected.Keys);
            return changed;
        }

        private IEnumerable<JToken> FindSteps(string kind) => Steps.Where(step => (string)step["kind"] == kind);

        private JToken FindStep(Func<JToken, bool> isIt)
        {
            return (Settings["steps"] as JArray ?? new JArray()).FirstOrDefault(isIt);
        }
    }
}
