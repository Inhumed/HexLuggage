using System;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Packaging.Installers;

namespace Packaging.Packages
{
    /// <summary>Writes the README and the change notes that travel inside a package.</summary>
    internal static class PackageDocs
    {
        /// <summary>The command that Intune runs, up to the action.</summary>
        internal const string CommandStart = ProgramStart + ScriptName + " -Action ";
        internal const string ProgramStart =
            "powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File ";
        internal const string ScriptName = "Invoke-Package.ps1";

        public static string GetChangelog(PackagePlan plan, DateTime date)
        {
            return string.Format(CultureInfo.InvariantCulture, "# Changelog\n\n## {0} - {1:yyyy-MM-dd}\n- {2}\n",
                Text(plan.AppVersion, "Unknown version"), date, "Package built from the installer.");
        }

        public static string GetReadme(PackagePlan plan)
        {
            string[] actions = plan.Settings["actions"].Values<string>().ToArray();
            var text = new StringBuilder();
            text.Append("# " + plan.Name + "\n\n");
            text.Append("Installs" + (actions.Contains("Uninstall") ? ", removes" : "") + " and detects "
                + Text(plan.AppName, plan.Name) + (plan.AppVersion.Length > 0 ? " " + plan.AppVersion : "") + ".\n\n");
            text.Append("\u26A0 Built by the packaging tool. Test it on a test PC before you publish it.\n\n");
            text.Append("## Requirements\n- 64-bit Windows with Windows PowerShell 5.1\n");
            text.Append("- Administrator rights or SYSTEM for a real run\n\n");
            text.Append("## How to run\nDry run first (changes nothing, returns 70024):\n");
            text.Append("```powershell\n" + CommandStart + "Install\n```\n");
            text.Append("Real run:\n```powershell\n" + CommandStart + "Install -Execute\n```\n");
            text.Append("Parameters: `Get-Help .\\Invoke-Package.ps1 -Full`\n\n");
            AppendDeployment(text, plan, actions);
            text.Append("## Output and logs\n- Logs: `%SystemDrive%\\Install\\Logs\\" + plan.Name
                + "\\`, one file per run, with any Windows Installer log beside it (`-msi`).\n");
            text.Append("- `-Action Detect` writes no log file.\n\n");
            AppendCodes(text, plan);
            text.Append("## Troubleshooting\n- The last line of the log gives the result, the code and the step that "
                + "failed. No last line means the run was cut off.\n\n");
            text.Append("## Support\nPackaging team\n");
            return text.ToString();
        }

        private static void AppendDeployment(StringBuilder text, PackagePlan plan, string[] actions)
        {
            string uninstall = actions.Contains("Uninstall") ? "`" + CommandStart + "Uninstall -Execute`"
                : "Not allowed";
            text.Append("## Deployment\n| Item | Value |\n|---|---|\n");
            Row(text, "Deploy folder", "Any. BMC default: `%SystemDrive%\\Install\\" + plan.Type + "\\"
                + plan.Name + "\\`");
            Row(text, "Install", "`" + CommandStart + "Install -Execute`");
            Row(text, "Uninstall", uninstall);
            Row(text, "Repair", actions.Contains("Repair") ? "`" + CommandStart + "Repair -Execute`" : "Not allowed");
            bool installsAsUser = plan.Findings.ContainsKey("installs as");
            Row(text, "Runs as", "SYSTEM" + (installsAsUser
                ? ". It starts the installer as the signed-in user, without administrator rights" : ""));
            Row(text, "Reboot", "Never restarts the PC. Returns 1641 or 3010 if the installer asks for a restart");
            Row(text, "Detection", GetDetection(plan));
            if (plan.Findings.TryGetValue("already installed", out Finding skip))
            {
                Row(text, "Already installed", skip.Value + ". Returns 0");
            }
            if (plan.Findings.TryGetValue("when open", out Finding open))
            {
                Row(text, "App is open", open.Value + ". Giving up returns 70027");
            }
            if (plan.Findings.TryGetValue("busy", out Finding busy))
            {
                Row(text, "Somebody is busy", busy.Value + ". Giving up returns 70029");
            }
            Row(text, "Free disk space", plan.Findings["free space"].Value);
            Row(text, "Restart is pending", plan.Findings["pending restart"].Value);
            Row(text, "The app's own updates", plan.Findings["own updates"].Value);
            Row(text, "BMC's schedule", plan.Schedule);
            if (plan.Template != null) { Row(text, "Template", (string)plan.Template["name"]); }
            if (plan.Findings.TryGetValue("secret files", out Finding secrets))
            {
                Row(text, "Removed after each run", "`" + secrets.Value + "`. To install again on the same PC, send "
                    + "the package again");
            }
            foreach (string name in new[] { "install", "install folder", "older versions", "scripts",
                "desktop shortcut", "firewall rules", "copied to", "path", "license" })
            {
                if (!plan.Findings.TryGetValue(name, out Finding finding) || finding.Value.Length == 0) { continue; }
                string title = name == "install" ? "Silent arguments"
                    : char.ToUpperInvariant(name[0]) + name.Substring(1);
                string note = name == "install folder" ? " (used by `-InstallPath`)" : "";
                Row(text, title, "`" + finding.Value + "`" + note);
            }
            text.Append("\n");
        }

