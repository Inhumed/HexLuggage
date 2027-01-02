using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Packaging.Packages
{
    /// <summary>What the packager chose. Everything that is left empty is filled in from the installer.</summary>
    public sealed class PackageOptions
    {
        public PackageUse Use { get; set; } = PackageUse.Wrapper;
        public string Name { get; set; } = "";
        /// <summary>The app's name, when the installer has none or a wrong one.</summary>
        public string AppName { get; set; } = "";
        public string AppVersion { get; set; } = "";
        public string Type { get; set; } = "Applications";
        /// <summary>Null means the known silent arguments. Empty means the installer is silent by itself.</summary>
        public string InstallArguments { get; set; }
        /// <summary>Regular expression for the name in Windows' list of installed apps.</summary>
        public string UninstallName { get; set; } = "";
        /// <summary>For an uninstaller of an unknown kind.</summary>
        public string UninstallArguments { get; set; } = "";
        /// <summary>A file whose presence proves the app is there. Windows variables are allowed.</summary>
        public string DetectFile { get; set; } = "";
        public string MinimumVersion { get; set; } = "";
        /// <summary>More files and registry keys that must be there too. DetectionRule reads each line.</summary>
        public IReadOnlyList<string> AlsoDetect { get; set; } = new string[0];
        /// <summary>
        /// The installer runs as the signed-in user, for an app that belongs to one person. The package itself still
        /// runs as SYSTEM.
        /// </summary>
        public bool InstallAsUser { get; set; }
        /// <summary>Install changes nothing when this version or a newer one is there already.</summary>
        public bool SkipInstalled { get; set; }
        /// <summary>The package can also repair the app. Only for an MSI.</summary>
        public bool AllowRepair { get; set; }
        /// <summary>Names of programs, with ; between them. While one runs, the package changes nothing.</summary>
        public string RefuseWhenOpen { get; set; } = "";
        public StartConditions Start { get; set; } = new StartConditions();
        /// <summary>What the package does about the app's own updater.</summary>
        public UpdaterChoice Updater { get; set; } = new UpdaterChoice();
        /// <summary>Windows firewall rules. FirewallRule reads each line.</summary>
        public IReadOnlyList<string> FirewallRules { get; set; } = new string[0];
        /// <summary>
        /// The rules are there before the installer starts. If the install fails, the new ones are taken away again.
        /// </summary>
        public bool FirewallBeforeInstall { get; set; }
        /// <summary>
        /// Rules that others made for the same programs go. Windows makes some that block, and those would win.
        /// </summary>
        public bool ReplaceFirewallRules { get; set; }
        /// <summary>The packager's own scripts, in their order. PackageScript reads each line.</summary>
        public IReadOnlyList<string> Scripts { get; set; } = new string[0];
        /// <summary>
        /// Regular expression for the older versions to remove before the install, or OwnName. Empty to remove none.
        /// </summary>
        public string RemoveOlder { get; set; } = "";
        /// <summary>As RemoveOlder: the same name as for the uninstall.</summary>
        public const string OwnName = "auto";
        /// <summary>
        /// For a program without an installer: the folder in Program Files to copy it to, or SuggestedFolder. Empty to
        /// run the file as an installer.
        /// </summary>
        public string CopyTo { get; set; } = "";
        /// <summary>As CopyTo: a folder with the app's name.</summary>
        public const string SuggestedFolder = "auto";
        /// <summary>Put the folder of a copied program in the PATH, so its commands work in every window.</summary>
        public bool AddToPath { get; set; }
        /// <summary>Accept the license for every user. Only for programs in ProgramLicense.</summary>
        public bool AcceptLicense { get; set; }
        public int TimeoutMinutes { get; set; } = 60;
        public IDictionary<string, string> Properties { get; } = new Dictionary<string, string>();
        /// <summary>
        /// Files with secrets, as paths in the chosen folder. The package removes them from the PC after each real run.
        /// </summary>
        public IReadOnlyList<string> RemoveAfterRun { get; set; } = new string[0];
        /// <summary>
        /// Files beside the MSI that change it, in the order in which they are used. Null means the ones that
        /// setup.ini names.
        /// </summary>
        public IReadOnlyList<string> Transforms { get; set; }
        /// <summary>As ShortcutTarget: the package looks for the program on the PC, after the install.</summary>
        public const string FindProgram = "auto";

        /// <summary>The program that a desktop shortcut opens, or FindProgram. Empty for no shortcut.</summary>
        public string ShortcutTarget { get; set; } = "";
        /// <summary>The shortcut's name, without .lnk. Empty for the app's name.</summary>
        public string ShortcutName { get; set; } = "";
        /// <summary>One shortcut on the public desktop, instead of one on each user's own desktop.</summary>
        public bool ShortcutForEveryone { get; set; }
        /// <summary>Leave the shortcut that the installer itself puts on the public desktop.</summary>
        public bool KeepInstallerShortcut { get; set; }
        /// <summary>Only create the shortcut when Install is started with -DesktopShortcut.</summary>
        public bool ShortcutOnRequest { get; set; }
        /// <summary>Splits RefuseWhenOpen into names without .exe.</summary>
        public static IReadOnlyList<string> SplitPrograms(string text)
        {
            return text.Split(';').Select(name => Regex.Replace(name.Trim(), @"\.exe$", "", RegexOptions.IgnoreCase))
                .Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Says how to fix RefuseWhenOpen, or returns an empty text.</summary>
        public static string GetProgramsProblem(string text)
        {
            return SplitPrograms(text).All(name => name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0) ? ""
                : "Use names as Task Manager shows them, with ; between them, such as chrome.exe. No folders.";
        }

        /// <summary>The template that the choices started with, only to find the package later.</summary>
        public string Template { get; set; } = "";
        /// <summary>That template's answers for Intune and BMC. They count until somebody enters others.</summary>
        internal Newtonsoft.Json.Linq.JObject TemplateAnswers { get; set; } = new Newtonsoft.Json.Linq.JObject();

        /// <summary>Remembers the same template as another package, without its choices.</summary>
        public void KeepTemplate(PackageOptions other)
        {
            Template = other.Template;
            TemplateAnswers = other.TemplateAnswers;
        }

        /// <summary>Replace the build that is already in Generated.</summary>
        public bool Replace { get; set; }
    }
}
