using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Delivery;
using Packaging.Files;

namespace Packaging.Packages
{
    /// <summary>What went live, and what the packager should know.</summary>
    public sealed class PublishResult
    {
        public PublishedVersion Version { get; internal set; }
        /// <summary>The live package, which BMC and Intune use.</summary>
        public string PackageFolder { get; internal set; }
        public List<string> Warnings { get; } = new List<string>();
    }

    /// <summary>
    /// Moves packages from Generated to Built and keeps every version in Archive. Whatever goes wrong halfway, the
    /// version that was live stays live.
    /// </summary>
    public sealed class PackagePublisher
    {
        /// <summary>The longest path that every program on Windows can still open.</summary>
        private const int LongestFullPath = 259;
        private const string DamagedArchive = "The files in Archive can't be used";

        private readonly PackagesFolder packages;
        private readonly PackageChecker checker;
        private readonly VirusScanner scanner;

        /// <param name="packages">The Packages folder.</param>
        /// <param name="checker">Checks each copy.</param>
        /// <param name="scanner">Looks at a build that was not scanned lately. Null scans nothing.</param>
        public PackagePublisher(PackagesFolder packages, PackageChecker checker, VirusScanner scanner = null)
        {
            this.packages = packages;
            this.checker = checker;
            this.scanner = scanner;
        }

        /// <summary>The lock that the caller already has on a build in Generated, or null.</summary>
        public PackageLock Held { get; set; }

        /// <summary>Called before each stage. The tests use it to make every stage fail.</summary>
        internal Action<string> BeforeStage { get; set; } = stage => { };

        /// <summary>Makes the build in Generated the live version.</summary>
        public PublishResult Publish(string type, string name, string note)
        {
            // Nobody may build it again while it is being published.
            using (PackageLock.EditUnlessHeld(Held, packages, type, name)) { return PublishBuild(type, name, note); }
        }

        private PublishResult PublishBuild(string type, string name, string note)
        {
            string generated = packages.GetGenerated(type, name);
            string build = FileStore.Combine(FileStore.Combine(generated, "Build"), name);
            string definition = FileStore.Combine(generated, SavedPackage.DefinitionName);
            if (!FileStore.FolderExists(build) || !FileStore.FileExists(definition))
            {
                throw new PackageException("There is no build of " + name + " in Generated.");
            }
            JObject choices = JObject.Parse(FileStore.ReadText(definition));
            PackageUse use = FileHashes.ReadUse(choices["use"]);
            ThrowOnProblems("The build can't be published. Build it again", use == PackageUse.Wrapper
                ? checker.Check(build)
                : PackageChecker.CheckPlain(build, choices["files"] as JObject ?? new JObject()));

            string home = packages.GetBuilt(type, name);
            var result = new PublishResult { PackageFolder = GetLiveFolder(home, name) };
            ScanAgain(build, definition, choices, result);
            WithLock(home, () =>
            {
                PackageRecord record = PackageRecord.Open(home) ?? StartRecord(home, type, name, result);
                JObject version = Describe(record, home, build, choices, note);
                bool isFirst = record.Versions.Count == 0;
                // The details move with the first version. Saved in between, they would be lost with the build.
                using (isFirst ? PackageDetails.Reserve(packages, type, name) : null)
                {
                    if (isFirst) { PackageDetails.MoveToBuilt(generated, home); }
                    Archive(record, version, home, build, definition);
                }
                result.Version = record.Live;
            });
            KeepAnswers(choices["template"] as JObject, type, name, result);
            AddLengthWarning(result);
            RemoveBuild(generated, result);
            return result;
        }

        /// <summary>Copies the build to Archive, and makes it the live version.</summary>
        private void Archive(PackageRecord record, JObject version, string home, string build, string definition)
        {
            string name = Path.GetFileName(build);
            string stage = FileStore.Combine(home, "Archive.new");
            FileStore.DeleteFolder(stage);
            try
            {
                BeforeStage("archive");
                FileStore.CopyFolder(build, FileStore.Combine(stage, name));
                FileStore.CopyFile(definition, FileStore.Combine(stage, SavedPackage.DefinitionName));
                // Someone may have built it again while it was being copied.
                CheckCopy(DamagedArchive, FileStore.Combine(stage, name), new PublishedVersion(version, false));
                MakeLive(home, name, stage, () => Record(record, version, home, stage));
            }
            finally
            {
                FileStore.DeleteFolder(stage);
            }
        }

        /// <summary>A new record, but never while Archive holds versions that it would forget.</summary>
        private static PackageRecord StartRecord(string home, string type, string name, PublishResult result)
        {
            IReadOnlyList<string> archived = FileStore.ListFolders(FileStore.Combine(home, "Archive"));
            if (archived.Count > 1)
            {
                throw new PackageException("The record of the earlier versions is missing: "
                    + FileStore.Combine(home, PackageRecord.FileName) + ". Nothing was published. Restore it from a "
                    + "backup. Archive still has " + string.Join(", ", archived) + ".");
            }
            // One folder can also be all that is left of a first publish that was cut off.
            if (archived.Count == 1)
            {
                result.Warnings.Add("Archive has a version that no record names, so it can't be made live again here: "
                    + archived[0] + ". An earlier publish may have been cut off.");
            }
            return PackageRecord.Create(home, type, name);
        }

