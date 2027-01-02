using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;
using Packaging.Plugins;

namespace Packaging.ImportPackages
{
    /// <summary>
    /// Asks for the file, shows what happens to each value, and writes the choices of the new package. The older file
    /// is only read.
    /// </summary>
    internal sealed class ImportPages
    {
        private const string Msi = "MSI";
        private const string Exe = "EXE or other";
        private const string WithWrapper = "With our wrapper";
        private const string WithoutWrapper = "Without our wrapper";
        private const int LongestNote = 6000;

        private readonly PackagesFolder packages;
        private readonly string ownFolder;

        public ImportPages(PackagesFolder packages, string ownFolder)
        {
            this.packages = packages;
            this.ownFolder = ownFolder;
        }

        public JObject Answer(JObject state, IReadOnlyDictionary<string, string> answers)
        {
            if (state == null)
            {
                return answers.TryGetValue("file", out string file) && file.Trim().Length > 0
                    ? ReadFile(file.Trim().Trim('"')) : AskForFile();
            }
            return Continue(state, answers);
        }

        private static JObject AskForFile()
        {
            return PluginPages.Show("Import a package from the older tool", "Choose a file that the older tool's "
                + "export made, or the Application.json of a package. The file is only read. The next page shows what "
                + "happens to each value, before anything is made.", "_Read the file", null, new JObject[0], new[]
                {
                    new JObject
                    {
                        ["key"] = "file", ["title"] = "File", ["kind"] = "file", ["required"] = true,
                        ["hint"] = "An export, or Application.json."
                    }
                });
        }

        private JObject ReadFile(string file)
        {
            try
            {
                string hash = FileStore.FileExists(file) ? FileStore.GetHash(file) : "";
                OldPackage old = OldPackage.Read(file);
                return ShowReview(file, hash, old, Target.Suggest(old), "");
            }
            catch (Exception error) when (error is PackageException || error is IOException
                || error is UnauthorizedAccessException || error is ArgumentException || error is NotSupportedException)
            {
                return PluginPages.Refuse("file", error.Message);
            }
        }

        private JObject Continue(JObject state, IReadOnlyDictionary<string, string> answers)
        {
            var file = (string)state["file"];
            if (!FileStore.FileExists(file) || FileStore.GetHash(file) != (string)state["hash"])
            {
                throw new PackageException("The file changed since you looked at it: " + file);
            }
            OldPackage old = OldPackage.Read(file);
            string Read(string key) => answers.TryGetValue(key, out string value) ? value.Trim() : "";
            var target = new Target
            {
                Name = Read("name"), Type = Read("type"), RunsMsi = Read("kind") == Msi,
                IsPlain = Read("wrapper") == WithoutWrapper
            };
            if (!PackageName.IsValid(target.Name))
            {
                return PluginPages.Refuse("name", "Use the maker, a dot and the product, with only letters, digits and "
                    + "hyphens, such as Sample.App.");
            }
            string home = FindPackage(target.Name);
            if (home.Length > 0)
            {
                return PluginPages.Refuse("name", "There is a package with this name already, in " + home + ". An "
                    + "import only starts a new one. Choose another name.");
            }
            // What happens to the values depends on these, so nobody may go on without having seen it.
            if (Describe(target) != (string)state["shown"])
            {
                return ShowReview(file, (string)state["hash"], old, target, "You changed what the new package is, so "
                    + "the list changed too. Look at it again.");
            }
            return Finish(file, old, Conversion.Make(old, target, name => FindPackage(name).Length > 0));
        }

        /// <summary>The type of the package with this name. Empty when there is none.</summary>
        private string FindPackage(string name)
        {
            if (!PackageName.IsValid(name)) { return ""; }
            return PackagesFolder.Types.FirstOrDefault(type => FileStore.FolderExists(packages.GetBuilt(type, name))
                || FileStore.FolderExists(packages.GetGenerated(type, name))) ?? "";
        }

        /// <summary>
        /// The choices on the page that change the list. The name only changes the line about itself.
        /// </summary>
        private static string Describe(Target target)
        {
            return string.Join("|", target.Type, target.RunsMsi ? Msi : Exe, target.IsPlain ? WithoutWrapper
                : WithWrapper);
        }

        // ----- The list -----

        private JObject ShowReview(string file, string hash, OldPackage old, Target target, string changed)
        {
            Conversion conversion = Conversion.Make(old, target, name => FindPackage(name).Length > 0);
            var rows = new List<JObject> { PluginPages.Row("File", file) };
            if (changed.Length > 0) { rows.Add(PluginPages.Row("Changed", changed)); }
            rows.AddRange(old.Warnings.Select(warning => PluginPages.Row("Warning", warning)));
            string installer = old.Text("packaging.sourceInstallerPath");
            if (installer.Length > 0) { rows.Add(PluginPages.Row("The installer was at", Line.Hide(installer))); }
            JObject page = PluginPages.Show("What happens to each value", "Nothing is made yet. Choose a number to "
                + "see only "
                + "its values, and a line to read more about it. The button opens a new package with these choices. "
                + "There "
                + "you choose the installer and look at every step, and only you build it.", "_Open the new package",
                new JObject { ["file"] = file, ["hash"] = hash, ["shown"] = Describe(target) }, rows,
                GetFields(target));
            page["numbers"] = new JArray(
                Count(conversion, Fate.Left, "The new package doesn't have these. Do them by hand, or go without"),
                Count(conversion, Fate.Look, "The new package has these, but they may not mean the same"),
                Count(conversion, Fate.Taken, "The new package has the same"),
                Count(conversion, Fate.NotNeeded, "A new package works these out again, or has its own"));
            page["table"] = new JObject
            {
                ["columns"] = new JArray(Column("result", "What happens"), Column("title", "Value"),
                    Column("value", "It was"), Column("note", "Why, and what to do"),
                    Column("path", "Name in the file")),
                ["rows"] = new JArray(conversion.Lines.OrderBy(line => Array.IndexOf(Order, line.Fate))
                    .Select(line => line.ToRow()).Cast<object>().ToArray())
            };
            return page;
        }

