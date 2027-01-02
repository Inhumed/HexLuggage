using System.Collections.Generic;
using System.Linq;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.ImportPackages
{
    /// <summary>What happens around the install: a shortcut, firewall rules and scripts.</summary>
    internal sealed partial class Conversion
    {
        private static readonly string[] Everything = { "", "any", "*" };
        // For each row of the older tool, when our own script runs.
        private static readonly Dictionary<string, string[]> Moments = new Dictionary<string, string[]>
        {
            ["Pre-Deployment"] = new[] { "Before", "Install" }, ["Post-Deployment"] = new[] { "After", "Install" },
            ["Pre-Repair"] = new[] { "Before", "Repair" }, ["Post-Repair"] = new[] { "After", "Repair" }
        };

        private void ConvertExtras()
        {
            const string shortcut = "packaging.createDesktopShortcut";
            const string search = "packaging.desktopShortcutSearchTerm";
            bool isWanted = old.IsOn(shortcut);
            Take("Desktop shortcut", isWanted ? "Yes" : "", shortcut, () =>
                options.ShortcutTarget = PackageOptions.FindProgram, options.InstallAsUser ? PackagePlan.NoUserShortcut
                    : "", "The package finds the program after the install and puts the shortcut on each user's own "
                    + "desktop. The page \"" + OptionsPage + "\" has the other choices.");
            Leave("Search for the shortcut", search, isWanted ? "Enter the full path of the program on the page \""
                + OptionsPage + "\" if the package finds the wrong one." : "No shortcut was wanted.");
            var rules = new List<string>();
            foreach (OldPart rule in old.Parts("runtime.firewallRules")) { ConvertFirewall(rule, rules); }
            options.FirewallRules = rules;
        }

        private void ConvertFirewall(OldPart rule, ICollection<string> rules)
        {
            string Read(string name) => Everything.Contains(rule.Text(name).ToLowerInvariant()) ? "" : rule.Text(name);
            string direction = rule.Text("direction");
            bool isIn = direction == "Inbound";
            string ports = Read(isIn ? "localPort" : "remotePort");
            string protocol = Read("protocol");
            string program = Read("programPath");
            string line = rule.Text("action") + (isIn ? " in" : direction == "Outbound" ? " out" : " " + direction)
                + (ports.Length > 0 ? " " + protocol + " " + ports
                : "") + (program.Length > 0 ? " " + program : "");
            string[] limits = new[] { isIn ? "remotePort" : "localPort", "localAddress", "remoteAddress" }
                .Where(name => Read(name).Length > 0).Select(name => name + " " + Read(name)).ToArray();
            string profile = Read("profile");
            string shown = JoinNotes(line, limits.Length > 0 ? "(" + string.Join(", ", limits) + ")" : "",
                profile.Length > 0 ? "(" + profile + ")" : "");
            string problem = limits.Length > 0 ? "It only counted for " + string.Join(" and ", limits) + ", and a rule "
                + "here would count for all. Make it with a script of your own, or in Group Policy."
                : rules.Contains(line) ? "The same rule is there already." : FirewallRule.GetProblem(new[] { line });
            string look = JoinNotes(profile.Length > 0 ? "Here a rule counts on every network, and not only on "
                + profile + "." : "", protocol.Length > 0 && ports.Length == 0 ? "Here a rule without a port counts "
                + "for every protocol, and not only for " + protocol + "." : "");
            Take("Firewall rule", shown, old.Shorten(rule.Path), () => rules.Add(line), problem, look);
            foreach (string name in new[] { "ruleId", "description" })
            {
                Add(Fate.NotNeeded, "Firewall rule, " + (name == "ruleId" ? "its number" : "its description"),
                    rule.Text(name), "The package names its rules itself.", old.Shorten(rule.Path) + "." + name);
            }
        }

        // ----- Scripts -----

        private void ConvertScripts()
        {
            var taken = new List<string>();
            foreach (OldPart part in old.Parts("runtime.deploymentScripts")) { ConvertScript(part, taken); }
            options.Scripts = taken;
            foreach (string name in new[] { "preScript", "postScript" })
            {
                Leave("Script, earlier form", "runtime." + name, "Add it again on the page \"" + OptionsPage
                    + "\" if it still has to run " + (name == "preScript" ? "before" : "after") + " the install.");
            }
            LeaveYes("Delete the files afterwards", "runtime.deleteFolderAfterDeployment", "It is the earlier form of "
                + "deleteFolderAfterDeployment in packaging.");
        }

        private void ConvertScript(OldPart part, ICollection<string> taken)
        {
            string type = part.Text("type");
            string script = part.Text("script");
            string file = script.Split('\\', '/').Last();
            string path = old.Shorten(part.Path);
            ScriptText text = ScriptText.Read(script);
            bool isKnown = Moments.TryGetValue(type, out string[] moment);
            string problem = !isKnown ? "The older package ran it itself to " + type.ToLowerInvariant() + " the app. "
                + "Here "
                    + "the package starts the installer. Enter what this script does as arguments or as your own steps."
                : !file.EndsWith(".ps1", System.StringComparison.OrdinalIgnoreCase)
                    ? "Only PowerShell scripts (.ps1) can be used. Such a script can start another program."
                : moment[1] == "Repair" && !target.RunsMsi ? "Here only a package with an MSI can repair." : "";
            string look = JoinNotes("The tool asks for the file on the page \"" + OptionsPage
                + "\", and it only runs after you added it there.",
                text.UsesPsadt ? "It uses commands of PSADT, which our wrapper doesn't have, so it has to change first."
                    : "");
            if (script.Length == 0) { return; }
            if (problem.Length == 0 && target.IsPlain) { problem = NoWrapper; }
            if (problem.Length == 0)
            {
                taken.Add(PackageScript.Write(moment[0], new[] { moment[1] }, file));
                options.AllowRepair |= moment[1] == "Repair";
            }
            Add(problem.Length > 0 ? Fate.Left : Fate.Look, "Script, " + type, script, problem.Length > 0 ? problem
                : look,
                path, text.Shown);
            Add(Fate.Left, "Arguments of " + file, part.Text("arguments"), "Our scripts get none. Put them into the "
                + "script.", path + ".arguments");
            Add(Fate.Left, "Good codes of " + file, part.Text("successCodes"), "Here a script is fine when it ends "
                + "with "
                + "0, or with 3010 for a restart. Change the script if it ends with others.", path + ".successCodes");
            if (part.IsOn("runOnFailure"))
            {
                Add(Fate.Left, file + " also runs after a failure", "Yes", "Here a script after the install only runs "
                    + "when the install worked.", path + ".runOnFailure");
            }
        }
    }
}
