using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;
using Packaging.Plugins;

namespace Packaging.Preparer
{
    /// <summary>One step of a rule. Which entries it has depends on what it does.</summary>
    internal sealed class RuleStep
    {
        public const string Unpack = "unpack";
        public const string Download = "download";
        public const string Copy = "copy";
        private const string FolderWord = "{folder}";
        public const string TakeFolder = "takeFolder";
        public const string AddFile = "addFile";
        public const string SetIni = "setIni";
        public const string WriteFile = "writeFile";
        public const string SetXml = "setXml";
        public const string Check = "check";

        private RuleStep() { }

        public string Do { get; private set; }
        /// <summary>The key of a file that is asked for. The step is left out when nobody gave that file.</summary>
        public string When { get; private set; } = "";
        public string Key { get; private set; } = "";
        public string Title { get; private set; } = "";
        public string Hint { get; private set; } = "";
        public bool IsRequired { get; private set; }
        public IReadOnlyList<string> Files { get; private set; } = new string[0];
        public IReadOnlyList<string> Signers { get; private set; } = new string[0];
        /// <summary>The name that the added file gets. Empty to keep its own.</summary>
        public string SaveAs { get; private set; } = "";
        /// <summary>The text of a new file.</summary>
        public IReadOnlyList<string> Lines { get; private set; } = new string[0];
        /// <summary>What makes room for the added file.</summary>
        public IReadOnlyList<string> Replaces { get; private set; } = new string[0];
        /// <summary>The file that this step is about.</summary>
        public string File { get; private set; } = "";
        public string Section { get; private set; } = "";
        public string Name { get; private set; } = "";
        public string Value { get; private set; } = "";
        public string Product { get; private set; } = "";
        public string Maker { get; private set; } = "";
        /// <summary>What the maker's program is started with, inside Windows Sandbox.</summary>
        public string Arguments { get; private set; } = "";
        public int Minutes { get; private set; }
        /// <summary>
        /// For a check, the program that starts the install. Empty for a product with an MSI. For a download, the
        /// program in the folder that is started. Empty for the file that was chosen.
        /// </summary>
        public string Program { get; private set; } = "";
        /// <summary>The JSON file that holds the version, when the program has one of its own.</summary>
        public string VersionFile { get; private set; } = "";
        /// <summary>Where the version is in that file, such as info.version.</summary>
        public string VersionEntry { get; private set; } = "";
        /// <summary>The folder in which the maker names one folder after the version.</summary>
        public string VersionFolder { get; private set; } = "";

        /// <summary>The package in Store format that holds the version.</summary>
        public string StorePackage { get; private set; } = "";
        /// <summary>The name that the app must have in that package.</summary>
        public string StoreApp { get; private set; } = "";

        internal static RuleStep Read(JObject data, string place)
        {
            string what = (data["do"] as JValue)?.Value as string ?? "";
            string here = place + ", step " + what;
            switch (what)
            {
                case Unpack:
                case Copy:
                    PluginJson.Read(data, here, "do");
                    return new RuleStep { Do = what };
                case Download: return ReadDownload(data, here);
                case TakeFolder:
                    PluginJson folder = PluginJson.Read(data, here, "do", "with");
                    return new RuleStep { Do = what, File = ReadFileName(folder, "with", here) };
                case AddFile: return ReadAddFile(data, here);
                case SetIni:
                    PluginJson ini = PluginJson.Read(data, here, "do", "when", "file", "section", "name", "value");
                    return new RuleStep
                    {
                        Do = what, When = ini.GetText("when", 40), File = ReadFileName(ini, "file", here),
                        Section = ReadIniWord(ini, "section", here), Name = ReadIniWord(ini, "name", here),
                        Value = ReadIniWord(ini, "value", here)
                    };
                case WriteFile:
                    PluginJson text = PluginJson.Read(data, here, "do", "file", "lines");
                    return new RuleStep
                    {
                        Do = what, File = ReadFileName(text, "file", here), Lines = text.GetTexts("lines", 500)
                    };
                case SetXml:
                    PluginJson xml = PluginJson.Read(data, here, "do", "when", "file", "section", "name", "value");
                    return new RuleStep
                    {
                        Do = what, When = xml.GetText("when", 40), File = ReadFileName(xml, "file", here),
                        Section = ReadXmlName(xml, "section", here), Name = ReadXmlName(xml, "name", here),
                        Value = xml.GetText("value", 200)
                    };
                case Check: return ReadCheck(data, here);
                default:
                    throw PluginJson.Refuse(place + " has a step that this plugin doesn't know: " + what);
            }
        }

