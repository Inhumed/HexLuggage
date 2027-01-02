using System;
using System.Collections.Generic;
using System.Linq;
using Packaging.Delivery;
using Packaging.Installers;
using Packaging.Packages;
using Packaging.Plugins;

namespace Packaging.ImportPackages
{
    /// <summary>
    /// Turns an older package into the choices of a new one. Each value of the file gets a line that says what happened
    /// to it, also a value that nobody knows. It only reads, and runs nothing.
    /// </summary>
    internal sealed partial class Conversion
    {
        /// <summary>What the overview of a package calls the template. It also keeps the answers for Intune.</summary>
        internal const string Origin = "Older tool";

        private const string NoWrapper = "A package without our wrapper has no such choice. ";
        private const string HasSecret = "It looks like it holds a password or a key, so it was not copied. Put it in "
            + "a file beside the installer, and name that file under the files to remove after each run.";

        private readonly OldPackage old;
        private readonly Target target;
        private readonly Func<string, bool> isPackage;
        private readonly PackageOptions options;
        private readonly NewPackageChoices choices;
        private readonly List<Line> lines = new List<Line>();

        private Conversion(OldPackage old, Target target, Func<string, bool> isPackage)
        {
            this.old = old;
            this.target = target;
            this.isPackage = isPackage;
            options = new PackageOptions
            {
                Name = target.Name, Type = target.Type, Template = Origin,
                Use = target.IsPlain ? PackageUse.Plain : PackageUse.Wrapper
            };
            choices = new NewPackageChoices(options) { RunsMsi = target.RunsMsi };
        }

        public IReadOnlyList<Line> Lines => lines;
        public NewPackageChoices Choices => choices;

        /// <param name="old">The older package.</param>
        /// <param name="target">What the new one is going to be.</param>
        /// <param name="isPackage">Says whether there is a package with this name already.</param>
        public static Conversion Make(OldPackage old, Target target, Func<string, bool> isPackage)
        {
            var conversion = new Conversion(old, target, isPackage);
            conversion.ConvertNames();
            conversion.ConvertInstaller();
            conversion.ConvertUninstall();
            conversion.ConvertDetection();
            conversion.ConvertExtras();
            conversion.ConvertScripts();
            conversion.ConvertIntune();
            conversion.ConvertRest();
            return conversion;
        }

        // ----- Lines -----

        private void Add(Fate fate, string title, string value, string note, string path, string detail = "")
        {
            if (value.Length > 0) { lines.Add(new Line(fate, title, value, note, path, detail)); }
        }

        private void Leave(string title, string path, string note)
        {
            Add(Fate.Left, title, old.Text(path), note, path);
        }

        /// <summary>A yes that the new package can't take over. A no needs nothing.</summary>
        private void LeaveYes(string title, string path, string note)
        {
            if (old.IsOn(path)) { Add(Fate.Left, title, "Yes", note, path); }
        }

        /// <summary>Takes a value over, unless it can't be used here.</summary>
        /// <param name="title">What the value is, for people.</param>
        /// <param name="value">The value.</param>
        /// <param name="path">Where it is in the file.</param>
        /// <param name="apply">Puts it in the new package.</param>
        /// <param name="problem">Why it can't be used. Empty when it can.</param>
        /// <param name="look">Why somebody has to look at it. Empty when it surely means the same.</param>
        private bool Take(string title, string value, string path, Action apply, string problem = "", string look = "")
        {
            if (value.Length == 0) { return false; }
            if (problem.Length == 0 && Line.HasSecret(value)) { problem = HasSecret; }
            if (problem.Length == 0 && target.IsPlain) { problem = NoWrapper; }
            if (problem.Length > 0)
            {
                Add(Fate.Left, title, value, problem, path);
                return false;
            }
            apply();
            Add(look.Length > 0 ? Fate.Look : Fate.Taken, title, value, look, path);
            return true;
        }

        /// <summary>Takes over an answer for Intune.</summary>
        private void TakeAnswer(string key, string value, string path, string look = "")
        {
            if (value.Length == 0) { return; }
            DeliveryField field = DeliveryField.Find(key);
            string problem = field.GetProblem(value);
            if (problem.Length > 0) { problem = "It doesn't fit here. " + problem; }
            else if (target.IsPlain)
            {
                problem = "Enter it with the other values for Intune, after the first publish.";
            }
            Take(field.Title, value, path, () => choices.Answers[key] = value, problem, look);
        }

        // ----- Names and notes -----

