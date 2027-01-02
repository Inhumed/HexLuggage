using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Installers;

namespace Packaging.Packages
{
    /// <summary>Where a new package is and what the check of it said.</summary>
    public sealed class BuildResult
    {
        public string PackageFolder { get; set; }
        public CheckResult Check { get; set; }
    }

    /// <summary>
    /// Builds a package in Generated. The old build is only replaced once the new one is complete and checked.
    /// </summary>
    public sealed class PackageBuilder
    {
        private readonly PackagesFolder packages;
        private readonly WrapperFiles wrapper;
        private readonly VirusScanner scanner;

        /// <param name="packages">The Packages folder.</param>
        /// <param name="wrapper">The wrapper's files.</param>
        /// <param name="scanner">Looks at every new package. Null scans nothing, which is for the tests.</param>
        public PackageBuilder(PackagesFolder packages, WrapperFiles wrapper, VirusScanner scanner = null)
        {
            this.packages = packages;
            this.wrapper = wrapper;
            this.scanner = scanner;
        }

        /// <summary>The lock that the caller already has on a package, or null.</summary>
        public PackageLock Held { get; set; }

        /// <param name="source">The installer.</param>
        /// <param name="plan">What the package will do.</param>
        /// <param name="replace">Replace the build that is already in Generated.</param>
        /// <param name="madeFrom">
        /// The package whose own installer this is, or null. The package may hold only the MSI out of an EXE, so what
        /// was known about that EXE is kept.
        /// </param>
        public BuildResult Build(Source source, PackagePlan plan, bool replace, SavedPackage madeFrom = null)
        {
            SettingsVerdict verdict = wrapper.Check(plan.Settings);
            if (verdict.Problem.Length > 0)
            {
                throw new PackageException("The settings are not right: " + verdict.Problem);
            }
            IReadOnlyList<KeyValuePair<string, string>> installers = ListInstallers(source);
            installers = installers.Concat(plan.ScriptFiles.Select(file => new KeyValuePair<string, string>(file,
                FileStore.Combine(PackageScript.FolderName, Path.GetFileName(file))))).ToList();
            CheckLengths(installers.Select(pair => pair.Value));
            JObject definition = GetDefinition(source, plan, madeFrom?.Installer);
            List<string> modules = verdict.Modules
                .Concat(SavedPackage.ListModulesForLater(packages, plan.Type, plan.Name)).ToList();
            if (plan.HasHiddenValues) { modules.Add(HiddenValues.ModuleName); }
            return Assemble(plan.Type, plan.Name, replace, definition, package =>
            {
                foreach (KeyValuePair<string, string> pair in installers)
                {
                    FileStore.CopyFile(pair.Key, FileStore.Combine(package, pair.Value));
                }
                wrapper.CopyTo(package, modules);
                FileStore.WriteText(FileStore.Combine(package, "README.md"), PackageDocs.GetReadme(plan));
                FileStore.WriteText(FileStore.Combine(package, "CHANGELOG.md"),
                    PackageDocs.GetChangelog(plan, DateTime.Now));
                WriteSettings(package, plan.Settings);
                return new PackageChecker(wrapper).Check(package);
            });
        }

        /// <summary>Builds a package again from its own files, with this version of the wrapper.</summary>
        public BuildResult Rebuild(SavedPackage saved, bool replace)
        {
            if (saved.Use != PackageUse.Wrapper)
            {
                throw new PackageException(saved.Name + " doesn't have the wrapper, so building it again changes "
                    + "nothing.");
            }
            IReadOnlyList<string> changed = saved.FindChangedFiles();
            if (changed.Count > 0)
            {
                throw new PackageException("Files changed after the package was built: " + string.Join(", ", changed));
            }
            // Its own files, so there is nothing left to look inside.
            string main = saved.SourcePath.EndsWith(saved.MainFile, StringComparison.Ordinal) ? "" : saved.MainFile;
            using (Source source = new SourceInspector(new Unpacker(null)).Inspect(saved.SourcePath, main))
            {
                PackagePlan plan = PackagePlan.Create(source, PackageUpdate.Rebuild(saved, source));
                BuildResult result = Build(source, plan, replace, saved);
                string note = PackageUpdate.DescribeStricterName(saved, source, plan.AppName);
                if (note.Length > 0) { result.Check.Warnings.Add(note); }
                return result;
            }
        }