        private static readonly Fate[] Order = { Fate.Left, Fate.Look, Fate.Taken, Fate.NotNeeded };

        private static JObject Count(Conversion conversion, Fate fate, string text)
        {
            return new JObject
            {
                ["title"] = Line.GetText(fate), ["tag"] = Line.GetTag(fate), ["text"] = text,
                ["value"] = conversion.Lines.Count(line => line.Fate == fate).ToString(CultureInfo.InvariantCulture)
            };
        }

        private static JObject Column(string key, string title)
        {
            return new JObject { ["key"] = key, ["title"] = title, ["kind"] = "text" };
        }

        private static JObject[] GetFields(Target target)
        {
            return new[]
            {
                new JObject
                {
                    ["key"] = "name", ["title"] = "Name of the new package", ["kind"] = "text", ["required"] = true,
                    ["value"] = target.Name, ["hint"] = "The maker, a dot and the product, such as Sample.App."
                },
                Choose("type", "Type", target.Type, "", PackagesFolder.Types),
                Choose("kind", "The installer is", target.RunsMsi ? Msi : Exe, "An MSI takes other arguments than an "
                + "EXE.",
                    Msi, Exe),
                Choose("wrapper", "Package", target.IsPlain ? WithoutWrapper : WithWrapper, "Without it, a package is "
                + "just its files, and Intune and BMC start them directly.", WithWrapper, WithoutWrapper)
            };
        }

        private static JObject Choose(string key, string title, string value, string hint, params string[] all)
        {
            return new JObject
            {
                ["key"] = key, ["title"] = title, ["kind"] = "choice", ["value"] = value, ["hint"] = hint,
                ["choices"] = new JArray(all.Cast<object>().ToArray())
            };
        }

        // ----- The new package -----

        private JObject Finish(string file, OldPackage old, Conversion conversion)
        {
            NewPackageChoices choices = conversion.Choices;
            if (choices.Options.Use == PackageUse.Wrapper) { AddUsualStart(choices); }
            int open = conversion.Lines.Count(line => line.Fate == Fate.Left || line.Fate == Fate.Look);
            choices.Details.Note = WriteNote(choices.Details.Note, file, old, conversion);
            string target = Path.Combine(ownFolder, choices.Options.Name + ".json");
            choices.Save(target);
            string text = "Choose its installer now, and go through every step. Nothing is built before you say so. "
                + (open == 0 ? "" : open == 1 ? "1 value needs a look or has to be done by hand. "
                    : open + " values need a look or have to be done by hand. ")
                + (open == 0 ? "" : "They are in the notes of the package once it is built.");
            JObject done = PluginPages.Finish(open == 0 ? "success" : "warning", "The choices for "
                + choices.Options.Name
                + " are ready", text.Trim(), "Choose the installer, and check each step.");
            done["newPackage"] = target;
            return done;
        }

        /// <summary>
        /// What a new package here does before it starts, as the usual template of this Packages folder says.
        /// </summary>
        private void AddUsualStart(NewPackageChoices choices)
        {
            string[] wanted = { "when-open", "wait", "busy", "try-again", "space", "pending-restart" };
            var usual = new PackageOptions();
            PackageTemplate.Find(packages, PackageTemplate.GetUsual(packages)).ApplyTo(usual, choices.RunsMsi, null,
                wanted.Contains);
            choices.Options.Start = usual.Start;
        }

        private static string WriteNote(string note, string file, OldPackage old, Conversion conversion)
        {
            var text = new List<string>();
            if (note.Length > 0) { text.Add(note + "\n"); }
            text.Add("Imported from the older tool (" + Path.GetFileName(file) + ") on "
                + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".");
            text.AddRange(old.Warnings);
            foreach (Fate fate in new[] { Fate.Left, Fate.Look })
            {
                List<Line> lines = conversion.Lines.Where(line => line.Fate == fate).ToList();
                if (lines.Count == 0) { continue; }
                text.Add("\n" + Line.GetText(fate) + ":");
                text.AddRange(lines.Select(line => "- " + line.Title + ": " + HideFolder(line.Value).Replace("\n", " ")
                    + ". " + line.Note));
            }
            return Line.Cut(string.Join("\n", text), LongestNote);
        }

        /// <summary>
        /// Notes stay with the package for years, and a path to somebody's share doesn't belong there.
        /// </summary>
        private static string HideFolder(string value)
        {
            bool isPath = value.StartsWith(@"\\") || value.Length > 2 && value[1] == ':' && value[2] == '\\';
            return isPath ? value.TrimEnd('\\').Split('\\').Last() : value;
        }
    }
}
