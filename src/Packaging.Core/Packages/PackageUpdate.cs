using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Packaging.Installers;

namespace Packaging.Packages
{
    /// <summary>One value that is different with the new installer.</summary>
    public sealed class UpdateChange
    {
        internal UpdateChange(string name, string before, string after)
        {
            Name = name;
            Before = before;
            After = after;
        }

        public string Name { get; }
        public string Before { get; }
        public string After { get; }
    }

    /// <summary>
    /// Works out the choices for building a package again: with a newer installer, or with the one it has. What the
    /// packager entered stays. What the tool read from the installer is read again.
    /// </summary>
    public sealed class PackageUpdate
    {
        private readonly SavedPackage saved;
        // The installer, or the only program among files without the wrapper. Null when there is none.
        private readonly InstallerInfo file;
        private readonly Finding appName;
        private Finding version;
        private readonly List<UpdateChange> changes = new List<UpdateChange>();
        private readonly List<string> questions = new List<string>();
        private readonly List<string> notes = new List<string>();

        private PackageUpdate(SavedPackage saved, InstallerInfo file, Finding appName, Finding version)
        {
            this.saved = saved;
            this.file = file;
            this.appName = appName;
            this.version = version;
        }

        public PackageOptions Options { get; private set; }
        /// <summary>What is different, with the old and the new value.</summary>
        public IReadOnlyList<UpdateChange> Changes => changes;
        /// <summary>Reasons to look first. The packager can build anyway.</summary>
        public IReadOnlyList<string> Questions => questions;
        /// <summary>
        /// The lines of scripts that can't be found, such as after an import. They are left out of the choices.
        /// </summary>
        public IReadOnlyList<string> MissingScripts { get; private set; } = new string[0];
        /// <summary>Good to know, but no reason to stop.</summary>
        public IReadOnlyList<string> Notes => notes;

        /// <summary>The choices for the same installer. For a wrapper fix, for example.</summary>
        public static PackageOptions Rebuild(SavedPackage saved, Source source)
        {
            source.ChooseMain(runOuter: saved.RunsExe);
            PackageOptions options = KeepChoices(saved);
            // Read again from the same file, so it only differs when the packager or an outer EXE gave the value.
            if (source.AppName.Value != saved.AppName) { options.AppName = saved.AppName; }
            if (source.Version.Value != saved.ListedVersion) { options.AppVersion = saved.AppVersion; }
            return options;
        }

        /// <summary>The choices for a new installer, and what the packager should look at first.</summary>
        /// <param name="saved">The package to update.</param>
        /// <param name="source">The new installer.</param>
        /// <param name="enteredVersion">The version, when the packager knows better. Or empty.</param>
        /// <param name="scripts">
        /// Scripts to add. One with the same file name as a script of the package takes its place.
        /// </param>
        public static PackageUpdate Create(SavedPackage saved, Source source, string enteredVersion = "",
            IReadOnlyList<string> scripts = null)
        {
            source.ChooseMain(runOuter: saved.RunsExe);
            var update = new PackageUpdate(saved, source.Outer, source.AppName, source.Version);
            update.Start(enteredVersion);
            update.CompareSigner();
            update.CompareInstaller(source);
            if (source.RunsInnerMsi && source.InnerProblem.Length > 0)
            {
                update.questions.Add(source.InnerProblem + " The version may be too low, and the "
                    + "patch is not installed.");
            }
            update.CompareUninstall(source);
            update.CompareProperties(source);
            update.CompareTransforms(source);
            update.CompareSecretFiles(source);
            update.CompareScripts(scripts ?? new string[0]);
            update.CompareChoices();
            update.DescribeDetection(source);
            return update;
        }

        /// <summary>The same for a package without the wrapper.</summary>
        public static PackageUpdate Create(SavedPackage saved, PlainSource source, string enteredVersion = "")
        {
            var update = new PackageUpdate(saved, source.Main, source.AppName, source.Version);
            update.Start(enteredVersion);
            // Scripts are often not signed, so only a program that changes hands is worth a look.
            if (source.Main != null) { update.CompareSigner(); }
            return update;
        }

        private void Start(string enteredVersion)
        {
            Options = KeepChoices(saved);
            Options.AppVersion = enteredVersion;
            if (enteredVersion.Length > 0) { version = new Finding(enteredVersion, Certainty.Recognized, "you"); }
            if (saved.WasChosen("app")) { Options.AppName = saved.AppName; }
            // Some installers have no name in them. A shortcut that finds its program needs one.
            else if (appName.Value.Length == 0) { Options.AppName = PackageName.RemoveVersion(saved.AppName); }
            CompareVersion();
            if (saved.NotUsed.Length > 0) { notes.Add("The choices come from " + saved.Origin + ". " + saved.NotUsed); }
        }

        private string NewName => Options.AppName.Length > 0 ? Options.AppName : appName.Value;

