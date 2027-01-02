using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Preparer
{
    /// <summary>Follows one rule, from the download to a folder that is ready for Intake.</summary>
    internal sealed class RuleRun
    {
        private const string SetupIniName = "setup.ini";

        private readonly Rule rule;
        private readonly InstallerFiles reader;
        private readonly IReadOnlyDictionary<string, string> added;
        private readonly string work;
        private readonly Action<string> log;
        private bool isFullyRead;

        /// <param name="rule">What to do.</param>
        /// <param name="reader">Reads the files.</param>
        /// <param name="added">The files that the rule asks for, by their key. Without those that nobody gave.</param>
        /// <param name="work">A new folder for the result.</param>
        /// <param name="log">Gets lines for the tool's log.</param>
        public RuleRun(Rule rule, InstallerFiles reader, IReadOnlyDictionary<string, string> added, string work,
            Action<string> log)
        {
            this.rule = rule;
            this.reader = reader;
            this.added = added;
            this.work = work;
            this.log = log;
        }

        /// <summary>The folder with the files. Known after the first step.</summary>
        public string Folder { get; private set; } = "";
        public string Product { get; private set; } = "";
        public string Version { get; private set; } = "";

        /// <summary>Finds the rule for a download.</summary>
        /// <exception cref="RuleException">No rule fits, or somebody else signed the file.</exception>
        public static Rule Find(IEnumerable<Rule> rules, string file, InstallerFiles reader)
        {
            string name = Path.GetFileName(file);
            List<Rule> named = rules.Where(rule => Pattern.FitsAny(name, rule.Files)).ToList();
            if (named.Count == 0)
            {
                throw new RuleException("No rule is for a file with this name. There are rules for: "
                    + string.Join("; ", rules.Select(rule => rule.Name + " (" + string.Join(", ", rule.Files) + ")"))
                    + ". Keep the name that the file was downloaded with.", "file");
            }
            // Nobody can sign a .zip. What is in it is checked after unpacking.
            Signature signature = CanBeSigned(file) ? reader.ReadSignature(file) : null;
            List<Rule> found = named.Where(rule => signature == null
                || FindSignerProblem(signature, rule.Signers).Length == 0).ToList();
            if (found.Count == 1) { return found[0]; }
            throw new RuleException(found.Count > 1
                ? "More than one rule is for this file: " + string.Join(", ", found.Select(rule => rule.Name)) + "."
                : FindSignerProblem(signature, named[0].Signers), "file");
        }

        /// <summary>Finds the rule for a folder that somebody unpacked before, by what is in it.</summary>
        /// <exception cref="RuleException">No rule fits.</exception>
        public static Rule FindForFolder(IEnumerable<Rule> rules, string folder, InstallerFiles reader)
        {
            const string key = "folder";
            List<Rule> known = rules.Where(rule => rule.FolderMark.Length > 0).ToList();
            List<Rule> marked = known.Where(rule =>
                FileStore.FileExists(FileStore.Combine(folder, rule.FolderMark))).ToList();
            if (marked.Count == 0)
            {
                throw new RuleException("No rule is for this folder. Choose the one that directly holds "
                    + string.Join(" or ", known.Select(rule => rule.FolderMark + " (" + rule.Name + ")")) + ".", key);
            }
            var found = new List<Rule>();
            var names = new List<string>();
            foreach (Rule rule in marked)
            {
                InstallerInfo main;
                try { main = ReadMain(folder, rule.Steps.Last(), reader); }
                catch (InstallerException error) { throw new RuleException(error.Message, key); }
                if (main == null) { continue; }
                names.Add(main.Name.Value + " by " + main.Publisher.Value);
                if (Pattern.Fits(main.Name.Value, rule.Steps.Last().Product)
                    && Pattern.Fits(main.Publisher.Value, rule.Steps.Last().Maker))
                {
                    found.Add(rule);
                }
            }
            if (found.Count == 1) { return found[0]; }
            if (names.Count == 0) { throw new RuleException("There is no MSI in this folder.", key); }
            throw new RuleException(found.Count > 1
                ? "More than one rule is for this folder: " + string.Join(", ", found.Select(rule => rule.Name)) + "."
                : "No rule is for " + string.Join(" or ", names.Distinct()) + ".", key);
        }

        /// <summary>The program that the rule names, or else the MSI. Null when it is not there.</summary>
        private static InstallerInfo ReadMain(string folder, RuleStep check, InstallerFiles reader)
        {
            if (check.Program.Length == 0) { return FindMsi(folder, reader); }
            string path = FileStore.Combine(folder, check.Program);
            return FileStore.FileExists(path) ? reader.ReadInstaller(path) : null;
        }

        internal static bool IsZip(string path) => path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

        /// <summary>False for a .zip and a folder. Then the installer and the updates in it must be signed.</summary>
        internal static bool CanBeSigned(string source) => !IsZip(source) && !FileStore.FolderExists(source);

        internal static string FindSignerProblem(Signature signature, IReadOnlyList<string> expected)
        {
            string wanted = " The rule expects " + string.Join(" or ", expected) + ".";
            if (signature.State == SignatureState.NotSigned) { return "Nobody signed this file." + wanted; }
            if (signature.State == SignatureState.NotValid)
            {
                return "The signature of this file is not valid, so it may have been changed." + wanted;
            }
            return expected.Contains(signature.Signer, StringComparer.OrdinalIgnoreCase) ? ""
                : "This file was signed by " + signature.Signer + "." + wanted;
        }

        /// <summary>Does every step. Stops at the first thing that is not as the rule says.</summary>
        public void Do(string source, Action<string> progress)
        {
            for (int number = 1; number <= rule.Steps.Count; number++)
            {
                RuleStep step = rule.Steps[number - 1];
                if (step.When.Length > 0 && !added.ContainsKey(step.When)) { continue; }
                progress("Step " + number + " of " + rule.Steps.Count + ": "
                    + step.Describe(FileStore.FolderExists(source)));
                try { DoStep(step, source); }
                catch (Exception error) when (error is RuleException || error is PackageException
                    || error is InstallerException || error is IOException || error is UnauthorizedAccessException)
                {
                    string code = GetCode(error);
                    // Our own messages say it all. What Windows refused can need the details.
                    if (code.Length > 0) { log("Error: " + error); }
                    throw new RuleException(rule.Name + ", step " + number + " (" + step.Do + "): " + error.Message + code,
                        (error as RuleException)?.Key ?? "");
                }
            }
        }

        /// <summary>The code of Windows for what failed, unless the message is our own.</summary>
        internal static string GetCode(Exception error)
        {
            Exception cause = error.GetBaseException();
            bool isWindows = cause is IOException || cause is UnauthorizedAccessException
                || cause is System.ComponentModel.Win32Exception;
            return isWindows ? " (code 0x" + cause.HResult.ToString("X8") + ")" : "";
        }

        private void DoStep(RuleStep step, string source)
        {
            switch (step.Do)
            {
                case RuleStep.Unpack:
                    Unpack(source);
                    break;
                case RuleStep.Copy:
                    Folder = work;
                    if (FileStore.FolderExists(source)) { FileStore.CopyFolder(source, work); }
                    else { FileStore.CopyFile(source, FileStore.Combine(work, Path.GetFileName(source))); }
                    isFullyRead = true;
                    break;
                case RuleStep.Download when step.Program.Length > 0:
                    if (!FileStore.FolderExists(source)) { DownloadRest(step); }
                    break;
                case RuleStep.WriteFile:
                    string target = FileStore.Combine(Folder, step.File);
                    // Somebody's own one counts more, and a folder that was prepared before has one.
                    if (!FileStore.FileExists(target))
                    {
                        FileStore.WriteText(target, string.Join("\r\n", step.Lines) + "\r\n");
                    }
                    break;
                case RuleStep.SetXml:
                    string file = FileStore.Combine(Folder, step.File);
                    if (!FileStore.FileExists(file)) { throw Missing(step.File); }
                    XmlText.Set(file, step.Section, step.Name, step.Value);
                    break;
                case RuleStep.Download:
                    Folder = work;
                    if (FileStore.FolderExists(source)) { FileStore.CopyFolder(source, work); }
                    else { Download(source, step); }
                    isFullyRead = true;
                    break;
                case RuleStep.TakeFolder:
                    // A folder that was chosen is the right one already.
                    if (!FileStore.FolderExists(source)) { TakeFolder(step.File); }
                    break;
                case RuleStep.AddFile: AddFile(step); break;
                case RuleStep.SetIni: SetIni(step); break;
                case RuleStep.Check: Check(step, CanBeSigned(source)); break;
                default: throw new InvalidOperationException(step.Do);
            }
        }

        /// <summary>Starts a program that came with the download. It needs the same signer.</summary>
        private void DownloadRest(RuleStep step)
        {
            string program = FileStore.Combine(Folder, step.Program);
            if (!FileStore.FileExists(program)) { throw Missing(step.Program); }
            CheckSigner(step.Program);
            Download(program, step);
            isFullyRead = true;
        }

        private void Download(string program, RuleStep step)
        {
            string name = Path.GetFileName(program);
            log("Starting " + name + " in Windows Sandbox with: " + step.Arguments);
            reader.Download(program, step.Arguments, step.Minutes, Folder);
            log(name + " ended, and " + FileStore.ListFiles(Folder).Count + " files are in the folder");
        }

        private void Unpack(string source)
        {
            Folder = work;
            if (FileStore.FolderExists(source))
            {
                FileStore.CopyFolder(source, work);
                isFullyRead = true;
                return;
            }
            isFullyRead = reader.Unpack(source, work);
            if (IsZip(source) && !isFullyRead)
            {
                throw new RuleException("The .zip is damaged or not complete. Download it again.");
            }
            if (FileStore.ListFiles(work).Count > 0) { return; }
            throw new RuleException("Nothing in it could be opened. Install 7-Zip on this PC and try again.");
        }

        private void TakeFolder(string file)
        {
            string[] found = FileStore.ListFiles(Folder).Where(path =>
                Path.GetFileName(path).Equals(file, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (found.Length == 0) { throw Missing(file); }
            if (found.Length > 1)
            {
                throw new RuleException(file + " is there more than once: " + string.Join(", ", found) + ".");
            }
            string inner = Path.GetDirectoryName(found[0]);
            if (inner.Length > 0) { Folder = FileStore.Combine(Folder, inner); }
        }

        private RuleException Missing(string file)
        {
            return new RuleException(file + " is missing. " + (isFullyRead
                ? "The maker may have changed the download, or it is another one than the rule is for."
                : "Parts of the download could not be opened. Install 7-Zip on this PC and try again. If that doesn't "
                    + "help, the maker may have changed it."));
        }

        private void AddFile(RuleStep step)
        {
            if (!added.TryGetValue(step.Key, out string path))
            {
                if (step.IsRequired) { throw new RuleException("Choose this file.", step.Key); }
                return;
            }
            string name = Path.GetFileName(path);
            if (!FileStore.FileExists(path)) { throw new RuleException("This file is not there: " + path, step.Key); }
            if (!Pattern.FitsAny(name, step.Files))
            {
                throw new RuleException("The rule expects a file named like " + string.Join(" or ", step.Files) + ".",
                    step.Key);
            }
            string problem = step.Signers.Count == 0 ? ""
                : FindSignerProblem(reader.ReadSignature(path), step.Signers);
            if (problem.Length > 0) { throw new RuleException(problem, step.Key); }
            if (IsPatch(name)) { CompareWithPatches(path, step.Key); }
            foreach (string old in FileStore.ListFilesIn(Folder).Where(file => Pattern.FitsAny(file, step.Replaces)))
            {
                FileStore.DeleteFile(FileStore.Combine(Folder, old));
            }
            if (step.SaveAs.Length > 0) { name = step.SaveAs; }
            string target = FileStore.Combine(Folder, name);
            if (FileStore.FileExists(target)) { throw new RuleException(name + " is there already.", step.Key); }
            FileStore.CopyFile(path, target);
        }

        private static bool IsPatch(string name) => name.EndsWith(".msp", StringComparison.OrdinalIgnoreCase);

        /// <summary>An update for another product would fail on the PCs, and an older one would not help.</summary>
        private void CompareWithPatches(string path, string key)
        {
            MsiPatchInfo update = reader.ReadPatch(path);
            InstallerInfo msi = FindMsi();
            string[] patches = FileStore.ListFilesIn(Folder).Where(IsPatch).ToArray();
            if (!update.ProductCodes.Contains(msi.ProductCode, StringComparer.OrdinalIgnoreCase))
            {
                throw new RuleException("This update is not for " + msi.Name.Value + " (" + msi.FileName + ")."
                    + (patches.Length == 0 ? "" : " It has " + string.Join(", ", patches)
                        + " now. Choose a newer one of that kind."), key);
            }
            string[] versions = patches.Select(file => reader.ReadPatch(FileStore.Combine(Folder, file)).UpdatedVersion)
                .Concat(new[] { msi.Version.Value }).ToArray();
            string newest = versions.OrderByDescending(VersionText.Parse).First();
            Version now = VersionText.Parse(update.UpdatedVersion);
            if (now != null && now > (VersionText.Parse(newest) ?? new Version(0, 0))) { return; }
            throw new RuleException(now == null ? "This update doesn't say to which version it leads."
                : "This update leads to " + update.UpdatedVersion + ", but the download already has " + newest
                    + ". Leave the update out, or choose a newer one.", key);
        }

        private void SetIni(RuleStep step)
        {
            string value = step.Value;
            foreach (KeyValuePair<string, string> file in added)
            {
                value = value.Replace("{" + file.Key + "}", Path.GetFileName(file.Value));
            }
            string path = FileStore.Combine(Folder, step.File);
            if (!FileStore.FileExists(path)) { throw Missing(step.File); }
            IniText.Set(path, step.Section, step.Name, value);
        }

        private void Check(RuleStep step, bool isSourceSigned)
        {
            IReadOnlyList<string> files = FileStore.ListFiles(Folder);
            string missing = step.Files.FirstOrDefault(wanted => !files.Any(file => Pattern.Fits(file, wanted)));
            if (missing != null) { throw Missing(missing); }
            if (step.Program.Length > 0)
            {
                CheckProgram(step);
                return;
            }
            InstallerInfo msi = FindMsi();
            Compare("The product", msi.Name.Value, step.Product);
            Compare("The maker", msi.Publisher.Value, step.Maker);
            if (!isSourceSigned) { CheckSigner(msi.FileName); }
            string cabinet = msi.OutsideCabinets.FirstOrDefault(name =>
                !files.Contains(name, StringComparer.OrdinalIgnoreCase));
            if (cabinet != null) { throw Missing(cabinet); }
            Product = msi.Name.Value;
            Version = msi.Version.Value;
            foreach (string patch in ListPatches())
            {
                string path = FileStore.Combine(Folder, patch);
                if (!FileStore.FileExists(path)) { throw Missing(patch); }
                if (!isSourceSigned) { CheckSigner(patch); }
                MsiPatchInfo info = reader.ReadPatch(path);
                if (!info.ProductCodes.Contains(msi.ProductCode, StringComparer.OrdinalIgnoreCase))
                {
                    throw new RuleException("The update " + patch + " is not for " + msi.FileName + ".");
                }
                if (VersionText.Parse(info.UpdatedVersion) > VersionText.Parse(Version))
                {
                    Version = info.UpdatedVersion;
                }
            }
        }

        /// <summary>For a product that a program installs. What else is in the folder is for that program.</summary>
        private void CheckProgram(RuleStep step)
        {
            InstallerInfo program = ReadMain(Folder, step, reader) ?? throw Missing(step.Program);
            Compare("The product", program.Name.Value, step.Product);
            Compare("The maker", program.Publisher.Value, step.Maker);
            // Always, because this is not the file that was chosen, but the one in the folder.
            CheckSigner(step.Program);
            // Such a program often names only itself, like "Installer", so the rule says what it installs.
            Product = rule.Name;
            Version = step.VersionFile.Length > 0 ? ReadVersion(step)
                : step.VersionFolder.Length > 0 ? FindVersion(step.VersionFolder)
                : step.StorePackage.Length > 0 ? ReadStoreVersion(step) : program.Version.Value;
            if (rule.AppName.Length > 0) { WritePackage(step, program.Publisher.Value); }
        }

        /// <summary>Leaves what the rule knows for the tool, which reads it when the package is made.</summary>
        private void WritePackage(RuleStep check, string publisher)
        {
            new PreparedInstaller
            {
                Main = check.Program, Name = rule.AppName, Publisher = publisher, Version = Version,
                InstallArguments = rule.InstallArguments, UninstallArguments = rule.UninstallArguments,
                StoreApp = check.StoreApp, AlsoRemove = rule.AlsoRemove
            }.Write(Folder);
        }

        private string ReadStoreVersion(RuleStep step)
        {
            string path = FileStore.Combine(Folder, step.StorePackage);
            if (!FileStore.FileExists(path)) { throw Missing(step.StorePackage); }
            CheckSigner(step.StorePackage);
            StorePackage found = reader.ReadStorePackage(path);
            // The same maker signs its other apps too.
            Compare("The app in " + step.StorePackage, found.Name, step.StoreApp);
            return found.Version;
        }

        private string FindVersion(string folder)
        {
            string start = folder.Replace('/', '\\').Trim('\\') + "\\";
            string[] found = FileStore.ListFiles(Folder)
                .Where(file => file.StartsWith(start, StringComparison.OrdinalIgnoreCase))
                .Select(file => file.Substring(start.Length).Split('\\')).Where(parts => parts.Length > 1)
                .Select(parts => parts[0]).Where(name => System.Version.TryParse(name, out Version _))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (found.Length == 1) { return found[0]; }
            throw new RuleException(found.Length == 0
                ? "The folder " + folder + " has no folder named after the version. The maker may have changed it."
                : "There is more than one version in " + folder + ": " + string.Join(", ", found) + ".");
        }

        private string ReadVersion(RuleStep step)
        {
            string path = FileStore.Combine(Folder, step.VersionFile);
            if (!FileStore.FileExists(path)) { throw Missing(step.VersionFile); }
            JToken found;
            // Not as strict as for a rule, because this file is the maker's.
            try { found = JToken.Parse(FileStore.ReadText(path)); }
            catch (JsonException error)
            {
                throw new RuleException(step.VersionFile + " can't be read: " + error.Message);
            }
            foreach (string name in step.VersionEntry.Split('.')) { found = (found as JObject)?[name]; }
            string version = (found as JValue)?.Value as string ?? "";
            return VersionText.Parse(version) != null ? version : throw new RuleException(step.VersionFile
                + " has no version in " + step.VersionEntry + ". The maker may have changed it.");
        }

        private void CheckSigner(string name)
        {
            Signature signature = reader.ReadSignature(FileStore.Combine(Folder, name));
            string problem = FindSignerProblem(signature, rule.Signers);
            if (problem.Length > 0) { throw new RuleException(name + ": " + problem); }
            log(name + " is signed by " + signature.Signer);
        }

        private static void Compare(string what, string found, string expected)
        {
            if (Pattern.Fits(found, expected)) { return; }
            throw new RuleException(what + " is " + (found.Length == 0 ? "not named" : "\"" + found + "\"")
                + ", but the rule expects \"" + expected + "\".");
        }

        private static SetupIni ReadSetupIni(string folder)
        {
            string path = FileStore.Combine(folder, SetupIniName);
            return FileStore.FileExists(path) ? SetupIni.Read(path) : null;
        }

        private IReadOnlyList<string> ListPatches()
        {
            SetupIni ini = ReadSetupIni(Folder);
            // Like the tool: a setup.ini decides, and without one every update counts.
            return ini != null && ini.Msi.Length > 0 ? ini.Patches
                : FileStore.ListFilesIn(Folder).Where(IsPatch).ToArray();
        }

        private InstallerInfo FindMsi()
        {
            return FindMsi(Folder, reader) ?? throw Missing(ReadSetupIni(Folder)?.Msi is string named
                && named.Length > 0 ? named : "The MSI");
        }

        /// <summary>The MSI that a setup.ini names, or else the only one. Null when there is none.</summary>
        private static InstallerInfo FindMsi(string folder, InstallerFiles reader)
        {
            string named = ReadSetupIni(folder)?.Msi ?? "";
            string[] found = FileStore.ListFilesIn(folder).Where(file => named.Length > 0
                ? file.Equals(named, StringComparison.OrdinalIgnoreCase)
                : file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (found.Length == 1) { return reader.ReadInstaller(FileStore.Combine(folder, found[0])); }
            if (found.Length == 0) { return null; }
            throw new RuleException("There is more than one MSI: " + string.Join(", ", found) + ".");
        }
    }
}