        /// <summary>Defender learns new threats, so a build that was scanned a while ago is scanned again.</summary>
        private void ScanAgain(string build, string definition, JObject choices, PublishResult result)
        {
            if (scanner == null || VirusScan.Read(choices["virusScan"])?.IsOld == false) { return; }
            VirusScan scan = scanner.Scan(build);
            choices["virusScan"] = scan.Save();
            FileStore.WriteText(definition, choices.ToString());
            if (!scan.IsClean) { result.Warnings.Add(scan.Warning); }
        }

        /// <summary>Saves the template's answers for Intune and BMC, unless the package has its own already.</summary>
        private void KeepAnswers(JObject template, string type, string name, PublishResult result)
        {
            if (!(template?["answers"] is JObject answers) || answers.Count == 0) { return; }
            try { DeliveryChoices.SaveFirst(packages, type, name, answers); }
            // The version is live already, and the answers can be entered by hand.
            catch (Exception error) when (error is PackageException || error is IOException
                || error is UnauthorizedAccessException)
            {
                result.Warnings.Add("The template's answers for Intune and BMC were not saved: " + error.Message);
            }
        }

        /// <summary>Makes an archived version live again. Also repairs a damaged live version.</summary>
        public PublishResult Rollback(string type, string name, string version, string note)
        {
            string home = packages.GetBuilt(type, name);
            var result = new PublishResult { PackageFolder = GetLiveFolder(home, name) };
            WithLock(home, () =>
            {
                PackageRecord record = OpenRecord(home, name);
                PublishedVersion wanted = record.Find(version);
                string archive = GetArchive(home, wanted.Id);
                CheckCopy(DamagedArchive, FileStore.Combine(archive, name), wanted);
                MakeLive(home, name, archive, () =>
                {
                    record.SetLive(wanted.Id, PackageRecord.RolledBack, note);
                    record.Save();
                });
                result.Version = record.Live;
            });
            AddLengthWarning(result);
            return result;
        }

        /// <summary>Changes the status of the live version, for example to Validated.</summary>
        public PublishedVersion SetStatus(string type, string name, string status, string note)
        {
            string home = packages.GetBuilt(type, name);
            PublishedVersion live = null;
            WithLock(home, () =>
            {
                PackageRecord record = OpenRecord(home, name);
                record.SetStatus(status, note);
                record.Save();
                live = record.Live;
            });
            return live;
        }

        internal static string GetArchive(string home, string id)
        {
            return FileStore.Combine(FileStore.Combine(home, "Archive"), id);
        }

        internal static string GetLiveFolder(string home, string name)
        {
            return FileStore.Combine(FileStore.Combine(home, "Current"), name);
        }

        private static PackageRecord OpenRecord(string home, string name)
        {
            return PackageRecord.Open(home) ?? throw new PackageException(name + " has not been published yet.");
        }

        /// <summary>Does something with the published versions while nobody else can.</summary>
        internal static void WithLock(string home, Action work)
        {
            using (PackageLock.Publish(home))
            {
                FinishInterrupted(home);
                work();
            }
        }

        private static JObject Describe(PackageRecord record, string home, string build, JObject choices, string note)
        {
            PackageUse use = FileHashes.ReadUse(choices["use"]);
            string fingerprint = FileHashes.GetFingerprint(build, use);
            PublishedVersion same = record.FindSame(fingerprint);
            if (same != null)
            {
                throw new PackageException("This build is already published as " + same.Id
                    + (same.IsLive ? "." : ". Roll back to it to make it live again."));
            }
            string appVersion = (string)choices["version"] ?? "";
            int number = 1;
            // The folder can also be left from a publish that was cut off. Nothing in Archive is ever replaced.
            while (FileStore.FolderExists(GetArchive(home, PackageRecord.GetFolderName(appVersion, number)))
                || record.Versions.Any(entry => entry.Id == PackageRecord.GetFolderName(appVersion, number)))
            {
                number++;
            }
            return new JObject
            {
                ["id"] = PackageRecord.GetFolderName(appVersion, number), ["app"] = (string)choices["app"],
                ["version"] = appVersion, ["build"] = number, ["status"] = PackageRecord.Published,
                ["note"] = note, ["publishedAt"] = DateTime.UtcNow, ["publishedBy"] = Environment.UserName,
                ["use"] = use.ToString(), ["packageSha256"] = fingerprint
            };
        }