        internal static PackageOptions KeepChoices(SavedPackage saved)
        {
            PackageOptions options = saved.ReadOptions();
            options.Replace = false;
            options.AppName = "";
            options.AppVersion = "";
            // Left empty, the package records again where the value came from.
            if (!saved.WasChosen("install")) { options.InstallArguments = null; }
            if (!saved.WasChosen("uninstall")) { options.UninstallName = ""; }
            if (saved.CopiesProgram && !saved.WasChosen("copied to"))
            {
                options.CopyTo = PackageOptions.SuggestedFolder;
            }
            return options;
        }

        private void CompareVersion()
        {
            string before = saved.AppVersion;
            string after = version.Value;
            AddChange("Version", before, after);
            AddChange("App", saved.AppName, NewName);
            Version old = VersionText.Parse(saved.ListedVersion);
            Version now = VersionText.Parse(after);
            // Adobe changes only the patch beside the MSI. Then the MSI is the same, and still it is an update.
            bool hasNewerPatch = old != null && now > old && Options.AppVersion.Length == 0;
            if (file != null && file.Sha256.Length > 0 && file.Sha256 == saved.InstallerHash && !hasNewerPatch)
            {
                // Choices from a file are often meant for the same installer.
                if (saved.IsImported) { return; }
                questions.Add("This is the installer that the package already has. To make the same package again, use "
                    + "Rebuild.");
                return;
            }
            if (now == null) { questions.Add("The files don't say their version. Enter it yourself."); }
            else if (saved.WasChosen("version") && Options.AppVersion.Length == 0)
            {
                questions.Add("Last time somebody entered the version by hand: " + before + ". This one says "
                    + after + ". Check it.");
            }
            else if (old != null && now < old) { questions.Add(after + " is older than " + before + "."); }
            else if (old != null && now == old)
            {
                questions.Add("It is another file, but still version " + after + ".");
            }
            else if (old != null && now.Major != old.Major)
            {
                questions.Add("It is a new major version, so more may have changed: from " + before + " to " + after
                    + ".");
            }
        }

        private void CompareSigner()
        {
            Signature signature = file.Signature;
            string signer = signature?.State == SignatureState.Valid ? signature.Signer : "";
            AddChange("Signed by", OrNobody(saved.Signer), OrNobody(signer));
            if (saved.Signer.Length > 0 && signer != saved.Signer)
            {
                questions.Add("Another signer. It was " + saved.Signer + " and is now " + OrNobody(signer) + ".");
            }
        }

        private void CompareInstaller(Source source)
        {
            bool runsMsi = source.Main.Kind == InstallerKind.Msi;
            if (saved.RunsExe == runsMsi)
            {
                questions.Add(runsMsi ? "The package ran an EXE. This installer is an MSI."
                    : "The package ran an MSI. No MSI was found in this installer.");
            }
            else if (saved.CopiesProgram && source.Outer.Kind != InstallerKind.Unknown)
            {
                questions.Add("The package copies a program that needs no installer. The new file is an installer.");
            }
            else if (!runsMsi && saved.InstallerKind.Length > 0 && saved.InstallerKind != source.Outer.Kind.ToString())
            {
                questions.Add("Another kind of installer. It was " + saved.InstallerKind + " and is now "
                    + source.Outer.Kind + ".");
            }
            string platform = source.Facts.Architecture.Value;
            if (saved.Architecture.Length > 0 && platform.Length > 0 && platform != saved.Architecture)
            {
                AddChange("Platform", saved.Architecture, platform);
                questions.Add("It is for another platform. It was " + saved.Architecture + " and is now " + platform
                    + ".");
            }
        }

        private void CompareUninstall(Source source)
        {
            string note = DescribeStricterName(saved, source, NewName);
            if (note.Length > 0) { notes.Add(note); }
            bool runsMsi = source.Main.Kind == InstallerKind.Msi;
            if (!runsMsi || Options.UninstallName.Length > 0 || Options.UninstallArguments.Length == 0) { return; }
            notes.Add("The uninstall arguments " + Options.UninstallArguments + " are left out, because the package "
                + "removes an MSI itself.");
            Options.UninstallArguments = "";
        }

        /// <summary>
        /// Says that the app is looked for more strictly than in the saved package, or returns an empty text. Packages
        /// from before had a pattern that also fitted other apps, such as "Git LFS" for "Git".
        /// </summary>
        /// <param name="saved">The package from before.</param>
        /// <param name="source">The installer for the new build.</param>
        /// <param name="appName">The app's name in the new build.</param>
        internal static string DescribeStricterName(SavedPackage saved, Source source, string appName)
        {
            string before = saved.ReadOptions().UninstallName;
            bool isEarlier = !saved.WasChosen("uninstall") && !PackagePlan.HasOwnCode(source)
                && NamePattern.ListEarlierSuggestions(saved.AppName, saved.Publisher).Contains(before);
            return !isEarlier ? "" : "The package now finds the app by "
                + NamePattern.Suggest(appName, source.Facts.Publisher.Value) + " and no longer by " + before
                + ", which could also fit another app. Test install and uninstall before you publish it.";
        }