        private static RuleStep ReadDownload(JObject data, string place)
        {
            const int longest = 600;
            PluginJson json = PluginJson.Read(data, place, "do", "program", "arguments", "minutes");
            var step = new RuleStep { Do = Download, Arguments = json.GetText("arguments", 500, true) };
            if (json["program"] != null) { step.Program = ReadFileName(json, "program", place); }
            // A program in the folder is started in that folder, and can put its files there by itself.
            if (step.Program.Length == 0 && !step.Arguments.Contains(FolderWord))
            {
                throw PluginJson.Refuse(place + ": the arguments need " + FolderWord + ", where the files go");
            }
            JToken minutes = json["minutes"];
            step.Minutes = minutes?.Type == JTokenType.Integer ? (int)minutes : 0;
            return step.Minutes > 0 && step.Minutes <= longest ? step
                : throw PluginJson.Refuse(place + ": minutes must be a number from 1 to " + longest);
        }

        private static RuleStep ReadCheck(JObject data, string place)
        {
            PluginJson json = PluginJson.Read(data, place, "do", "files", "product", "maker", "program",
                "versionFile", "versionEntry", "versionFolder", "storePackage", "storeApp");
            var step = new RuleStep
            {
                Do = Check, Files = json.GetTexts("files", 200), Product = json.GetText("product", 200, true),
                Maker = json.GetText("maker", 200, true), VersionEntry = json.GetText("versionEntry", 200)
            };
            if (json["program"] != null) { step.Program = ReadFileName(json, "program", place); }
            if (json["versionFile"] != null) { step.VersionFile = ReadFileName(json, "versionFile", place); }
            if (step.VersionFile.Length > 0 != step.VersionEntry.Length > 0)
            {
                throw PluginJson.Refuse(place + " needs both versionFile and versionEntry, or none of them");
            }
            step.VersionFolder = json.GetText("versionFolder", 200);
            if (step.VersionFolder.Split('\\', '/').Any(part => part.Trim('.', ' ').Length == 0)
                && step.VersionFolder.Length > 0 || step.VersionFolder.Contains(":"))
            {
                throw PluginJson.Refuse(place + ": versionFolder must be a folder in the one that is prepared");
            }
            if (json["storePackage"] != null) { step.StorePackage = ReadFileName(json, "storePackage", place); }
            step.StoreApp = json.GetText("storeApp", 100);
            if (step.StorePackage.Length > 0 != step.StoreApp.Length > 0)
            {
                throw PluginJson.Refuse(place + " needs both storePackage and storeApp, or none of them");
            }
            int sources = new[] { step.VersionFile, step.VersionFolder, step.StorePackage }
                .Count(source => source.Length > 0);
            if (sources > 1)
            {
                throw PluginJson.Refuse(place + " can only have one of versionFile, versionFolder and storePackage");
            }
            // An MSI names its own version, so another one would only hide a mistake.
            return sources == 0 || step.Program.Length > 0 ? step
                : throw PluginJson.Refuse(place + " can only take a version from another file together with a program");
        }

