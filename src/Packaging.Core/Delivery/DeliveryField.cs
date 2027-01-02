using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>
    /// One thing that can be set for an app in Intune: its name, what it means and what it accepts. BMC rules use a
    /// few of them too, so the packager enters those once.
    /// </summary>
    public sealed class DeliveryField
    {
        private const string YesNo = "yes=Yes|no=No";

        private readonly Func<string, string> check;

        private DeliveryField(string page, string key, string title, string hint, Func<string, string> check = null)
        {
            Page = page;
            Key = key;
            Title = title;
            Hint = hint;
            this.check = check ?? (value => "");
        }

        /// <summary>The page in Intune where it is.</summary>
        public string Page { get; }
        /// <summary>Its name on the command line and in the saved answers.</summary>
        public string Key { get; }
        public string Title { get; }
        public string Hint { get; }
        /// <summary>The only values it takes. Empty when it takes other text.</summary>
        public IReadOnlyList<string> Allowed { get; private set; } = new string[0];
        /// <summary>What to call each of those values on the screen, in the same order.</summary>
        public IReadOnlyList<string> AllowedTitles { get; private set; } = new string[0];
        /// <summary>True when it takes several of those values, with ; between them.</summary>
        public bool IsMany { get; private set; }
        /// <summary>True for a text of more than one line.</summary>
        public bool IsLong { get; private set; }
        /// <summary>
        /// The name, without its extension, of the copy that is kept with the package. Empty when it takes no file.
        /// </summary>
        public string KeptName { get; private set; } = "";
        /// <summary>True when it takes a file.</summary>
        public bool IsFile => KeptName.Length > 0;
        /// <summary>The extensions that the file may have, such as ".png".</summary>
        public IReadOnlyList<string> Extensions { get; private set; } = new string[0];
        /// <summary>True for a question with yes or no as the answer.</summary>
        public bool IsYesNo => Allowed.Count == 2 && Allowed[0] == "yes";
        /// <summary>True when only a package without the wrapper needs it, because the wrapper decides it.</summary>
        public bool IsPlainOnly { get; private set; }
        /// <summary>True for groups with their settings, see IntuneAssignment.</summary>
        public bool IsGroups { get; private set; }
        /// <summary>True when BMC rules use it too.</summary>
        public bool IsForBmc { get; private set; }
        /// <summary>True when Intune has nothing like it.</summary>
        public bool IsForBmcOnly { get; private set; }
        /// <summary>True when one value can be set for all packages, see DeliveryDefaults.</summary>
        public bool IsForOrganization { get; private set; }
        /// <summary>True when only a package with the wrapper has it.</summary>
        public bool IsWrapperOnly { get; private set; }

        public static readonly IReadOnlyList<DeliveryField> All = new[]
        {
            Text("App information", "name", "Name", "As people see it in the Company Portal. Each app needs its own."),
            Long("App information", "description", "Description", "Intune shows simple Markdown."),
            Text("App information", "publisher", "Publisher", ""),
            Text("App information", "developer", "Developer", ""),
            Shared(Text("App information", "owner", "Owner", "For example: HR department")),
            Long("App information", "notes", "Notes", "Only administrators see these."),
            Web("App information", "informationUrl", "Information address"),
            Web("App information", "privacyUrl", "Privacy address"),
            Shared(Choice("App information", "featured", "Featured in the Company Portal", "", YesNo)),
            Shared(Text("App information", "categories", "Categories", "With ; between them. They must exist in "
                + "Intune.")),
            File("App information", "logo", "Logo", "A square picture for the Company Portal. A copy is kept with "
                + "the package.", "Logo", ".png", ".jpg", ".jpeg"),

            Bmc(Plain(Text("Program", "installCommand", "Install command", ""))),
            Bmc(Plain(Text("Program", "uninstallCommand", "Uninstall command", ""))),
            Plain(Choice("Program", "account", "Runs as", "", "system=SYSTEM|user=The signed-in user")),
            Bmc(Wrapped(Text("Program", "extraArguments", "More arguments for the install",
                "For example: -DesktopShortcut"))),
            OnlyBmc(Choice("Program", "closedFolder", "Put it in the folder that users can't open", "For a package "
                + "that holds a secret. Nothing in it can then run as the signed-in user", YesNo)),
            Number("Program", "installMinutes", "Minutes the install may take", 1, 1440),
            Shared(Choice("Program", "allowUninstall", "People may uninstall it in the Company Portal", "", YesNo)),
            Choice("Program", "restart", "Restart", "", "codes=When the package's code asks for it|suppress=Never|"
                + "allow=The installer may restart the PC|force=Always"),
            Bmc(new DeliveryField("Program", "returnCodes", "More return codes", "With ; between them, such as "
                + "17=success;99=retry. Types: " + string.Join(", ", IntuneReturnCodes.Types) + ". Always there: "
                + string.Join(";", IntuneReturnCodes.GetUsual().Select(code => code.Key + "=" + code.Value))
                + ", and the wrapper's own codes. Enter one of those to change it, or empty this to get them back.",
                GetCodeProblem)),

            Many("Requirements", "architectures", "Kinds of Windows", "",
                "x64=64-bit (x64)|x86=32-bit (x86)|arm64=ARM (arm64)"),
            Shared(Choice("Requirements", "minimumWindows", "Oldest Windows", "", string.Join("|",
                WindowsRelease.Names.Select(name => name + "=Windows " + name.Replace('-', ' '))))),
            Number("Requirements", "diskMB", "Free disk space in MB", 0, int.MaxValue),
            Number("Requirements", "memoryMB", "Memory in MB", 0, int.MaxValue),
            Number("Requirements", "processors", "Processors", 0, int.MaxValue),
            Number("Requirements", "processorMHz", "Processor speed in MHz", 0, int.MaxValue),

            new DeliveryField("Extra rules", "requireFile", "Only when this file or folder is there",
                @"For example: %ProgramFiles%\Sample\sample.exe", GetFileProblem),
            new DeliveryField("Extra rules", "requireFileVersion", "And the file has this version or a newer one", "",
                GetVersionProblem),
            new DeliveryField("Extra rules", "requireRegistry", "Only when this registry key is there",
                @"For example: HKEY_LOCAL_MACHINE\SOFTWARE\Sample", GetRegistryProblem),
            Text("Extra rules", "requireRegistryName", "And it has a value with this name", ""),
            Text("Extra rules", "requireRegistryValue", "And that value is this text", ""),
            File("Extra rules", "requireScript", "Only when this script says so", "A PowerShell script that writes one "
                + "value and ends with 0. A copy is kept with the package.", "Requirement", ".ps1"),
            Choice("Extra rules", "requireScriptType", "What the script writes", "", IntuneRequirements.TypeTitles),
            Choice("Extra rules", "requireScriptOperator", "How to compare it", "", IntuneRequirements.OperatorTitles),
            Text("Extra rules", "requireScriptValue", "What to compare it with", ""),
            Choice("Extra rules", "requireScriptAs", "The script runs as", "", "system=SYSTEM|user=The signed-in user"),
            Choice("Extra rules", "requireScript32", "Run the script in 32-bit PowerShell", "", YesNo),

            Plain(new DeliveryField("Detection", "detectFile", "Detect by this file",
                @"For example: %ProgramFiles%\Sample\sample.exe", GetFileProblem)),
            Plain(new DeliveryField("Detection", "detectName", "Or by the app's name in Windows",
                "A regular expression, such as ^Sample App", GetPatternProblem)),
            Plain(new DeliveryField("Detection", "detectVersion", "Oldest version that counts", "", GetVersionProblem)),

            Bmc(new DeliveryField("Dependencies", "dependencies", "Needs these packages first", "Package names with "
                + "; between them. Add =check to let Intune only check for one, without installing it",
                value => GetPackagesProblem(value, "install", "check"))),
            new DeliveryField("Supersedence", "replaces", "Replaces these packages", "Package names with ; between "
                + "them. Add =uninstall to remove the old app first",
                value => GetPackagesProblem(value, "update", "uninstall")),
            Choice("Supersedence", "replacesOlder", "Replaces its own older version", "Each version is its own app in "
                + "Intune. Intune takes at most 10 replaced apps in a row, so delete the oldest ones there",
                "no=No|update=Yes, without removing it first|uninstall=Yes, and remove it first"),
            Shared(Text("Scope tags", "scopeTags", "Scope tags", "With ; between them. They must exist in Intune.")),
            Groups("assignRequired", "Install it for these groups", "With ; between them. Add =exclude to leave a "
                + "group out, or settings such as =only:Laptops,notify:restarts. All users and All devices work too. Start "
                + "with a test group."),
            Groups("assignAvailable", "Offer it in the Company Portal to these groups", ""),
            Groups("assignUninstall", "Remove it for these groups", "")
        };

        public static DeliveryField Find(string key)
        {
            return All.FirstOrDefault(field => field.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                ?? throw new PackageException("There is no setting " + key + ". Choose one of: "
                    + string.Join(", ", All.Select(field => field.Key)));
        }

        /// <summary>True when a package that is used like this has the setting.</summary>
        public bool IsFor(PackageUse use) => use == PackageUse.Wrapper ? !IsPlainOnly : !IsWrapperOnly;

        /// <summary>True when it counts for BMC, or else for Intune.</summary>
        public bool IsForTarget(bool isBmc) => isBmc ? IsForBmc : !IsForBmcOnly;

        /// <summary>Says how to fix a value, or returns an empty text.</summary>
        public string GetProblem(string value)
        {
            if (value.Length == 0) { return ""; }
            if (Allowed.Count > 0 && !IsMany && !Allowed.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                return "Choose one of: " + string.Join(", ", Allowed) + ".";
            }
            return check(value.Trim());
        }

        internal string Clean(string value)
        {
            return Allowed.FirstOrDefault(entry => entry.Equals(value, StringComparison.OrdinalIgnoreCase))
                ?? value.Trim();
        }

        /// <summary>Splits a value such as "a;b=check" into names and what follows the equals sign.</summary>
        internal static IReadOnlyList<KeyValuePair<string, string>> Split(string value)
        {
            return value.Split(';').Select(part => part.Trim()).Where(part => part.Length > 0).Select(part =>
            {
                int equals = part.IndexOf('=');
                return equals < 0 ? new KeyValuePair<string, string>(part, "")
                    : new KeyValuePair<string, string>(part.Substring(0, equals).Trim(),
                        part.Substring(equals + 1).Trim());
            }).ToList();
        }

        private static DeliveryField Text(string page, string key, string title, string hint)
        {
            return new DeliveryField(page, key, title, hint, value => value.IndexOfAny(new[] { '\r', '\n' }) < 0 ? ""
                : "Use one line.");
        }

        private static DeliveryField Long(string page, string key, string title, string hint)
        {
            return new DeliveryField(page, key, title, hint) { IsLong = true };
        }

        private static DeliveryField Web(string page, string key, string title)
        {
            return new DeliveryField(page, key, title, "", value => PackageDetails.IsWebAddress(value) ? ""
                : "Use a full web address, such as https://example.com.");
        }

        /// <param name="page">The page in Intune.</param>
        /// <param name="key">Its name.</param>
        /// <param name="title">What the screen calls it.</param>
        /// <param name="hint">A short explanation.</param>
        /// <param name="allowed">Each value and what the screen calls it, such as "a=First|b=Second".</param>
        private static DeliveryField Choice(string page, string key, string title, string hint, string allowed)
        {
            return new DeliveryField(page, key, title, hint).Allow(allowed);
        }

        private static DeliveryField Many(string page, string key, string title, string hint, string allowed)
        {
            string[] values = allowed.Split('|').Select(entry => entry.Split('=')[0]).ToArray();
            DeliveryField field = new DeliveryField(page, key, title, hint, value => GetListProblem(value, values))
                .Allow(allowed);
            field.IsMany = true;
            return field;
        }

        private static DeliveryField Shared(DeliveryField field)
        {
            field.IsForOrganization = true;
            return field;
        }

        private static DeliveryField File(string page, string key, string title, string hint, string keptName,
            params string[] extensions)
        {
            return new DeliveryField(page, key, title, hint, value => GetFileChoiceProblem(value, keptName, extensions))
            {
                KeptName = keptName, Extensions = extensions
            };
        }

        private static DeliveryField Groups(string key, string title, string hint)
        {
            return new DeliveryField("Assignments", key, title, hint, value => IntuneAssignment.GetProblem(key, value))
            {
                IsGroups = true
            };
        }

        private DeliveryField Allow(string allowed)
        {
            string[][] entries = allowed.Split('|').Select(entry => entry.Split('=')).ToArray();
            Allowed = entries.Select(entry => entry[0]).ToArray();
            AllowedTitles = entries.Select(entry => entry[1]).ToArray();
            return this;
        }

        private static DeliveryField Number(string page, string key, string title, int least, int most)
        {
            return new DeliveryField(page, key, title, "", value =>
                int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                    && number >= least && number <= most ? ""
                : "Use a whole number from " + least + (most == int.MaxValue ? "." : " to " + most + "."));
        }

        private static DeliveryField Plain(DeliveryField field)
        {
            field.IsPlainOnly = true;
            return field;
        }

        private static DeliveryField Bmc(DeliveryField field)
        {
            field.IsForBmc = true;
            return field;
        }

        private static DeliveryField OnlyBmc(DeliveryField field)
        {
            field.IsForBmcOnly = true;
            return Bmc(field);
        }

        private static DeliveryField Wrapped(DeliveryField field)
        {
            field.IsWrapperOnly = true;
            return field;
        }

        private static string GetListProblem(string value, params string[] allowed)
        {
            KeyValuePair<string, string>[] wrong = Split(value).Where(entry => entry.Value.Length > 0
                || !allowed.Contains(entry.Key, StringComparer.OrdinalIgnoreCase)).ToArray();
            return wrong.Length == 0 && Split(value).Count > 0 ? "" : "Use only " + string.Join(", ", allowed) + ".";
        }

        private static string GetCodeProblem(string value)
        {
            bool isFine = Split(value).All(entry => int.TryParse(entry.Key, NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out _) && IntuneReturnCodes.Types.Contains(entry.Value));
            return isFine ? "" : "Use a number and a type, such as 17=success. Types: "
                + string.Join(", ", IntuneReturnCodes.Types) + ".";
        }

        private static string GetPackagesProblem(string value, params string[] ways)
        {
            KeyValuePair<string, string> wrong = Split(value).FirstOrDefault(entry => !PackageName.IsValid(entry.Key)
                || (entry.Value.Length > 0 && !ways.Contains(entry.Value)));
            return wrong.Key == null ? "" : wrong.Key + " must be the name of a package, with nothing or ="
                + string.Join(" or =", ways) + " behind it.";
        }

        /// <summary>Whether the file is there is checked when the answers are saved.</summary>
        private static string GetFileChoiceProblem(string value, string keptName, string[] extensions)
        {
            bool isKept = extensions.Any(extension => value.Equals(keptName + extension,
                StringComparison.OrdinalIgnoreCase));
            bool isPath = Regex.IsMatch(value, @"^([A-Za-z]:\\|\\\\)[^""<>|*?]+$")
                && extensions.Any(extension => value.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
            return isKept || isPath ? "" : "Use the full path of a file that ends with "
                + string.Join(" or ", extensions) + ".";
        }

        private static string GetRegistryProblem(string value)
        {
            // Intune wants the long name and looks as SYSTEM, so the user's own part of the registry is no use.
            return Regex.IsMatch(value, @"^HKEY_LOCAL_MACHINE(\\[^\\]+)+$") ? ""
                : @"Use the full name of a key, such as HKEY_LOCAL_MACHINE\SOFTWARE\Sample.";
        }

        private static string GetFileProblem(string value)
        {
            // Intune takes the folder and the name apart, and accepts neither a comma nor a quote.
            return Regex.IsMatch(value, @"^(%[^%\\]+%|[A-Za-z]:)\\([^\\/:*?""<>|,]+\\)*[^\\/:*?""<>|,]+$") ? ""
                : @"Use the full path of a file, such as %ProgramFiles%\Sample\sample.exe.";
        }

        private static string GetPatternProblem(string value)
        {
            try
            {
                bool matchesAll = new[] { "", "zq no such app 0 zq" }.Any(name => NamePattern.Finds(value, name));
                return matchesAll ? "This would match every app. Enter more of the name." : "";
            }
            catch (Exception error) when (error is ArgumentException || error is RegexMatchTimeoutException)
            {
                return "This is not a regular expression that can be used.";
            }
        }

        private static string GetVersionProblem(string value)
        {
            return Regex.IsMatch(value, @"^\d{1,9}(\.\d{1,9}){1,3}$") ? ""
                : "Use two to four numbers with dots between them, such as 8.7.1.";
        }
    }
}
