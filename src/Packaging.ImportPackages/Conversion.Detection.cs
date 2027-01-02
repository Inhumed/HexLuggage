using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Packaging.Packages;

namespace Packaging.ImportPackages
{
    /// <summary>How Windows shows that the app is there. All rules have to fit, in the older tool and here.</summary>
    internal sealed partial class Conversion
    {
        private const string FileRules = "intune.detectionFileRules";
        private const string RegistryRules = "intune.detectionRegistryRules";
        private static readonly string[] OldFileNames = { "detectionFilePath", "detectionFileName",
            "detectionFileVersion" };
        private static readonly string[] OldRegistryNames = { "detectionRegistryKey", "detectionRegistryValueName",
            "detectionRegistryValue" };

        /// <summary>One rule as a line for DetectionRule, or the reason why there is none.</summary>
        private sealed class Rule
        {
            public string Text { get; set; } = "";
            public string Version { get; set; } = "";
            public string Problem { get; set; } = "";
            public string Look { get; set; } = "";
            public string Path { get; set; } = "";
            public bool IsFile { get; set; }
            public string Shown { get; set; } = "";
            public string Line => Text + (Version.Length > 0 ? " >= " + Version : "");
        }

        private void ConvertDetection()
        {
            List<Rule> rules = old.Parts(FileRules).Select(ReadFileRule)
                .Concat(old.Parts(RegistryRules).Select(ReadRegistryRule)).ToList();
            bool isOld = rules.Count == 0;
            if (isOld) { rules.AddRange(ReadOldRules()); }
            else
            {
                foreach (string name in OldFileNames.Concat(OldRegistryNames))
                {
                    Add(Fate.NotNeeded, "Detection, earlier form", old.Text("intune." + name),
                        "The newer rules replaced it.", "intune." + name);
                }
            }
            // The one with a version says most about the app itself.
            Rule main = rules.Where(rule => rule.IsFile && GetProblem(rule).Length == 0)
                .OrderByDescending(rule => rule.Version.Length > 0).FirstOrDefault();
            var also = new List<string>();
            foreach (Rule rule in rules)
            {
                string look = isOld ? "It was written in an earlier form, so check it." : rule.Look;
                if (rule.Version.Length > 0)
                {
                    look = JoinNotes(look, "PCs with this version or a newer one count as installed. Raise it on the "
                        + "page \"" + MethodPage + "\" if only the new version may count.");
                }
                Take("Detection", rule.Shown, rule.Path, () =>
                {
                    if (rule != main) { also.Add(rule.Line); }
                    else
                    {
                        options.DetectFile = rule.Text;
                        options.MinimumVersion = rule.Version;
                    }
                }, target.IsPlain ? "Enter it with the values for Intune, after the first publish." : GetProblem(rule),
                    look);
            }
            options.AlsoDetect = also;
            string kind = old.Text("intune.detectionType");
            if (kind.Length > 0 && kind != "Auto")
            {
                Add(Fate.NotNeeded, "Kind of detection", kind, "The rules themselves count.", "intune.detectionType");
            }
            Leave("Script that detects the app", "intune.detectionScriptPath", "Here the package detects the app with "
                + "rules, for Intune and BMC alike. Look at what the script checks, and enter that on the page \""
                + MethodPage + "\".");
            Leave("Oldest version for that script", "intune.detectionScriptMinimumVersion", "It belongs to the "
                + "script.");
        }

        private string GetProblem(Rule rule)
        {
            return rule.Problem.Length > 0 ? rule.Problem
                : DetectionRule.GetProblem(new[] { rule.Line }, options.InstallAsUser);
        }

        private Rule ReadFileRule(OldPart part)
        {
            string folder = part.Text("path").TrimEnd('\\');
            string file = part.Text("fileOrFolderName");
            string path = folder + "\\" + file;
            string type = part.Text("operationType");
            string compared = part.Text("comparisonValue");
            string sign = part.Text("operator");
            bool is32Bit = part.IsOn("check32BitOn64System");
            string place = is32Bit ? To32Bit(path) : path;
            var rule = new Rule
            {
                IsFile = true, Text = place, Look = is32Bit && place == path ? Only32Bit : "",
                    Path = old.Shorten(part.Path), Shown = Show(place, type, sign, compared)
            };
            if (type == "version" && sign == "greaterThanOrEqual") { rule.Version = compared; }
            else if (type != "exists") { rule.Problem = OnlyThese; }
            return rule;
        }