        /// <summary>A property that the MSI doesn't know is ignored without a word, so it needs a look.</summary>
        private void CompareProperties(Source source)
        {
            if (source.Main.Kind != InstallerKind.Msi || Options.Properties.Count == 0) { return; }
            IEnumerable<string> unknown = MsiChoices.FindUnknown(source.Main.Path, Options.Properties);
            // Some MSI files use a property without listing it. Then the old one didn't list it either.
            if (saved.MsiPath.Length > 0)
            {
                unknown = unknown.Except(MsiChoices.FindUnknown(saved.MsiPath, Options.Properties));
            }
            questions.AddRange(unknown.Select(choice => "The new MSI doesn't know " + choice
                + ", which you chose, so it may do nothing now."));
        }

        private void CompareTransforms(Source source)
        {
            if (Options.Transforms == null) { return; }
            string[] missing = Options.Transforms
                .Except(source.AllTransforms, StringComparer.OrdinalIgnoreCase).ToArray();
            Options.Transforms = Options.Transforms.Except(missing).ToArray();
            questions.AddRange(missing.Select(name => "The transform " + name + ", which you chose, is not beside the "
                + "new MSI, so it would not be used. Put both in one folder and choose that folder."));
        }

        private void CompareSecretFiles(Source source)
        {
            string[] missing = Options.RemoveAfterRun
                .Except(source.Files, StringComparer.OrdinalIgnoreCase).ToArray();
            Options.RemoveAfterRun = Options.RemoveAfterRun.Except(missing).ToArray();
            questions.AddRange(missing.Select(name => "The secret file " + name + " is not beside the new installer, "
                + "so it would not be in the package. Put both in one folder and choose that folder."));
        }

        private void CompareScripts(IReadOnlyList<string> added)
        {
            // The order counts, so the new lines go where the first line that they replace was.
            List<string> lines = PackageScript.FindNotReplaced(Options.Scripts, added).ToList();
            int place = Options.Scripts.TakeWhile(lines.Contains).Count();
            lines.InsertRange(place, added);
            MissingScripts = PackageScript.FindMissing(lines.Except(added));
            Options.Scripts = lines.Except(MissingScripts).ToArray();
            questions.AddRange(MissingScripts.Select(line => "A script is not there, so it would not run: " + line
                + ". Add it again."));
        }

        private void CompareChoices()
        {
            string pattern = Options.UninstallName;
            if (pattern.Length > 0 && !NamePattern.Finds(pattern, NewName) && NamePattern.Finds(pattern, saved.AppName))
            {
                questions.Add("The uninstall name " + pattern + " doesn't fit the new name " + NewName + ".");
            }
            // 8.7 must not be found in 18.75.
            string oldVersion = @"(?<![\d.])" + Regex.Escape(saved.AppVersion) + @"(?!\d)";
            var paths = new Dictionary<string, string>
            {
                ["The file that detects the app"] = Options.DetectFile,
                ["What must be there too"] = string.Join("; ", Options.AlsoDetect),
                ["A firewall rule"] = string.Join("; ", Options.FirewallRules),
                ["The program that the shortcut opens"] = Options.ShortcutTarget,
                ["The install arguments"] = Options.InstallArguments ?? ""
            };
            foreach (KeyValuePair<string, string> path in paths)
            {
                if (saved.AppVersion.Length > 0 && Regex.IsMatch(path.Value, oldVersion))
                {
                    questions.Add(path.Key + " has the old version in it: " + path.Value
                        + (path.Key == "A firewall rule" ? ". " + FirewallRule.Version + " in its path always is the "
                            + "version of the package." : ""));
                }
            }
        }

        private void DescribeDetection(Source source)
        {
            bool usesCode = Options.DetectFile.Length == 0 && Options.UninstallName.Length == 0
                && PackagePlan.HasOwnCode(source);
            string code = source.Facts.ProductCode.Length > 0 ? source.Facts.ProductCode : source.Main.BundleId;
            // There, the new version always is the oldest one that counts.
            if (PackagePlan.UsesStoreApp(source, Options)) { return; }
            // Another product code means that a PC with the old version doesn't count as installed.
            if (usesCode && code != saved.ProductCode) { return; }
            Version minimum = VersionText.Parse(Options.MinimumVersion);
            Version old = VersionText.Parse(saved.ListedVersion);
            if (minimum != null && old != null && minimum > old) { return; }
            // Without a newer version there is nothing to tell them apart by.
            Version now = VersionText.Parse(version.Value);
            if (old != null && now != null && now <= old) { return; }
            string earlier = saved.ListedVersion.Length > 0 ? saved.ListedVersion : "an earlier version";
            notes.Add("PCs that have " + earlier + " count as installed, so they don't get this version. "
                + "To update them too, enter " + version.Value + " as the oldest version that counts. "
                // An MSI always gives Windows its own version. Other installers can list another one.
                + (source.Main.Kind == InstallerKind.Msi ? ""
                    : "Test that on one PC first: Windows must list the same version after the install. ")
                + "Leave it for an app that updates itself.");
        }

        private void AddChange(string name, string before, string after)
        {
            if (before != after) { changes.Add(new UpdateChange(name, before, after)); }
        }

        private static string OrNobody(string signer) => signer.Length == 0 ? "nobody" : signer;
    }
}