        /// <summary>Builds a package that holds the chosen files and nothing else.</summary>
        /// <param name="source">The files.</param>
        /// <param name="options">How the package is used, its names and its type. The rest is for the wrapper.</param>
        public BuildResult BuildPlain(PlainSource source, PackageOptions options)
        {
            // A tool always goes under Tools, so everybody finds it there.
            string type = options.Use == PackageUse.Tool ? "Tools" : options.Type;
            string name = options.Name.Length > 0 ? options.Name : source.SuggestedName;
            if (!PackageName.IsValid(name))
            {
                throw new PackageException("These files give no good name for the package. Add --name "
                    + "Publisher.Product, with only letters, digits and hyphens.");
            }
            Finding app = options.AppName.Length > 0 ? Chosen(options.AppName) : source.AppName;
            Finding version = options.AppVersion.Length > 0 ? Chosen(options.AppVersion) : source.Version;
            if (version.Value.Length == 0)
            {
                throw new PackageException("These files don't say their version. Add --app-version.");
            }
            CheckLengths(source.Files);

            var definition = new JObject
            {
                ["schemaVersion"] = 1, ["name"] = name, ["type"] = type, ["app"] = app.Value,
                ["version"] = version.Value, ["use"] = options.Use.ToString(),
                ["publisher"] = source.Main?.Publisher.Value ?? "",
                ["installer"] = source.Main == null ? new JObject() : DescribeFile(source.Main),
                ["findings"] = new JObject { ["app"] = Describe(app), ["version"] = Describe(version) }
            };
            return Assemble(type, name, options.Replace, definition, package =>
            {
                foreach (string file in source.Files)
                {
                    FileStore.CopyFile(FileStore.Combine(source.Folder, file), FileStore.Combine(package, file));
                }
                var files = FileHashes.Read(package);
                definition["files"] = files;
                return PackageChecker.CheckPlain(package, files);
            });
        }

        private static string GetBuild(string home) => FileStore.Combine(home, "Build");

        /// <summary>Fills a new folder, checks it, and only then replaces the old build.</summary>
        /// <param name="type">The package's type.</param>
        /// <param name="name">The package's name.</param>
        /// <param name="replace">Replace the build that is already there.</param>
        /// <param name="definition">The packager's choices. The fill step may still add to it.</param>
        /// <param name="fill">Puts the files in the folder and checks them.</param>
        private BuildResult Assemble(string type, string name, bool replace, JObject definition,
            Func<string, CheckResult> fill)
        {
            using (PackageLock.EditUnlessHeld(Held, packages, type, name))
            {
                string home = packages.GetGenerated(type, name);
                if (!replace && FileStore.FolderExists(GetBuild(home)))
                {
                    throw new PackageException("There is already a build of " + name + " in Generated. Add --replace "
                        + "to build it again.");
                }
                return Assemble(home, name, definition, fill);
            }
        }

