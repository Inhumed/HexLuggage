using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Preparer
{
    /// <summary>
    /// Answers the questions of the tool. First it asks for the download, then it shows the rule and asks for what
    /// that needs, and then it follows the rule.
    /// </summary>
    internal sealed class PreparerPages
    {
        private const string FileKey = "file";
        private const string FolderKey = "folder";
        private const string SourceKey = "source";

        private readonly string rulesFolder;
        private readonly PreparedFolders results;
        private readonly InstallerFiles reader;
        private readonly Action<string> log;

        /// <param name="rulesFolder">The rules that come with the plugin.</param>
        /// <param name="results">Where the results wait until the tool copied them.</param>
        /// <param name="reader">Reads the files.</param>
        /// <param name="log">Gets lines for the tool's log.</param>
        public PreparerPages(string rulesFolder, PreparedFolders results, InstallerFiles reader, Action<string> log)
        {
            this.rulesFolder = rulesFolder;
            this.results = results;
            this.reader = reader;
            this.log = log;
        }

        /// <summary>One question, and its last answer.</summary>
        public JObject Answer(JObject question, Action<string> progress)
        {
            Dictionary<string, string> answers = ((JObject)question["answers"]).Properties()
                .ToDictionary(entry => entry.Name, entry => ((string)entry.Value).Trim('"'));
            var state = question["state"] as JObject;
            try
            {
                IReadOnlyList<Rule> rules = ListRules((string)question["settings"]["rules"] ?? "");
                if (state == null) { return ShowStart(rules); }
                return state[SourceKey] == null ? ShowRule(rules, TakeSource(answers))
                    : FollowRule(rules, state, answers, progress);
            }
            catch (RuleException error)
            {
                log("Warning: " + error.Message);
                return Refuse(error, state);
            }
            catch (Exception error) when (error is PackageException || error is InstallerException
                || error is IOException || error is UnauthorizedAccessException)
            {
                log("Error: " + error);
                return Fail(error.Message + RuleRun.GetCode(error));
            }
        }

        private static JObject Refuse(RuleException error, JObject state)
        {
            // Only while there is a page with a field to correct.
            if (error.Key.Length == 0 || state == null) { return Fail(error.Message); }
            return new JObject
            {
                ["type"] = "problems", ["problems"] = new JObject { [error.Key] = Shorten(error.Message, 500) }
            };
        }

        private static string Shorten(string text, int most)
        {
            return text.Length <= most ? text : text.Substring(0, most - 3) + "...";
        }

        private static JObject Fail(string text)
        {
            return new JObject
            {
                ["type"] = "done", ["result"] = "error", ["heading"] = "The installer was not prepared",
                ["text"] = Shorten(text, 4000), ["next"] = "Nothing was added to Intake, and your files are as they were. Correct what the text "
                    + "names, or download the file again. Then start once more."
            };
        }

        private IReadOnlyList<Rule> ListRules(string own)
        {
            IReadOnlyList<Rule> rules = Rule.ReadAll(rulesFolder, isBuiltIn: true);
            return own.Length == 0 ? rules : rules.Concat(Rule.ReadAll(own, isBuiltIn: false)).ToList();
        }

        private static JObject ShowStart(IReadOnlyList<Rule> rules)
        {
            return new JObject
            {
                ["type"] = "page", ["title"] = "Prepare an installer",
                ["intro"] = "Some downloads need a few steps before they can be packaged. A rule knows these steps. "
                    + "Your files stay as they are. Choose one of the two.",
                ["button"] = "_Next", ["state"] = new JObject(),
                ["fields"] = new JArray(new JObject
                {
                    ["key"] = FileKey, ["title"] = "The download", ["kind"] = "file",
                    ["hint"] = Shorten("There are rules for: " + string.Join(", ", rules.Select(rule => rule.Name))
                        + ".", 500)
                }, new JObject
                {
                    ["key"] = FolderKey, ["title"] = "Or a folder with an unpacked download", ["kind"] = "folder",
                    ["hint"] = "For a new update when you have the rest already. It is copied, with everything in it."
                })
            };
        }

        /// <summary>The download or the folder, whichever was chosen.</summary>
        private static string TakeSource(IReadOnlyDictionary<string, string> answers)
        {
            answers.TryGetValue(FileKey, out string file);
            answers.TryGetValue(FolderKey, out string folder);
            bool hasFile = !string.IsNullOrEmpty(file);
            if (hasFile != string.IsNullOrEmpty(folder))
            {
                throw new RuleException(hasFile ? "Choose the download or a folder, not both."
                    : "Choose the download, or a folder below.", FileKey);
            }
            if (hasFile && !FileStore.FileExists(file)) { throw new RuleException("This file is not there.", FileKey); }
            if (!hasFile && !FileStore.FolderExists(folder))
            {
                throw new RuleException("This folder is not there.", FolderKey);
            }
            return hasFile ? file : folder;
        }

        private JObject ShowRule(IReadOnlyList<Rule> rules, string source)
        {
            bool isFolder = FileStore.FolderExists(source);
            Rule rule = isFolder ? RuleRun.FindForFolder(rules, source, reader) : RuleRun.Find(rules, source, reader);
            string problem = isFolder || rule.Download == null ? "" : reader.GetDownloadProblem();
            if (problem.Length > 0) { throw new RuleException(problem, FileKey); }
            var rows = new JArray(Row(isFolder ? "Folder" : "Download", isFolder ? source : Path.GetFileName(source)),
                Row("Rule", rule.Name + (rule.IsBuiltIn
                ? ", from the plugin" : ", from " + Path.GetFileName(rule.Path) + " in your own folder, last changed "
                    + FileStore.GetTime(rule.Path).ToString("g"))));
            for (int number = 0; number < rule.Steps.Count; number++)
            {
                rows.Add(Row("Step " + (number + 1), rule.Steps[number].Describe(isFolder)));
            }
            return new JObject
            {
                ["type"] = "page", ["title"] = "Prepare " + Shorten(rule.Name, 80), ["intro"] = rule.Note,
                ["button"] = "_Prepare", ["rows"] = rows,
                ["state"] = new JObject { [SourceKey] = source, ["rule"] = rule.Hash },
                ["fields"] = new JArray(rule.Questions.Select(step => new JObject
                {
                    ["key"] = step.Key, ["title"] = step.Title, ["hint"] = step.Hint, ["kind"] = "file",
                    ["required"] = step.IsRequired
                }).Cast<object>().ToArray())
            };
        }

        private static JObject Row(string name, string value) => new JObject { ["name"] = name, ["value"] = value };

        private JObject FollowRule(IReadOnlyList<Rule> rules, JObject state, Dictionary<string, string> answers,
            Action<string> progress)
        {
            var source = (string)state[SourceKey];
            // The steps on the page must be the ones that are done, and the file must still be the maker's.
            Rule rule = rules.FirstOrDefault(entry => entry.Hash == (string)state["rule"])
                ?? throw new PackageException("The rule was changed in the meantime. Start again to see its steps.");
            if (RuleRun.CanBeSigned(source))
            {
                Signature signature = reader.ReadSignature(source);
                string problem = RuleRun.FindSignerProblem(signature, rule.Signers);
                if (problem.Length > 0) { throw new PackageException(problem); }
                log(Path.GetFileName(source) + " is signed by " + signature.Signer);
            }
            // A folder whose program downloaded everything can be taken as it is.
            RuleStep first = rule.Download == null ? rule.Questions.FirstOrDefault() : null;
            if (first != null && FileStore.FolderExists(source) && answers.Values.All(value => value.Length == 0))
            {
                throw new RuleException("Choose this file. Without it, the folder stays as it is.", first.Key);
            }
            log("Rule " + rule.Name + (rule.IsBuiltIn ? " from the plugin" : " from " + Path.GetFileName(rule.Path)
                + " in the own folder") + ", " + rule.Hash);
            foreach (string left in results.DeleteOld()) { log("Warning: " + left); }
            string work = results.Create();
            var run = new RuleRun(rule, reader, answers.Where(pair => pair.Value.Length > 0)
                .ToDictionary(pair => pair.Key, pair => pair.Value), work, log);
            try { run.Do(source, progress); }
            catch
            {
                string left = results.Delete(work);
                if (left.Length > 0) { log("Warning: " + left); }
                throw;
            }
            log("Prepared " + run.Product + " " + run.Version + " in " + run.Folder);
            string name = rule.IntakeName + (run.Version.Length == 0 ? "" : " " + run.Version);
            return new JObject
            {
                ["type"] = "done", ["result"] = "success", ["heading"] = "The files are ready",
                ["text"] = run.Product + " " + run.Version + " is as the rule expects.",
                ["next"] = "Add the folder to Intake.", ["folder"] = run.Folder, ["intake"] = name
            };
        }
    }
}