        private static void Record(PackageRecord record, JObject version, string home, string stage)
        {
            string archive = GetArchive(home, (string)version["id"]);
            FileStore.CreateFolder(FileStore.Combine(home, "Archive"));
            FileStore.MoveFolder(stage, archive);
            try
            {
                record.Add(version);
                record.Save();
            }
            catch
            {
                // The version was not published, so it must not stay in Archive.
                FileStore.MoveFolder(archive, stage);
                throw;
            }
        }

        /// <summary>Puts a version into Current. When anything fails, what was there comes back.</summary>
        /// <param name="home">The package's folder in Built.</param>
        /// <param name="name">The package's name.</param>
        /// <param name="source">A folder laid out as in Archive.</param>
        /// <param name="record">Writes down that this version is live. The last thing that can still fail.</param>
        private void MakeLive(string home, string name, string source, Action record)
        {
            string current = FileStore.Combine(home, "Current");
            string next = current + ".new";
            string previous = current + ".old";
            bool isMovedIn = false;
            try
            {
                BeforeStage("copy");
                // The package, and the Intune files that belong to it. Not the BMC rules: BMC makes a new zip of the
                // package, so their checksum would be wrong.
                string rules = name + BmcBuilder.Suffix;
                foreach (string folder in FileStore.ListFolders(source).Where(folder => folder != rules))
                {
                    FileStore.CopyFolder(FileStore.Combine(source, folder), FileStore.Combine(next, folder));
                }
                BeforeStage("set aside");
                if (FileStore.FolderExists(current)) { FileStore.MoveFolder(current, previous); }
                BeforeStage("move in");
                FileStore.MoveFolder(next, current);
                isMovedIn = true;
                BeforeStage("record");
                record();
            }
            catch (Exception error)
            {
                try
                {
                    if (isMovedIn) { FileStore.MoveFolder(current, next); }
                    // The first version of a package has nothing to put back.
                    if (FileStore.FolderExists(previous)) { FileStore.MoveFolder(previous, current); }
                }
                catch (Exception second) when (second is IOException || second is UnauthorizedAccessException)
                {
                    throw new PackageException("Nothing was published, and the live version of " + name + " could not "
                        + "be put back. Publishing again repairs it. " + second.Message, error);
                }
                FileStore.TryDeleteFolder(next);
                if (!(error is IOException) && !(error is UnauthorizedAccessException)) { throw; }
                throw new PackageException("Nothing was published, and the live version of " + name + " is still the "
                    + "same. " + error.Message, error);
            }
            FileStore.TryDeleteFolder(previous);
        }

        /// <summary>Cleans up after a publish that was cut off, for example because the PC lost power.</summary>
        private static void FinishInterrupted(string home)
        {
            string current = FileStore.Combine(home, "Current");
            string previous = current + ".old";
            PackageRecord.FinishWrite(home);
            FileStore.DeleteFolder(current + ".new");
            if (!FileStore.FolderExists(previous)) { return; }

            PublishedVersion live = PackageRecord.Open(home)?.Live;
            string name = Path.GetFileName(home);
            bool isRecorded = live != null
                && FileHashes.GetFingerprint(FileStore.Combine(current, name), live.Use) == live.Fingerprint;
            if (!isRecorded)
            {
                FileStore.DeleteFolder(current);
                FileStore.MoveFolder(previous, current);
            }
            FileStore.DeleteFolder(previous);
        }

        /// <summary>Stops when a copy of a published version is not exactly what was recorded.</summary>
        internal static void CheckCopy(string heading, string package, PublishedVersion version)
        {
            CheckResult result = version.Use == PackageUse.Wrapper ? PackageChecker.CheckFiles(package)
                : new CheckResult();
            if (result.Problems.Count == 0
                && FileHashes.GetFingerprint(package, version.Use) != version.Fingerprint)
            {
                result.Problems.Add("It is not the package that was recorded.");
            }
            ThrowOnProblems(heading, result);
        }

        private static void ThrowOnProblems(string heading, CheckResult result)
        {
            if (result.Problems.Count == 0) { return; }
            const int most = 5;
            throw new PackageException(heading + ". " + string.Join(". ", result.Problems.Take(most))
                + (result.Problems.Count > most ? ". And " + (result.Problems.Count - most) + " more" : ""));
        }

        private static void AddLengthWarning(PublishResult result)
        {
            int longest = FileStore.ListFiles(result.PackageFolder)
                .Max(file => FileStore.Combine(result.PackageFolder, file).Length);
            if (longest <= LongestFullPath) { return; }
            result.Warnings.Add("The longest path in the live package has " + longest + " characters. Past "
                + LongestFullPath + ", BMC and the Intune packing tool may not open the file. A shorter place for your "
                + "Packages folder helps.");
        }

        private static void RemoveBuild(string generated, PublishResult result)
        {
            if (FileStore.TryDeleteFolder(generated)) { return; }
            result.Warnings.Add("The build is still in Generated, because a program has one of its files open: "
                + generated);
        }
    }
}
