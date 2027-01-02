using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>
    /// The rules that a PC has to meet before Intune installs the app, besides the ones about Windows and hardware.
    /// The wizard takes one rule of each kind.
    /// </summary>
    internal static class IntuneRequirements
    {
        /// <summary>Our names for what a script writes. The names that Microsoft uses are in graphTypes.</summary>
        public const string TypeTitles = "text=Text|number=A whole number|decimal=A number with decimals|"
            + "version=A version|yesno=True or False";
        public const string OperatorTitles = "equal=It is the same|notEqual=It is something else|"
            + "greaterThan=It is higher|greaterThanOrEqual=It is the same or higher|lessThan=It is lower|"
            + "lessThanOrEqual=It is the same or lower";

        private static readonly Dictionary<string, string> graphTypes = new Dictionary<string, string>
        {
            ["text"] = "string", ["number"] = "integer", ["decimal"] = "float", ["version"] = "version",
            ["yesno"] = "boolean"
        };

        /// <param name="name">The package's name. Intune wants a name for the script.</param>
        /// <param name="answers">What was entered.</param>
        public static JArray Create(string name, DeliveryAnswers answers)
        {
            JObject[] rules = { CreateFile(answers), CreateRegistry(answers), CreateScript(name, answers) };
            return new JArray(rules.Where(rule => rule != null));
        }

        private static JObject CreateFile(DeliveryAnswers answers)
        {
            string file = answers["requireFile"];
            string version = answers["requireFileVersion"];
            if (file.Length == 0)
            {
                Refuse("requireFileVersion", version, "requireFile");
                return null;
            }
            int last = file.LastIndexOf('\\');
            var rule = new JObject
            {
                ["type"] = "file", ["path"] = file.Substring(0, last), ["fileOrFolderName"] = file.Substring(last + 1),
                ["check32BitOn64System"] = false
            };
            return version.Length == 0 ? Compare(rule, "exists", "notConfigured", "")
                : Compare(rule, "version", "greaterThanOrEqual", version);
        }

        private static JObject CreateRegistry(DeliveryAnswers answers)
        {
            string key = answers["requireRegistry"];
            string name = answers["requireRegistryName"];
            string value = answers["requireRegistryValue"];
            if (key.Length == 0) { Refuse("requireRegistryName", name, "requireRegistry"); }
            if (name.Length == 0) { Refuse("requireRegistryValue", value, "requireRegistryName"); }
            if (key.Length == 0) { return null; }
            var rule = new JObject
            {
                ["type"] = "registry", ["keyPath"] = key, ["valueName"] = name, ["check32BitOn64System"] = false
            };
            return value.Length == 0 ? Compare(rule, "exists", "notConfigured", "")
                : Compare(rule, "string", "equal", value);
        }

        private static JObject CreateScript(string name, DeliveryAnswers answers)
        {
            string value = answers["requireScriptValue"];
            if (answers["requireScript"].Length == 0)
            {
                Refuse("requireScriptValue", value, "requireScript");
                return null;
            }
            string type = answers["requireScriptType"];
            string operation = answers["requireScriptOperator"];
            string problem = GetValueProblem(type, value);
            if (problem.Length > 0) { throw new PackageException(Describe("requireScriptValue") + ": " + problem); }
            if ((type == "text" || type == "yesno") && operation != "equal" && operation != "notEqual")
            {
                throw new PackageException(Describe("requireScriptOperator") + ": text, True and False can "
                    + "only be the same or something else.");
            }
            var rule = new JObject
            {
                ["type"] = "script", ["displayName"] = "Requirement of " + name, ["file"] = answers["requireScript"],
                ["runAs32Bit"] = answers.IsYes("requireScript32"), ["runAsAccount"] = answers["requireScriptAs"],
                ["enforceSignatureCheck"] = false
            };
            return Compare(rule, graphTypes[type], operation, value);
        }

        private static JObject Compare(JObject rule, string operationType, string operation, string value)
        {
            rule["operationType"] = operationType;
            rule["operator"] = operation;
            rule["comparisonValue"] = value;
            return rule;
        }

        /// <summary>An entry that does nothing without another one is a mistake.</summary>
        private static void Refuse(string key, string value, string needed)
        {
            if (value.Length == 0) { return; }
            throw new PackageException(Describe(key) + " also needs " + Describe(needed) + ".");
        }

        /// <summary>The wizard shows the title, and the command line uses the key.</summary>
        private static string Describe(string key) => "\"" + DeliveryField.Find(key).Title + "\" (" + key + ")";

        private static string GetValueProblem(string type, string value)
        {
            if (value.Length == 0) { return "Enter what the script has to write."; }
            switch (type)
            {
                case "number":
                    return long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)
                        ? "" : "Use a whole number.";
                case "decimal":
                    return double.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out _) ? "" : "Use a number with a dot, such as 1.5.";
                case "version":
                    return Regex.IsMatch(value, @"^\d{1,9}(\.\d{1,9}){1,3}$") ? "" : "Use a version, such as 8.7.1.";
                case "yesno": return bool.TryParse(value, out _) ? "" : "Use True or False.";
                default: return "";
            }
        }
    }
}
