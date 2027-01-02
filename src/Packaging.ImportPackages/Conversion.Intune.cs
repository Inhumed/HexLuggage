using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Packaging.Delivery;
using Packaging.Packages;

namespace Packaging.ImportPackages
{
    /// <summary>
    /// The values for Intune. They wait in the package until its first publish, and then Intune's page shows them.
    /// </summary>
    internal sealed partial class Conversion
    {
        private static readonly string[] OwnCommands = { "installScript", "installArguments", "uninstallScript",
            "uninstallArguments" };

        private void ConvertIntune()
        {
            TakeAnswer("description", old.Text("intune.description"), "intune.description");
            TakeAnswer("owner", old.Text("intune.owner"), "intune.owner");
            TakeAnswer("developer", old.Text("intune.developer"), "intune.developer");
            TakeAnswer("informationUrl", old.Text("intune.informationUrl"), "intune.informationUrl");
            TakeAnswer("privacyUrl", old.Text("intune.privacyInformationUrl"), "intune.privacyInformationUrl");
            TakeYesNo("featured", "intune.showAsFeatured");
            TakeYesNo("allowUninstall", "intune.allowAvailableUninstall");
            const string exists = "The name has to exist in your Intune.";
            TakeAnswer("categories", string.Join("; ", old.Texts("intune.categoryNames")), "intune.categoryNames",
                exists);
            TakeAnswer("scopeTags", string.Join("; ", old.Texts("intune.scopeTagNames")), "intune.scopeTagNames",
                exists);
            TakeAnswer("diskMB", old.Text("intune.minimumFreeDiskSpaceMb"), "intune.minimumFreeDiskSpaceMb");
            const string windows = "intune.minimumWindowsRelease";
            string release = FindRelease(old.Text(windows));
            TakeAnswer("minimumWindows", release.Length > 0 ? release : old.Text(windows), windows);
            ConvertMinutes();
            ConvertPlatforms();
            Leave("Logo", "intune.iconPath", "Choose the picture again on Intune's page, after the first publish.");
            foreach (string name in OwnCommands)
            {
                Leave("Command for Intune", "intune." + name, target.IsPlain ? "Enter the whole command on Intune's "
                    + "page, "
                    + "after the first publish." : "Intune starts our wrapper, with a command that the tool writes.");
            }
            ConvertCodes();
            ConvertOtherPackages();
            ConvertAssignments();
        }

        private void TakeYesNo(string key, string path)
        {
            string value = old.Text(path);
            TakeAnswer(key, value.Equals("true", StringComparison.OrdinalIgnoreCase) ? "yes"
                : value.Equals("false", StringComparison.OrdinalIgnoreCase) ? "no" : value, path);
        }

        /// <summary>
        /// Our name for a Windows release, such as 11-23H2. Empty when it is not clear which one it is.
        /// </summary>
        internal static string FindRelease(string text)
        {
            Match match = Regex.Match(text, @"^(?:w(?:in(?:dows)?)?)?[ _-]*(10|11)?[ _-]*(\d{2}H\d|\d{4})$",
                RegexOptions.IgnoreCase);
            if (!match.Success) { return ""; }
            string[] found = DeliveryField.Find("minimumWindows").Allowed.Where(name =>
                name.EndsWith("-" + match.Groups[2].Value, StringComparison.OrdinalIgnoreCase)
                && (!match.Groups[1].Success || name.StartsWith(match.Groups[1].Value))).ToArray();
            // 21H2 alone can be Windows 10 or 11.
            return found.Length == 1 ? found[0] : "";
        }

        private void ConvertMinutes()
        {
            const string path = "intune.installationTimeRequiredMins";
            string text = old.Text(path);
            bool isNumber = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int minutes)
                && minutes >= 1 && minutes <= 1440;
            Take("Minutes for the install", text, path, () => options.TimeoutMinutes = minutes,
                isNumber ? "" : "Only a whole number from 1 to 1440 can be used.", "It became the time limit of the "
                + "installer. Intune gets that and the time that the package may wait.");
        }

        private void ConvertPlatforms()
        {
            const string flags = "intune.architectureFlags";
            const string earlier = "intune.architecture";
            IReadOnlyList<string> names = old.Texts(flags);
            string path = flags;
            if (names.Count == 0)
            {
                string one = old.Text(earlier);
                names = one.Length == 0 || one == "Auto" ? new string[0] : new[] { one };
                path = earlier;
            }
            else { Leave("Kind of Windows, earlier form", earlier, "The newer form counts."); }
            if (names.Count == 0) { return; }
            names = names.Select(name => name.ToLowerInvariant()).ToList();
            string shown = string.Join("; ", names);
            string[] known = names.Where(name => name == "x64" || name == "arm64").ToArray();
            if (known.Length == names.Count) { TakeAnswer("architectures", shown, path); }
            else
            {
                Add(Fate.Left, "Kinds of Windows", shown, "Our wrapper needs 64-bit Windows, which also runs 32-bit "
                    + "apps. "
                    + "So Intune gets what the new installer says. Change it on Intune's page if that is wrong.", path);
            }
        }

