using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Packaging.Packages;

namespace Packaging.ImportPackages
{
    /// <summary>The installer, its arguments and the uninstall.</summary>
    internal sealed partial class Conversion
    {
        // NAME=value, NAME="a value", or a switch such as /qn.
        private const string MsiPart = @"([A-Za-z_][A-Za-z0-9_.]*)=(""(?:[^""]|"""")*""|[^\s""]*)|(""[^""]*""|\S+)";
        // The package always runs an MSI silently, without a restart and with a log of its own.
        private const string UsualSwitch = @"^/(q\w*[-+!]*|quiet|passive|norestart|i|package)$";

        private void ConvertInstaller()
        {
            options.AppVersion = FindVersion();
            Add(Fate.Look, "Version", options.AppVersion, "The version of the new installer counts.",
                old.IsOn("packaging.useManualVersion") ? "packaging.manualVersion" : "discovery.version");
            if (!old.IsOn("packaging.useManualVersion"))
            {
                Leave("Version by hand", "packaging.manualVersion", "It was not in use.");
            }
            else if (options.AppVersion.Length == 0 || options.AppVersion != old.Text("packaging.manualVersion"))
            {
                Add(Fate.Left, "Version by hand", "Yes, but " + (old.Text("packaging.manualVersion").Length == 0
                    ? "without a version" : old.Text("packaging.manualVersion")), "That is no version. Enter it on "
                    + "the page \"" + FoundPage + "\".",
                    "packaging.useManualVersion");
            }
            Leave("File that says the version", "packaging.versionKeyFile", "The tool reads the version from the "
                + "installer. If it can't, enter it on the page \"" + FoundPage + "\".");
            string mode = old.Text("packaging.packagingMode");
            if (mode != "Standard")
            {
                Leave("Kind of packaging", "packaging.packagingMode", "This plugin only knows Standard.");
            }
            ConvertSource();
            ConvertArguments();
            if (old.Text("packaging.installAsContext") == "User")
            {
                Take("Installs as", "The signed-in user", "packaging.installAsContext", () =>
                    options.InstallAsUser = true, "", "The package itself runs as SYSTEM and starts only the installer "
                    + "as that user. In Intune it stays a package for SYSTEM.");
            }
            else if (old.Text("packaging.installAsContext") != "System")
            {
                Leave("Installs as", "packaging.installAsContext", "Only System and User are known.");
            }
            if (old.IsOn("packaging.generateNoPsadtWrapper"))
            {
                Add(target.IsPlain ? Fate.Taken : Fate.Look, "Without PSADT", "Yes", target.IsPlain ? ""
                    : "You chose our wrapper for the new package.", "packaging.generateNoPsadtWrapper");
            }
        }

        private void ConvertSource()
        {
            string[] names = Target.ListInstallerNames(old);
            choices.InstallerFile = names.FirstOrDefault(name => Regex.IsMatch(name, @"\.\w{2,4}$")) ?? "";
            bool isFolder = old.Text("packaging.sourceMode") == "Folder";
            const string choose = "You choose the installer in the next step.";
            Leave("Installer", "packaging.sourceInstallerPath", choose + (isFolder ? " It was a folder." : ""));
            Add(Fate.NotNeeded, "Name of the installer", old.Text("packaging.installerBaseName"), choose,
                "packaging.installerBaseName");
            Add(Fate.NotNeeded, "Name of the installer", old.Text("discovery.fileName"), choose, "discovery.fileName");
            if (isFolder)
            {
                Add(Fate.Look, "More than one file", "Yes", "Choose the whole folder in the next step, and not only "
                    + "the installer.", "packaging.sourceMode");
            }
            else if (old.Text("packaging.sourceMode") != "SingleFile")
            {
                Leave("Files", "packaging.sourceMode", "Only SingleFile and Folder are known.");
            }
            Add(Fate.Look, "File that starts the install", old.Text("packaging.folderEntryPointRelativePath"),
                "Choose this one if the tool asks.", "packaging.folderEntryPointRelativePath");
            foreach (OldPart file in old.Parts("extraFiles"))
            {
                Add(Fate.Left, "More files", file.Text("source"), JoinNotes("Put it in one folder with the installer, "
                    + "and "
                    + "choose that folder in the next step. A file with a secret also has to be named there under the "
                    + "files to remove after each run.", Name("It went to", file.Text("destination")),
                    Name("Note:", file.Text("note"))), old.Shorten(file.Path));
            }
            LeaveYes("Delete the files afterwards", "packaging.deleteFolderAfterDeployment", "The older tool did that "
                + "for "
                + "packages with secrets. Here you name each file with a secret under the files to remove after each "
                + "run, and only those go.");
            string modules = string.Join("; ", old.Texts("packaging.includeModules"));
            Add(Fate.Left, "PowerShell modules", modules, "The wrapper brings its own. If one of them hides a secret, "
                + "use the hidden values of this tool.", "packaging.includeModules");
        }

        private static string Name(string title, string value) => value.Length == 0 ? "" : title + " " + value + ".";

        private void ConvertArguments()
        {
            const string added = "packaging.installCommandLineArguments";
            const string earlier = "packaging.commandLineArguments";
            const string whole = "packaging.installArgumentListOverride";
            string path = old.Text(added).Length > 0 ? added : earlier;
            if (path == added && old.Text(earlier) != old.Text(added))
            {
                Leave("Install arguments, earlier name", earlier, "The newer name has others, and those count.");
            }
            string look = "";
            if (old.Text(whole).Length > 0)
            {
                Leave("Install arguments", path, "The older package replaced them with its own list of arguments.");
                path = whole;
                look = "The older package used exactly these, instead of the usual ones.";
            }
            string arguments = old.Text(path);
            if (arguments.Length == 0) { return; }
            if (target.RunsMsi && !target.IsPlain && !Line.HasSecret(arguments)) { ConvertProperties(arguments, path); }
            else
            {
                Take("Install arguments", arguments, path, () => options.InstallArguments = arguments, "", look);
            }
        }

        private void ConvertProperties(string arguments, string path)
        {
            const string title = "Install arguments, for the MSI";
            foreach (Match match in Regex.Matches(arguments, MsiPart))
            {
                string name = match.Groups[1].Value.ToUpperInvariant();
                string value = Regex.Replace(match.Groups[2].Value, "^\"(.*)\"$", "$1").Replace("\"\"", "\"");
                if (name == "TRANSFORMS")
                {
                    string[] files = value.Split(';').Select(file => file.Split('\\', '/').Last().Trim())
                        .Where(file => file.Length > 0).ToArray();
                    Take("Transforms", string.Join("; ", files), path, () => options.Transforms = files, "",
                        "Put them in one folder with the MSI, and choose that folder in the next step.");
                }
                else if (name.Length > 0)
                {
                    Take(title, name + "=" + value, path, () => options.Properties[name] = value);
                }
                else if (Regex.IsMatch(match.Value, UsualSwitch, RegexOptions.IgnoreCase))
                {
                    Add(Fate.NotNeeded, title, match.Value, "The package always does that.", path);
                }
                else
                {
                    Add(Fate.Left, title, match.Value, "An MSI only takes properties here, such as NAME=value.", path);
                }
            }
        }

        // ----- Uninstall and repair -----

        private void ConvertUninstall()
        {
            const string filter = "packaging.uninstallDisplayNameFilter";
            const string arguments = "packaging.uninstallCommandLineArguments";
            string name = old.Text(filter);
            bool isNamed = false;
            if (target.RunsMsi && !target.IsPlain)
            {
                Add(Fate.NotNeeded, "Name to uninstall", name, "The package removes an MSI by its own code.", filter);
            }
            else
            {
                string pattern = ToPattern(name);
                string problem = name.Length == 0 ? "" : NamePattern.GetProblem(pattern);
                isNamed = Take("Name to uninstall", name, filter, () => options.UninstallName = pattern, problem,
                    "It became the pattern " + pattern + ". Check on the page \"" + MethodPage
                        + "\" that it finds only this app.");
            }
            Take("Uninstall arguments", old.Text(arguments), arguments, () =>
                options.UninstallArguments = old.Text(arguments), target.RunsMsi
                    ? "An MSI needs none, because the package removes it itself."
                    : isNamed ? "" : "They need the app's name in Windows. Enter both on the page \""
                        + MethodPage + "\".");
            Leave("Path of the uninstaller", "packaging.uninstallerFixedPath", "The package finds the uninstaller "
                + "through Windows' list of apps.");
            Leave("Uninstaller in the package", "packaging.uninstallerBundledFileName", "Put it beside the installer, "
                + "and start it from a script of your own after the uninstall.");
            LeaveYes("A script uninstalls it", "packaging.uninstallHandledByHook", "Here the package uninstalls the "
                + "app itself, and your own scripts can run before and after that.");
            const string msiOnly = "Here only a package with an MSI can repair.";
            LeaveYes("Repair", "packaging.exeRepairEnabled", msiOnly);
            Leave("Repair arguments", "packaging.repairCommandLineArguments", msiOnly);
        }

        /// <summary>
        /// The older tool doesn't say what its text is. With a sign of a regular expression it stays. With a star it is
        /// a name with any text there, and otherwise a part of the name.
        /// </summary>
        internal static string ToPattern(string name)
        {
            if (Regex.IsMatch(name, @"[\\^$|\[\]{}]|\.[*+]")) { return name; }
            if (!name.Contains("*")) { return Regex.Escape(name).Replace(@"\ ", " "); }
            string pattern = "^" + Regex.Escape(name).Replace(@"\*", ".*").Replace(@"\ ", " ") + "$";
            return Regex.Replace(pattern, @"^\^(\.\*)+|(\.\*)+\$$", "");
        }
    }
}