        private static RuleStep ReadAddFile(JObject data, string place)
        {
            PluginJson json = PluginJson.Read(data, place, "do", "key", "title", "hint", "required", "files", "signers",
                "replaces", "saveAs");
            var step = new RuleStep
            {
                Do = AddFile, Key = json.GetText("key", 40, true), Title = json.GetText("title", 100, true),
                Hint = json.GetText("hint", 500), IsRequired = json.GetFlag("required"),
                Files = json.GetTexts("files", 200), Signers = json.GetTexts("signers", 200),
                Replaces = json.GetTexts("replaces", 200)
            };
            if (!PluginField.IsKey(step.Key))
            {
                throw PluginJson.Refuse(place + ": the key must start with a small letter and may only have letters "
                    + "and digits");
            }
            if (step.Files.Count == 0) { throw PluginJson.Refuse(place + " needs files"); }
            if (json["saveAs"] != null) { step.SaveAs = ReadFileName(json, "saveAs", place); }
            // Windows can't check a signature in settings, and they don't run.
            bool areSettings = step.Files.All(file => file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
            if (step.Signers.Count == 0 && !areSettings) { throw PluginJson.Refuse(place + " needs signers"); }
            return step;
        }

        /// <summary>Only a name, because a rule must never reach a file outside the folder it prepares.</summary>
        private static string ReadFileName(PluginJson json, string entry, string place)
        {
            string name = json.GetText(entry, 200, true);
            return name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.Trim('.', ' ').Length > 0 ? name
                : throw PluginJson.Refuse(place + ": " + entry + " must be the name of a file, without a folder");
        }

        // A line break would add lines that nobody sees in the rule.
        private static string ReadIniWord(PluginJson json, string entry, string place)
        {
            string text = json.GetText(entry, 200, true);
            return text.IndexOfAny(new[] { '\r', '\n', ']' }) < 0 ? text
                : throw PluginJson.Refuse(place + ": " + entry + " has a character that can't be used");
        }

        private static string ReadXmlName(PluginJson json, string entry, string place)
        {
            string name = json.GetText(entry, 100, true);
            try { return XmlConvert.VerifyNCName(name); }
            catch (XmlException)
            {
                throw PluginJson.Refuse(place + ": " + entry + " has a character that can't be used");
            }
        }

        /// <summary>For the page that shows what will be done.</summary>
        public string Describe(bool isFolder)
        {
            switch (Do)
            {
                case Unpack:
                    return isFolder ? "Copy the folder. The original stays as it is."
                        : "Unpack the download. It is not run.";
                case Copy:
                    return isFolder ? "Copy the folder. The original stays as it is."
                        : "Copy the download. It is not run.";
                case Download when Program.Length > 0:
                    return isFolder ? "Download nothing, because the folder should have everything already."
                        : "Start " + Program + " in Windows Sandbox, with internet, so that it downloads the rest. It "
                            + "never runs on this PC. Its arguments: " + Arguments;
                case WriteFile:
                    return "If there is no " + File + " yet, write one: "
                        + string.Join(" ", Lines.Select(line => line.Trim()));
                case SetXml:
                    return "In " + File + ", " + (Value.Length == 0 ? "remove " + Name + " from " + Section
                        : "set " + Name + " of " + Section + " to " + Value)
                        + (When.Length == 0 ? "." : ", if you chose that file.");
                case Download:
                    return isFolder ? "Copy the folder. The original stays as it is."
                        : "Start this program in Windows Sandbox, with internet, so that it downloads its files. It "
                            + "never runs on this PC. Its arguments: " + Arguments;
                case TakeFolder:
                    return isFolder ? "Go on with this folder, which holds " + File + "."
                        : "Take the folder that holds " + File + ".";
                case AddFile:
                    return (IsRequired ? "Add this file: " : "Add this file, if you choose one: ") + Title + "."
                        + (Replaces.Count == 0 ? "" : " It replaces " + string.Join(", ", Replaces) + ".");
                case SetIni:
                    return "In " + File + ", set " + Name + " to " + Value + (When.Length == 0 ? "."
                        : ", if there is one.");
                default:
                    return (Files.Count == 0 ? "" : "Check that these are there: " + string.Join(", ", Files) + ". ")
                        + "Check the product (" + Product + ")" + (Program.Length == 0
                            ? ", its maker (" + Maker + ") and that every update fits."
                            : " and its maker (" + Maker + ") in " + Program + (StoreApp.Length == 0 ? "."
                                : ", and that " + StorePackage + " holds the app " + StoreApp + "."));
            }
        }
    }

    /// <summary>
    /// What to do with the download of one product. It is only data. No step runs a program on this PC, and only the
    /// download step runs the maker's own signed one, in Windows Sandbox.
    /// </summary>
    internal sealed class Rule
    {
        private const string Ending = ".json";

        private Rule() { }

        public string Name { get; private set; }
        /// <summary>The start of the folder's name in Intake. The version comes behind it.</summary>
        public string IntakeName { get; private set; }
        public string Note { get; private set; }
        public IReadOnlyList<string> Files { get; private set; }
        public IReadOnlyList<string> Signers { get; private set; }
        public IReadOnlyList<RuleStep> Steps { get; private set; }
        /// <summary>The app's name for the package. Empty when the installer says it.</summary>
        public string AppName { get; private set; } = "";
        public string InstallArguments { get; private set; } = "";
        public string UninstallArguments { get; private set; } = "";
        /// <summary>Other apps that the uninstall leaves behind, as Windows lists them.</summary>
        public IReadOnlyList<string> AlsoRemove { get; private set; } = new string[0];
        public string Path { get; private set; } = "";
        /// <summary>The SHA-256 of the rule file. Tells whether it changed after somebody looked at it.</summary>
        public string Hash { get; private set; } = "";
        /// <summary>False for a rule that a packager added.</summary>
        public bool IsBuiltIn { get; private set; }

        /// <summary>The step that starts the maker's program. Null when nothing is run.</summary>
        public RuleStep Download => Steps.FirstOrDefault(step => step.Do == RuleStep.Download);

