using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>What the packager entered in the window. Has no controls, so it can be tested.</summary>
    internal sealed class PackageEntries
    {
        public string AppName { get; set; } = "";
        public string AppVersion { get; set; } = "";
        public string Name { get; set; } = "";
        public string Type { get; set; } = "Applications";
        public string InstallArguments { get; set; } = "";
        public bool HasNoArguments { get; set; }
        /// <summary>The ticked transforms.</summary>
        public IReadOnlyList<string> Transforms { get; set; } = new string[0];
        /// <summary>One NAME=value on each line.</summary>
        public string Properties { get; set; } = "";
        public string UninstallName { get; set; } = "";
        public string UninstallArguments { get; set; } = "";
        /// <summary>The program needs no installer, so the package copies it to the folder in CopyTo.</summary>
        public bool Copies { get; set; }
        public string CopyTo { get; set; } = "";
        public bool AddToPath { get; set; }
        public bool AcceptLicense { get; set; }
        /// <summary>The same for an MSI, where a property does it.</summary>
        public bool AcceptMsiLicense { get; set; }
        public bool HasShortcut { get; set; }
        /// <summary>The package looks for the program after the install, so ShortcutTarget is not used.</summary>
        public bool FindsProgram { get; set; }
        public string ShortcutTarget { get; set; } = "";
        public bool ShortcutForEveryone { get; set; }
        public bool KeepInstallerShortcut { get; set; }
        public string ShortcutName { get; set; } = "";
        public bool ShortcutOnRequest { get; set; }
        public string DetectFile { get; set; } = "";
        public string MinimumVersion { get; set; } = "";
        /// <summary>One rule on each line.</summary>
        public string AlsoDetect { get; set; } = "";
        /// <summary>The installer runs as the signed-in user, and the package still as SYSTEM.</summary>
        public bool InstallAsUser { get; set; }
        public bool SkipInstalled { get; set; }
        public bool AllowRepair { get; set; }
        public string RefuseWhenOpen { get; set; } = "";
        /// <summary>Any program in the app's own folder counts as open.</summary>
        public bool RefuseWhenAppOpen { get; set; }
        public string Wait { get; set; } = "60";
        public bool GoOnAfterWait { get; set; }
        public IReadOnlyList<string> Busy { get; set; } = new string[0];
        public bool TriesAgain { get; set; } = true;
        public string RetryHours { get; set; } = "4";
        public string RetryDays { get; set; } = "7";
        /// <summary>In MB. Empty means the suggestion.</summary>
        public string FreeSpace { get; set; } = "";
        public bool StopForRestart { get; set; }
        public UpdaterChoice Updater { get; set; } = new UpdaterChoice();
        /// <summary>One file on each line.</summary>
        public string SecretFiles { get; set; } = "";
        public bool RemovesOlder { get; set; }
        /// <summary>Empty means the same name as for the uninstall.</summary>
        public string RemoveOlder { get; set; } = "";
        /// <summary>One script on each line.</summary>
        public string Scripts { get; set; } = "";
        /// <summary>One rule on each line.</summary>
        public string FirewallRules { get; set; } = "";
        public bool FirewallBeforeInstall { get; set; }
        public bool ReplaceFirewallRules { get; set; }
        public string Timeout { get; set; } = "60";

        /// <summary>True when the package runs an MSI, so it takes properties instead of arguments.</summary>
        public static bool RunsMsi(Source source) => source.Main.Kind == InstallerKind.Msi;

        /// <summary>
        /// The uninstall pattern to start with. Empty when the installer's own code is a better way to find the app.
        /// </summary>
        public static string SuggestUninstallName(Source source, string appName)
        {
            bool hasOwnCode = RunsMsi(source) || source.Main.Kind == InstallerKind.WixBundle
                || source.Main.StoreApp.Length > 0;
            return hasOwnCode ? "" : NamePattern.Suggest(appName, source.Facts.Publisher.Value);
        }

        /// <summary>
        /// Turns the entries into the options that the command line also uses. A value that is still what the tool
        /// found stays empty, so the package records where it came from.
        /// </summary>
        public PackageOptions ToOptions(Source source)
        {
            bool runsMsi = RunsMsi(source);
            bool copies = Copies && !runsMsi;
            var options = new PackageOptions
            {
                AppName = KeepChange(AppName, source.AppName.Value),
                AppVersion = KeepChange(AppVersion, source.Version.Value),
                Name = KeepChange(Name, PackageName.Suggest(source.Facts.Publisher.Value, AppName)),
                Type = Type,
                InstallArguments = runsMsi || copies ? null : GetInstallArguments(source),
                UninstallName = copies ? "" : KeepChange(UninstallName, SuggestUninstallName(source, AppName)),
                UninstallArguments = runsMsi || copies ? "" : UninstallArguments,
                DetectFile = copies ? "" : DetectFile,
                MinimumVersion = MinimumVersion,
                AlsoDetect = SplitLines(AlsoDetect).ToArray(),
                InstallAsUser = InstallAsUser && !copies,
                SkipInstalled = SkipInstalled,
                AllowRepair = runsMsi && AllowRepair,
                RefuseWhenOpen = RefuseWhenOpen,
                Start = GetStart(source),
                Updater = Updater,
                RemoveAfterRun = SplitLines(SecretFiles).ToArray(),
                RemoveOlder = !RemovesOlder ? "" : RemoveOlder.Length == 0 ? PackageOptions.OwnName : RemoveOlder,
                Scripts = SplitLines(Scripts).ToArray(),
                FirewallRules = SplitLines(FirewallRules).ToArray(),
                FirewallBeforeInstall = FirewallBeforeInstall,
                ReplaceFirewallRules = ReplaceFirewallRules,
                CopyTo = !copies ? ""
                    : CopyTo == ProgramFolder.Suggest(AppName) ? PackageOptions.SuggestedFolder : CopyTo,
                AddToPath = copies && AddToPath,
                AcceptLicense = copies && AcceptLicense && ProgramLicense.Find(source) != null,
                TimeoutMinutes = int.Parse(Timeout),
                ShortcutTarget = !HasShortcut ? "" : FindsProgram ? PackageOptions.FindProgram : ShortcutTarget,
                ShortcutForEveryone = HasShortcut && ShortcutForEveryone,
                KeepInstallerShortcut = HasShortcut && KeepInstallerShortcut,
                ShortcutName = HasShortcut ? KeepChange(ShortcutName, Packages.ShortcutName.Suggest(AppName)) : "",
                ShortcutOnRequest = HasShortcut && ShortcutOnRequest
            };
            if (!runsMsi) { return options; }
            // The same ones as setup.ini names are left to it.
            if (!Transforms.SequenceEqual(source.Transforms, StringComparer.OrdinalIgnoreCase))
            {
                options.Transforms = Transforms;
            }
            MsiLicense license = AcceptMsiLicense ? MsiLicense.Find(source) : null;
            if (license != null) { options.Properties[license.Property] = license.Value; }
            // What somebody typed counts more, also for the license.
            foreach (string line in SplitLines(Properties))
            {
                int equals = line.IndexOf('=');
                options.Properties[line.Substring(0, equals)] = line.Substring(equals + 1);
            }
            return options;
        }

        private StartConditions GetStart(Source source)
        {
            string space = KeepChange(FreeSpace, StartConditions.SuggestSpace(source).ToString());
            var start = new StartConditions
            {
                WhenAppOpen = RefuseWhenAppOpen,
                WaitMinutes = int.Parse(Wait),
                GoOnAfterWait = GoOnAfterWait,
                Busy = Busy,
                FreeSpaceMB = space.Length == 0 ? (int?)null : int.Parse(space),
                StopForRestart = StopForRestart
            };
            start.RetryHours = TriesAgain ? int.Parse(RetryHours) : 0;
            if (TriesAgain) { start.RetryDays = int.Parse(RetryDays); }
            return start;
        }

        private string GetInstallArguments(Source source)
        {
            if (HasNoArguments) { return ""; }
            // A package that was opened again can have the ones for one user.
            bool isKnown = new[] { false, true }.Select(asUser => SilentMethod.For(source.Main, asUser).Install)
                .Any(known => known.Certainty == Certainty.Recognized && InstallArguments == known.Value);
            // Null means the known arguments of this kind of installer.
            return isKnown ? null : InstallArguments;
        }

        private static string KeepChange(string entry, string found) => entry == found ? "" : entry;

        internal static IEnumerable<string> SplitLines(string text)
        {
            return text.Split('\r', '\n').Select(line => line.Trim()).Where(line => line.Length > 0);
        }
    }

    /// <summary>Checks one entry at a time. Each method says how to fix it, or returns an empty text.</summary>
    internal static class EntryChecks
    {
        public static string GetNameProblem(string name)
        {
            if (name.Length == 0) { return "Enter a name, such as Google.Chrome."; }
            return PackageName.IsValid(name) ? ""
                : "Use Publisher.Product, with only letters, digits and hyphens, such as Google.Chrome.";
        }

        public static string GetInstallProblem(string arguments, bool hasNoArguments)
        {
            return arguments.Length > 0 || hasNoArguments ? ""
                : "Enter the arguments that make this installer silent. Its maker's website often lists them.";
        }

        public static string GetFilesProblem(string files, Source source)
        {
            string missing = PackageEntries.SplitLines(files).FirstOrDefault(file => source.FindFile(file) == null);
            return missing == null ? "" : "The folder has no file " + missing
                + ". Enter it as it is in the folder, such as config\\key.txt.";
        }

        public static string GetPropertiesProblem(string properties)
        {
            string wrong = PackageEntries.SplitLines(properties).FirstOrDefault(line => line.IndexOf('=') < 1);
            if (wrong != null) { return "This line is not NAME=value: " + wrong; }
            return PackageEntries.SplitLines(properties)
                .Select(line => PackagePlan.GetPropertyProblem(line.Substring(0, line.IndexOf('='))))
                .FirstOrDefault(problem => problem.Length > 0) ?? "";
        }

        /// <param name="main">The installer that should run as the signed-in user.</param>
        /// <param name="properties">The MSI properties, one on each line.</param>
        public static string GetUserProblem(InstallerInfo main, string properties)
        {
            string scope = PackageEntries.SplitLines(properties).LastOrDefault(line => line.StartsWith("ALLUSERS="));
            return PackagePlan.GetUserProblem(main, scope?.Substring("ALLUSERS=".Length).Trim());
        }

        /// <param name="pattern">Regular expression for the app's name in Windows.</param>
        /// <param name="isRequired">False when the installer's own code can be used instead.</param>
        public static string GetPatternProblem(string pattern, bool isRequired)
        {
            if (pattern.Length == 0)
            {
                return isRequired ? "Enter how the app's name starts, such as ^Sample App." : "";
            }
            return NamePattern.GetProblem(pattern);
        }

        public static string GetVersionProblem(string version)
        {
            return version.Length == 0 || Regex.IsMatch(version, @"^\d{1,9}(\.\d{1,9}){1,3}$") ? ""
                : "Use two to four numbers with dots between them, such as 8.7.1.";
        }

        public static string GetTimeoutProblem(string minutes)
        {
            return int.TryParse(minutes, out int number) && number >= 1 && number <= 1440 ? ""
                : "Enter a whole number from 1 to 1440.";
        }

        public static string GetWaitProblem(string minutes) => StartConditions.GetWaitProblem(ReadNumber(minutes));

        /// <summary>Empty means the suggestion.</summary>
        public static string GetSpaceProblem(string megabytes)
        {
            return megabytes.Length == 0 ? "" : StartConditions.GetSpaceProblem(ReadNumber(megabytes));
        }

        public static string GetHoursProblem(string hours, string waitMinutes)
        {
            int number = ReadNumber(hours);
            // 0 would mean one try, and there is a tick box for that.
            return StartConditions.GetRetryProblem(number == 0 ? -1 : number, 1, ReadNumber(waitMinutes));
        }

        /// <summary>The same hours, or more when the package itself waits longer than that.</summary>
        public static string FitHours(string hours, string waitMinutes)
        {
            return Math.Max(ReadNumber(hours), ReadNumber(waitMinutes) / 60 + 1).ToString();
        }

        public static string GetDaysProblem(string days)
        {
            return StartConditions.GetRetryProblem(24, ReadNumber(days), 0);
        }

        // No entry may be below 0, so this is never a good one.
        private static int ReadNumber(string text) => int.TryParse(text, out int number) ? number : -1;
    }
}