        private static string GetDetection(PackagePlan plan)
        {
            JToken own = plan.Settings["detection"] is JArray list ? list.First : plan.Settings["detection"];
            var minimum = (string)own["minimumVersion"];
            return "`" + plan.Findings["detection"].Value + "`"
                + (minimum == null ? ". Does not check the version" : ", version " + minimum + " or later")
                + (plan.Findings.TryGetValue("also needed", out Finding more) ? ". Also needed: `" + more.Value + "`" : "");
        }

        private static void AppendCodes(StringBuilder text, PackagePlan plan)
        {
            text.Append("## Exit codes\n| Code | Meaning | What to do |\n|---|---|---|\n");
            Row(text, "0", "Success. With Detect: the app is there", "Confirm with the detection method");
            Row(text, "1", "Detect only: the app is not there", "None");
            Row(text, "1618", "Another install is running", "Try again later");
            Row(text, "1641, 3010", "Success, restart needed", "Schedule the restart");
            Row(text, "70001", "`Package.json` is damaged", "Send the package again");
            Row(text, "70003", "Wrong or misspelled argument", "Correct the command");
            Row(text, "70005", "No administrator rights", "Run as SYSTEM or administrator");
            Row(text, "70006", "64-bit PowerShell did not start", "Check PowerShell on the PC");
            Row(text, "70007", "This package is already running", "Wait, then try again");
            Row(text, "70010", "A package file is missing or changed", "Send the package again");
            Row(text, "70014", "This package does not allow the action", "Use an action from the table above");
            string[] extra = plan.Settings["steps"].Where(step => (string)step["when"] != "Main")
                .Select(step => (string)step["kind"]).ToArray();
            if (extra.Contains("Firewall"))
            {
                Row(text, "70020", "The firewall rules were not added or removed", "Read the log");
            }
            bool removes = plan.Settings["removeAfterRun"] != null;
            if (removes || extra.Any(kind => kind != "Firewall"))
            {
                Row(text, "70021", removes ? "An extra step failed, or a secret file is still on the PC"
                    : "An extra step failed, such as the shortcut", "Read the log");
            }
            bool installsAsUser = plan.Findings.ContainsKey("installs as");
            if (installsAsUser) { Row(text, "70022", "Nobody is signed in. Nothing was changed", "Try again later"); }
            Row(text, "70023", "Stopped after the time limit", "Read the logs");
            Row(text, "70024", "Dry run, nothing changed", "Add `-Execute` for a real run");
            Row(text, "70025", "Success was reported, but detection disagrees", "Read the logs");
            Row(text, "70026", "More than one app matches, or no silent uninstall is known. Nothing was removed",
                "Read the log");
            if (plan.Findings.ContainsKey("when open"))
            {
                Row(text, "70027", "Somebody has the app open. Nothing was changed", "Try again later");
            }
            if (installsAsUser)
            {
                Row(text, "70028", "The signed-in user may not run the installer. It may need administrator rights",
                    "Read the log");
            }
            if (plan.Findings.ContainsKey("busy"))
            {
                Row(text, "70029", "Somebody is busy, or the battery is low. Nothing was changed", "Try again later");
            }
            if (plan.Settings["checks"]["freeSpaceMB"] != null)
            {
                Row(text, "70030", "The disk is too full. Nothing was changed", "Make room, then try again");
            }
            if ((string)plan.Settings["checks"]["pendingRestart"] == "Stop")
            {
                Row(text, "70031", "Windows waits for a restart. Nothing was changed", "Restart, then try again");
            }
            Row(text, "70099", "Unexpected error", "Send the logs to support");
            text.Append("\nAny other code comes from the installer unchanged.\n\n");
        }

        // A bar inside a value would start a new column.
        private static void Row(StringBuilder text, params string[] cells)
        {
            text.Append("| " + string.Join(" | ", cells.Select(cell => cell.Replace("|", "\\|"))) + " |\n");
        }

        private static string Text(string value, string whenEmpty) => value.Length > 0 ? value : whenEmpty;
    }
}
