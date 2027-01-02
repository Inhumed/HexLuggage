using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>
    /// Turns the package's own detection into Intune's. The simple rules become Intune's rules, so an administrator can
    /// read them there. For the others, Intune gets a script with the same code that the wrapper runs.
    /// </summary>
    internal sealed class IntuneDetection
    {
        public const string ScriptName = "Detect.ps1";

        private IntuneDetection(JArray rules, string script)
        {
            Rules = rules;
            Script = script;
        }

        /// <summary>The rules, with the names that Microsoft Graph uses.</summary>
        public JArray Rules { get; }
        /// <summary>The script that the only rule names. Empty when there is none.</summary>
        public string Script { get; }

        /// <param name="rules">One rule or a list, as in Package.json.</param>
        /// <param name="runsMsi">True when it runs an MSI, so Windows Installer knows the product code.</param>
        /// <param name="module">The text of Packaging.Detection.psm1.</param>
        /// <param name="process">The text of Packaging.Process.psm1, which finds the signed-in user.</param>
        /// <param name="onlyUser">The app belongs to the signed-in user, and not to the whole PC.</param>
        public static IntuneDetection Create(JToken rules, bool runsMsi, string module, string process = "",
            bool onlyUser = false)
        {
            JObject[] own = (rules is JArray list ? list : new JArray(rules)).Cast<JObject>().ToArray();
            if (own.Any(rule => rule["script"] != null))
            {
                throw new PackageException("This package detects the app with a script of its own. The wizard can't "
                    + "give that to Intune yet.");
            }
            // Intune's own rules look as SYSTEM, which has other folders and another registry than the user.
            bool needsUser = onlyUser || own.Any(IsForUser);
            JObject[] ready = own.Select(rule => ToIntune(rule, runsMsi)).ToArray();
            // Intune takes rules or a script, but not both. And it takes only one MSI rule.
            bool isSimple = !needsUser && ready.All(rule => rule != null)
                && ready.Count(rule => (string)rule["type"] == "msi") < 2;
            if (isSimple) { return new IntuneDetection(new JArray(ready.Cast<object>().ToArray()), ""); }
            var scriptRule = new JObject
            {
                ["type"] = "script", ["file"] = ScriptName, ["runAs32Bit"] = false, ["enforceSignatureCheck"] = false
            };
            return new IntuneDetection(new JArray(scriptRule), WriteScript(own, module,
                needsUser ? FindUserFunction(process) : "", onlyUser));
        }

        /// <summary>The rule for a package without the wrapper, in the form of Package.json.</summary>
        public static JObject ReadEntered(DeliveryAnswers answers)
        {
            string file = answers["detectFile"];
            string name = answers["detectName"];
            if ((file.Length == 0) == (name.Length == 0))
            {
                throw new PackageException("Without the wrapper, Intune needs to know how to find the app. Enter "
                    + "detectFile or detectName, and not both.");
            }
            var rule = new JObject { [file.Length > 0 ? "file" : "namePattern"] = file.Length > 0 ? file : name };
            if (answers["detectVersion"].Length > 0) { rule["minimumVersion"] = answers["detectVersion"]; }
            return rule;
        }

        private static bool IsForUser(JObject rule)
        {
            return ((string)rule["registryKey"] ?? "").StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase)
                || Regex.IsMatch((string)rule["file"] ?? "", "%(LOCALAPPDATA|APPDATA|USERPROFILE)%",
                    RegexOptions.IgnoreCase);
        }

        /// <summary>Null when Intune has no rule that does the same.</summary>
        private static JObject ToIntune(JObject rule, bool runsMsi)
        {
            string minimum = (string)rule["minimumVersion"] ?? "";
            if (rule["file"] != null)
            {
                string path = ((string)rule["file"]).TrimEnd('\\');
                int last = path.LastIndexOf('\\');
                // Intune refuses these in a path.
                if (last < 1 || path.IndexOfAny(new[] { ',', '"' }) >= 0) { return null; }
                var file = new JObject
                {
                    ["type"] = "file", ["path"] = path.Substring(0, last),
                    ["fileOrFolderName"] = path.Substring(last + 1), ["check32BitOn64System"] = false
                };
                return Compare(file, minimum.Length > 0 ? "version" : "exists", minimum);
            }
            // Windows Installer doesn't know the code of a WiX bundle.
            if (rule["productCode"] != null && runsMsi)
            {
                return new JObject
                {
                    ["type"] = "msi", ["productCode"] = rule["productCode"],
                    ["productVersionOperator"] = minimum.Length > 0 ? "greaterThanOrEqual" : "notConfigured",
                    ["productVersion"] = minimum
                };
            }
            // A value to compare can be text or a number, and only our own code treats both the same.
            if (rule["registryKey"] == null || rule["equals"] != null) { return null; }
            var registry = new JObject
            {
                ["type"] = "registry",
                ["keyPath"] = Regex.Replace((string)rule["registryKey"], @"^HKLM\\", @"HKEY_LOCAL_MACHINE\",
                    RegexOptions.IgnoreCase),
                ["valueName"] = (string)rule["valueName"] ?? "", ["check32BitOn64System"] = false
            };
            return Compare(registry, minimum.Length > 0 ? "version" : "exists", minimum);
        }

        private static JObject Compare(JObject rule, string operation, string minimum)
        {
            rule["operationType"] = operation;
            rule["operator"] = minimum.Length > 0 ? "greaterThanOrEqual" : "notConfigured";
            rule["comparisonValue"] = minimum;
            return rule;
        }

        /// <summary>The function that finds the signed-in user, so the script does the same as the package.</summary>
        private static string FindUserFunction(string process)
        {
            Match match = Regex.Match(process, @"^function Get-SignedInUser \{.*?^\}", RegexOptions.Multiline
                | RegexOptions.Singleline);
            if (match.Success) { return match.Value; }
            throw new PackageException("This package has no code to find the signed-in user for Intune. Build it "
                + "again.");
        }

        private static string WriteScript(IEnumerable<JObject> rules, string module, string findUser, bool onlyUser)
        {
            if (onlyUser && !module.Contains("$OnlyUser"))
            {
                throw new PackageException("This package was built before the tool could find an app of one user for "
                    + "Intune. Build it again.");
            }
            // The other module only starts scripts, which no rule here does. The last command only works in a module.
            string code = Regex.Replace(module, @"(?m)^Import-Module .*\r?\n", "");
            int end = code.IndexOf("Export-ModuleMember", StringComparison.Ordinal);
            if (end >= 0) { code = code.Substring(0, end); }
            string json = JsonConvert.SerializeObject(rules);
            string user = findUser.Length == 0 ? "" : "$user = Get-SignedInUser\n"
                + "# Without the user nobody can tell. Intune then starts the package, which says to try again later.\n"
                + "if ($null -eq $user) { exit 1 }\n";
            string search = findUser.Length == 0 ? "" : " -UserSid $user.Sid" + (onlyUser ? " -OnlyUser" : "");
            string script = code.TrimEnd() + "\n\n" + (findUser.Length == 0 ? "" : findUser + "\n\n")
                + "# Made from the package's own detection. Intune finds the app when this writes something and "
                + "ends with 0.\n"
                + "$ErrorActionPreference = 'Stop'\n"
                + "$rules = @'\n" + json + "\n'@ | ConvertFrom-Json\n"
                + user
                + "$state = Get-AppState -Rule $rules -ScriptFolder $PSScriptRoot" + search + "\n"
                + "if (-not $state.Present) { exit 1 }\n"
                + "Write-Output \"Found $($state.Detail) $($state.Version)\"\n"
                + "exit 0\n";
            // Microsoft recommends this mark at the start of the file. Windows line endings are for people who open it.
            return "\uFEFF" + Regex.Replace(script, "\r?\n", "\r\n");
        }
    }
}