        private void ConvertCodes()
        {
            var codes = new List<string>();
            foreach (OldPart part in old.Parts("intune.returnCodes"))
            {
                string path = old.Shorten(part.Path);
                string code = part.Text("code");
                string type = part.Text("type");
                string key = Regex.Replace(type, @"[\s_-]", "");
                string known = new[] { "success", "softReboot", "hardReboot", "retry", "failed" }.FirstOrDefault(name =>
                    name.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? type;
                string entry = code + "=" + known;
                string problem = codes.Any(other => other.StartsWith(code + "=")) ? "The code is there twice."
                    : DeliveryField.Find("returnCodes").GetProblem(entry);
                string look = "Intune gets it in addition to the usual ones. Our wrapper also uses the codes from "
                    + "70001.";
                Take("Return code", code + " (" + type + ")", path, () => codes.Add(entry), problem, look);
                Add(Fate.NotNeeded, "Description of return code " + code, part.Text("description"),
                    "Intune has no place for it.", path + ".description");
            }
            if (codes.Count > 0) { choices.Answers["returnCodes"] = string.Join(";", codes); }
        }

        // ----- Other packages and people -----

        private void ConvertOtherPackages()
        {
            var needed = new List<string>();
            foreach (OldPart part in old.Parts("intune.dependencies"))
            {
                string path = old.Shorten(part.Path);
                string name = part.Text("folderName");
                bool isInstalled = part.Text("autoInstall").Length == 0 || part.IsOn("autoInstall");
                Take("Needs this package first", name + (isInstalled ? "" : ", only checked"), path, () =>
                    needed.Add(name + (isInstalled ? "" : "=check")),
                    GetPackageProblem(name));
                string type = part.Text("type");
                Add(Fate.NotNeeded, "Type of " + name, type, "The name is enough.", path + ".type");
                Add(Fate.Left, "Oldest version of " + name, part.Text("minimumVersion"), "Here the live version of "
                    + "that package counts.", path + ".minimumVersion");
                Add(Fate.Left, "Note about " + name, part.Text("note"), "There is no place for it.", path + ".note");
            }
            if (needed.Count > 0) { choices.Answers["dependencies"] = string.Join(";", needed.Distinct()); }

            const string start = "intune.supersedence.";
            string mode = old.Text(start + "mode");
            string target = old.Text(start + "targetFolderName");
            bool isRemoved = old.IsOn(start + "uninstallPreviousVersion");
            if (mode == "Definition")
            {
                Take("Replaces this package", target.Length == 0 ? "No name" : target + (isRemoved
                    ? ", uninstalled first" : ""), start + "targetFolderName", () =>
                    choices.Answers["replaces"] = target + (isRemoved ? "=uninstall" : ""), GetPackageProblem(target));
            }
            else
            {
                Add(Fate.Left, "Replaces", target, "It was not in use.", start + "targetFolderName");
                if (mode == "PreviousVersion")
                {
                    Take("Replaces", "Its own earlier version" + (isRemoved ? ", uninstalled first" : ""),
                        start + "mode", () => choices.Answers["replacesOlder"] = isRemoved ? "uninstall" : "update",
                        look: "It counts from the second version that you publish here. Link the app that the older "
                        + "tool made in Intune, on the page Supersedence.");
                }
                else if (mode != "None" && mode.Length > 0)
                {
                    Add(Fate.Left, "Replaces", mode, "This tool doesn't know this word. Set it on Intune's page.",
                        start + "mode");
                }
            }
            if (!choices.Answers.ContainsKey("replaces") && !choices.Answers.ContainsKey("replacesOlder"))
            {
                LeaveYes("Uninstall the earlier version", start + "uninstallPreviousVersion", "It belongs to the "
                    + "package that this one replaces.");
            }
            foreach (string name in new[] { "targetType", "targetPackageId", "targetVersion" })
            {
                Add(Fate.NotNeeded, "About the replaced package", old.Text(start + name), "The name is enough.",
                    start + name);
            }
        }

        private string GetPackageProblem(string name)
        {
            return isPackage(name) ? "" : "There is no package with this name here. Import that one too, and then "
                + "enter its new name on Intune's page.";
        }

        /// <summary>
        /// They decide which PCs get the app, so a person enters them again. The older app may still be assigned to the
        /// same people.
        /// </summary>
        private void ConvertAssignments()
        {
            foreach (OldPart part in old.Parts("intune.assignments"))
            {
                string group = part.Text("groupId");
                string intent = part.Text("intent");
                string mode = part.Text("assignmentMode");
                string path = old.Shorten(part.Path);
                string kind = part.Text("targetType");
                string rest = string.Join("\n", part.ListRest().Select(entry => entry.Key.Split('.').Last() + ": "
                    + entry.Value));
                Add(Fate.Left, "Assignment", (group.Length == 0 ? "No group" : group)
                    + (kind == "Group" ? "" : " (" + kind + ")") + ", " + (mode == "include" ? ""
                    : mode == "exclude" ? "left out of " : mode + " ") + intent, "Enter it on Intune's page when the "
                    + "new app may go to these people. That page also takes "
                    + "a filter, times and messages.", path, rest);
            }
            Leave("Suggested assignment", "intune.suggestedAssignment", "The older tool doesn't use it any more "
                + "either.");
        }
    }
}