        public IEnumerable<RuleStep> Questions => Steps.Where(step => step.Do == RuleStep.AddFile);

        /// <summary>The file that marks the right folder. Empty when the rule doesn't look for one.</summary>
        public string FolderMark =>
            Steps.FirstOrDefault(step => step.Do == RuleStep.TakeFolder)?.File ?? Steps.Last().Program;

        /// <summary>Reads every rule in a folder. A damaged one stops all, so that nobody misses it.</summary>
        public static IReadOnlyList<Rule> ReadAll(string folder, bool isBuiltIn)
        {
            if (!FileStore.FolderExists(folder))
            {
                throw new PackageException("The folder with rules is not there: " + folder);
            }
            return FileStore.ListFilesIn(folder)
                .Where(name => name.EndsWith(Ending, StringComparison.OrdinalIgnoreCase)).Select(name =>
                {
                    string path = FileStore.Combine(folder, name);
                    Rule rule = Parse(FileStore.ReadText(path), "The rule " + name);
                    rule.Path = path;
                    rule.Hash = FileStore.GetHash(path);
                    rule.IsBuiltIn = isBuiltIn;
                    return rule;
                }).ToList();
        }

        internal static Rule Parse(string text, string place)
        {
            JObject data = PluginJson.Parse(text, place);
            PluginJson json = PluginJson.Read(data, place, "schemaVersion", "name", "intakeName", "note", "files",
                "signers", "steps", "package");
            if (json["schemaVersion"]?.Type != JTokenType.Integer || (int)json["schemaVersion"] != 1)
            {
                throw PluginJson.Refuse(place + ": schemaVersion must be 1");
            }
            var rule = new Rule
            {
                Name = json.GetText("name", 100, true), IntakeName = json.GetText("intakeName", 40, true),
                Note = json.GetText("note", 500), Files = json.GetTexts("files", 200),
                Signers = json.GetTexts("signers", 200),
                Steps = json.GetObjects("steps", step => RuleStep.Read(step, place))
            };
            if (json["package"] != null)
            {
                PluginJson package = PluginJson.Read(json["package"] as JObject
                    ?? throw PluginJson.Refuse(place + ": package must be a group of entries"), place + ", package",
                    "name", "installArguments", "uninstallArguments", "alsoRemove");
                rule.AppName = package.GetText("name", 200, true);
                rule.InstallArguments = package.GetText("installArguments", 500, true);
                rule.UninstallArguments = package.GetText("uninstallArguments", 500);
                rule.AlsoRemove = package.GetTexts("alsoRemove", 200);
            }
            string problem = rule.FindProblem();
            return problem.Length == 0 ? rule : throw PluginJson.Refuse(place + " " + problem);
        }

        private string FindProblem()
        {
            if (Files.Count == 0) { return "needs files"; }
            if (Signers.Count == 0) { return "needs signers"; }
            bool IsStart(RuleStep step) => step.Do == RuleStep.Unpack || step.Do == RuleStep.Copy
                || step.Do == RuleStep.Download && step.Program.Length == 0;
            if (Steps.Count == 0 || !IsStart(Steps[0]) || Steps.Count(IsStart) > 1)
            {
                return "must start with the step " + RuleStep.Unpack + ", " + RuleStep.Copy + " or "
                    + RuleStep.Download
                    + ", and have only one of them";
            }
            if (Steps.Count(step => step.Do == RuleStep.Download) > 1) { return "can only download once"; }
            // A .zip has no signature, so nobody would know whose program is started.
            if (Steps[0].Do == RuleStep.Download && Files.Any(RuleRun.IsZip)) { return "can't start a .zip"; }
            if (Steps.Last().Do != RuleStep.Check) { return "must end with the step " + RuleStep.Check; }
            if (AppName.Length > 0 && Steps.Last().Program.Length == 0)
            {
                return "can only have a package when its check names a program";
            }
            // The same program removes such an app, because Windows has no uninstall command for it.
            if (Steps.Last().StoreApp.Length > 0 && UninstallArguments.Length == 0)
            {
                return "needs a package with uninstallArguments for an app in Store format";
            }
            if (Questions.GroupBy(step => step.Key, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
            {
                return "asks for two files with the same key";
            }
            var known = new HashSet<string>();
            foreach (RuleStep step in Steps)
            {
                if (step.Key.Length > 0) { known.Add(step.Key); }
                if (step.When.Length > 0 && !known.Contains(step.When))
                {
                    return "uses " + step.When + " before it asks for that file";
                }
            }
            return "";
        }
    }
}