        private const string Only32Bit = "It was looked for as a 32-bit program does. Here the same place counts for "
            + "both.";

        private const string OnlyThese = "Here a rule can only say that something is there, or that it has this "
            + "version or a newer one. Enter a rule like that on the page \"" + MethodPage + "\".";

        private Rule ReadRegistryRule(OldPart part)
        {
            string key = part.Text("keyPath").TrimEnd('\\');
            string name = part.Text("valueName");
            string type = part.Text("operationType");
            string sign = part.Text("operator");
            string compared = part.Text("comparisonValue");
            bool is32Bit = part.IsOn("check32BitOn64System");
            string found = is32Bit ? To32BitKey(key) : key;
            string place = name.Length == 0 ? found : found + " | " + name;
            var rule = new Rule
            {
                Text = place, Path = old.Shorten(part.Path), Shown = Show(place, type, sign, compared),
                Look = is32Bit && found == key ? Only32Bit : ""
            };
            if (type == "version" && sign == "greaterThanOrEqual") { rule.Version = compared; }
            else if (type == "string" && sign == "equal") { rule.Text += " = " + compared; }
            else if (type != "exists") { rule.Problem = OnlyThese; }
            return rule;
        }

        private static string Show(string place, string type, string sign, string compared)
        {
            bool isPlain = type == "exists" && (sign.Length == 0 || sign == "notConfigured") && compared.Length == 0;
            return place + (isPlain ? "" : " (" + string.Join(" ", type, sign, compared).Trim() + ")");
        }

        /// <summary>The single file and the single key that the older tool had before its lists of rules.</summary>
        private IEnumerable<Rule> ReadOldRules()
        {
            string[] file = OldFileNames.Select(name => old.Text("intune." + name)).ToArray();
            string[] key = OldRegistryNames.Select(name => old.Text("intune." + name)).ToArray();
            if (file.Any(text => text.Length > 0))
            {
                string path = file[0].TrimEnd('\\') + "\\" + file[1];
                yield return new Rule
                {
                    IsFile = true, Text = path, Version = file[2], Path = "intune." + OldFileNames[0],
                    Shown = path + (file[2].Length > 0 ? " >= " + file[2] : ""),
                    Problem = file[0].Length == 0 || file[1].Length == 0 ? "The folder or the name is missing." : ""
                };
            }
            if (key.Any(text => text.Length > 0))
            {
                string place = key[0] + (key[1].Length > 0 ? " | " + key[1] : "") + (key[2].Length > 0 ? " = " + key[2]
                    : "");
                yield return new Rule
                {
                    Text = place, Path = "intune." + OldRegistryNames[0], Shown = place,
                    Problem = key[0].Length == 0 ? "The key is missing." : ""
                };
            }
        }

        /// <summary>Where a 32-bit program finds this file. Packages look as a 64-bit program.</summary>
        internal static string To32Bit(string path)
        {
            path = Regex.Replace(path, "^%ProgramFiles%", "%ProgramFiles(x86)%", RegexOptions.IgnoreCase);
            path = Regex.Replace(path, "^%CommonProgramFiles%", "%CommonProgramFiles(x86)%", RegexOptions.IgnoreCase);
            return Regex.Replace(path, @"^(%(?:windir|SystemRoot)%|[a-z]:\\Windows)\\System32(?=\\)", @"$1\SysWOW64",
                RegexOptions.IgnoreCase);
        }

        internal static string To32BitKey(string key)
        {
            return Regex.Replace(key, @"^(HKLM|HKEY_LOCAL_MACHINE)\\SOFTWARE(?=\\)(?!\\WOW6432Node)",
                @"$1\SOFTWARE\WOW6432Node", RegexOptions.IgnoreCase);
        }
    }
}