        private BuildResult Assemble(string home, string name, JObject definition,
            Func<string, CheckResult> fill)
        {
            string build = GetBuild(home);
            string partial = build + ".new";
            // Left over from a build that was cut off.
            FileStore.DeleteFolder(partial);
            try
            {
                CheckResult check = fill(FileStore.Combine(partial, name));
                if (check.Problems.Count > 0)
                {
                    throw new PackageException("The new package is not right: " + string.Join(" ", check.Problems));
                }
                if (scanner != null)
                {
                    VirusScan scan = scanner.Scan(FileStore.Combine(partial, name));
                    definition["virusScan"] = scan.Save();
                    if (!scan.IsClean) { check.Warnings.Add(scan.Warning); }
                }
                FileStore.ReplaceFolder(partial, build, () => FileStore.WriteText(
                    FileStore.Combine(home, SavedPackage.DefinitionName), definition.ToString()));
                return new BuildResult { PackageFolder = FileStore.Combine(build, name), Check = check };
            }
            finally
            {
                FileStore.DeleteFolder(partial);
            }
        }

        /// <summary>Lists the installer's files: where each one is, and its place in the package.</summary>
        private static IReadOnlyList<KeyValuePair<string, string>> ListInstallers(Source source)
        {
            KeyValuePair<string, string> Entry(string path, string name)
            {
                return new KeyValuePair<string, string>(path, "Files" + Path.DirectorySeparatorChar + name);
            }
            if (source.Folder.Length > 0)
            {
                return FileStore.ListFiles(source.Folder)
                    .Select(file => Entry(FileStore.Combine(source.Folder, file), file)).ToList();
            }
            var entries = new List<KeyValuePair<string, string>> { Entry(source.Main.Path, source.Main.FileName) };
            foreach (string cabinet in source.Main.OutsideCabinets)
            {
                string path = FileStore.Combine(Path.GetDirectoryName(source.Main.Path), cabinet);
                if (!FileStore.FileExists(path))
                {
                    throw new PackageException("The MSI needs " + cabinet + ", which is not beside it.");
                }
                entries.Add(Entry(path, cabinet));
            }
            return entries;
        }

        private static void CheckLengths(IEnumerable<string> files)
        {
            var result = new CheckResult();
            PackageChecker.CheckLengths(files, result);
            if (result.Problems.Count > 0) { throw new PackageException(string.Join(" ", result.Problems)); }
        }

        private static void WriteSettings(string package, JObject settings)
        {
            var complete = (JObject)settings.DeepClone();
            complete["files"] = FileHashes.Read(package);
            FileStore.WriteText(FileStore.Combine(package, PackageChecker.SettingsName), complete.ToString());
        }

        /// <summary>The packager's choices, to update or rebuild the package later. Holds no full path.</summary>
        private static JObject GetDefinition(Source source, PackagePlan plan, JObject installer)
        {
            var findings = new JObject();
            foreach (KeyValuePair<string, Finding> pair in plan.Findings)
            {
                findings[pair.Key] = Describe(pair.Value);
            }
            installer = (JObject)installer?.DeepClone() ?? DescribeFile(source.Outer);
            installer["architecture"] = source.Facts.Architecture.Value;
            installer["runs"] = source.Main.FileName;
            return new JObject
            {
                ["schemaVersion"] = 1,
                ["name"] = plan.Name,
                ["type"] = plan.Type,
                ["app"] = plan.AppName,
                ["version"] = plan.AppVersion,
                ["publisher"] = source.Facts.Publisher.Value,
                ["installer"] = installer,
                ["findings"] = findings,
                ["tryAgain"] = plan.Retry,
                ["updater"] = plan.Updater,
                ["template"] = plan.Template,
                ["settings"] = plan.Settings.DeepClone()
            };
        }

        private static JObject DescribeFile(InstallerInfo file)
        {
            return new JObject
            {
                ["file"] = file.FileName,
                ["kind"] = file.Kind.ToString(),
                ["sha256"] = file.Sha256,
                ["signer"] = file.Signature.Signer,
                ["signature"] = file.Signature.State.ToString()
            };
        }

        private static JObject Describe(Finding finding)
        {
            return new JObject
            {
                ["value"] = finding.Value, ["certainty"] = finding.Certainty.ToString(), ["source"] = finding.Source
            };
        }

        private static Finding Chosen(string value) => new Finding(value, Certainty.Recognized, "you");
    }
}