        // The wizard's own titles. Their numbers differ: an import has no page that asks for the installer.
        private const string FoundPage = "Check what was found";
        private const string MethodPage = "Install and uninstall";
        private const string OptionsPage = "Choose options";

        private void ConvertNames()
        {
            string app = old.Text("identity.applicationName");
            options.AppName = app;
            Add(Fate.Look, "App", app, "The name in the new installer counts. Change it on the "
                + "page \"" + FoundPage + "\" if you want this one.",
                "identity.applicationName");
            string type = old.Text("identity.type");
            Add(type == target.Type ? Fate.Taken : Fate.Look, "Type", type, type == target.Type ? ""
                : "The new package is in " + target.Type + ".", "identity.type");
            choices.Publisher = old.Text("identity.publisher");
            TakeAnswer("publisher", choices.Publisher, "identity.publisher");
            foreach (string path in new[] { "identity.packageId", "identity.folderName" })
            {
                string name = old.Text(path);
                Add(name == target.Name ? Fate.Taken : Fate.NotNeeded, "Package name", name, name == target.Name ? ""
                    : "The new package is called " + target.Name + ".", path);
            }
            ConvertNotes();
        }

        private void ConvertNotes()
        {
            PackageDetails details = choices.Details;
            TakeDetail("Notes", "notes", text => details.Note = text);
            TakeDetail("Where the installer comes from", "downloadInfo.address", text => details.Address = text);
            TakeDetail("How to download it", "downloadInfo.instructions", text => details.Instructions = text);
            const string latest = "downloadInfo.latestKnownVersion";
            if (PackageDetails.GetVersionProblem(old.Text(latest)).Length > 0)
            {
                Leave("Newest version", latest, PackageDetails.GetVersionProblem(old.Text(latest)));
            }
            else { TakeDetail("Newest version", latest, text => details.LatestVersion = text); }
        }

        /// <summary>A package without the wrapper has these too.</summary>
        private void TakeDetail(string title, string path, Action<string> apply)
        {
            string text = old.Text(path);
            bool hasSecret = Line.HasSecret(text);
            if (!hasSecret) { apply(text); }
            Add(hasSecret ? Fate.Left : Fate.Taken, title, text, hasSecret
                ? "It looks like it holds a password or a key, so it was not copied." : "", path);
        }

        // ----- What is left -----

        private void ConvertRest()
        {
            Collect("Found in the installer", "discovery", "The tool reads the new installer itself.");
            Collect("State of the older package", "status", "A new package starts its own history.");
            foreach (string path in new[] { "definitionVersion", "lastBuildVersion" })
            {
                Add(Fate.NotNeeded, "Number of the older package", old.Text(path), "A new package starts its own "
                    + "history.", path);
            }
            const string links = "Link the package once in a plugin that looks for new versions, such as Version "
                + "check.";
            Leave("Name in winget", "providers.winget.packageId", links);
            Leave("Name in Evergreen", "providers.evergreen.appName", "No plugin uses it yet.");
            Leave("Owner on GitHub", "providers.github.owner", "No plugin uses it yet.");
            Leave("Repository on GitHub", "providers.github.repository", "No plugin uses it yet.");
            if (old.IsExport)
            {
                // Checked already, when the file was read.
                old.File.Text("schemaVersion");
                foreach (string path in new[] { "exportedAtUtc", "exportedBy", "sourceType", "sourceFolderName" })
                {
                    Add(Fate.NotNeeded, "About the export", old.File.Text(path), "It is about the file, not the "
                        + "package.",
                        path);
                }
            }
            // A value that nobody asked for is one that this plugin doesn't know.
            foreach (KeyValuePair<string, string> rest in old.File.ListRest())
            {
                Add(Fate.Left, "Unknown value", rest.Value, "This plugin doesn't know it, so nothing was done with it.",
                    old.Shorten(rest.Key));
            }
        }

        private void Collect(string title, string path, string note)
        {
            string found = string.Join("\n", old.ListRest(path).Select(entry => old.Shorten(entry.Key) + ": "
                + entry.Value));
            Add(Fate.NotNeeded, title, found, note, path);
        }

        private static string JoinNotes(params string[] notes)
        {
            return string.Join(" ", notes.Where(note => note.Length > 0));
        }

        private string FindVersion()
        {
            string entered = old.IsOn("packaging.useManualVersion") ? old.Text("packaging.manualVersion") : "";
            string version = entered.Length > 0 ? entered : old.Text("discovery.version");
            return VersionText.Parse(version) == null ? "" : version;
        }
    }
}
