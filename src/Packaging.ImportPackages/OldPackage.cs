using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;
using Packaging.Plugins;

namespace Packaging.ImportPackages
{
    /// <summary>
    /// A package of the older tool: a file that its export made, or the Application.json of a package. The fields are
    /// in docs/older-package-format.md.
    /// </summary>
    internal sealed class OldPackage
    {
        private const string ExportVersion = "1.0.0";
        private const string DefinitionVersion = "0.1.0-candidate";
        private const long LargestFile = 5 * 1024 * 1024;

        private OldPackage(JObject file, bool isExport)
        {
            IsExport = isExport;
            File = new OldPart(file);
        }

        /// <summary>Everything in the file. For an export, the package is in its part definition.</summary>
        public OldPart File { get; }
        public bool IsExport { get; }
        /// <summary>What the paths of the package start with.</summary>
        private string Start => IsExport ? "definition." : "";

        /// <summary>What a person should know about the file itself.</summary>
        public IReadOnlyList<string> Warnings { get; private set; } = new string[0];

        public string Text(string path) => File.Text(Start + path);
        public bool IsOn(string path) => File.IsOn(Start + path);
        public IReadOnlyList<OldPart> Parts(string path) => File.Parts(Start + path);
        public IReadOnlyList<string> Texts(string path) => File.Texts(Start + path);
        public IReadOnlyList<KeyValuePair<string, string>> ListRest(string path) => File.ListRest(Start + path);

        /// <summary>A path without the name of the part that holds the whole package.</summary>
        public string Shorten(string path) => IsExport && path.StartsWith(Start) ? path.Substring(Start.Length) : path;

        /// <exception cref="PackageException">It is not such a file, or a newer form of it.</exception>
        public static OldPackage Read(string path)
        {
            if (!FileStore.FileExists(path)) { throw new PackageException("There is no file " + path); }
            if (FileStore.GetSize(path) > LargestFile)
            {
                throw new PackageException("This file is too large for the choices of a package.");
            }
            return Parse(FileStore.ReadText(path));
        }

        internal static OldPackage Parse(string text)
        {
            JObject file = PluginJson.Parse(text, "This file");
            bool isExport = file["definition"] != null;
            if (isExport) { CheckExport(file); }
            var definition = (isExport ? file["definition"] : file) as JObject;
            if (definition?["findings"] != null)
            {
                throw new PackageException("This tool made that file itself. Use Import choices in the menu Package.");
            }
            if (!(definition?["identity"] is JObject) || !(definition["packaging"] is JObject))
            {
                throw new PackageException("This is no package of the older tool. Choose a file that its export made, "
                    + "or the Application.json of a package.");
            }
            var old = new OldPackage(file, isExport);
            old.Warnings = old.FindWarnings().ToList();
            return old;
        }

        /// <summary>Another form can mean other things with the same names, so nothing of it is used.</summary>
        private static void CheckExport(JObject file)
        {
            string version = (file["schemaVersion"] as JValue)?.Value as string ?? "";
            if (version == ExportVersion) { return; }
            throw new PackageException("This export has the form " + (version.Length == 0 ? "of no known version"
                : version) + ", and only " + ExportVersion + " is known. Nothing was read.");
        }

        private IEnumerable<string> FindWarnings()
        {
            string version = Text("schemaVersion");
            if (version != DefinitionVersion)
            {
                yield return "The package has the form " + (version.Length == 0 ? "of no known version" : version)
                    + ", and only " + DefinitionVersion + " is known. Some values may mean something else, so check "
                    + "each one.";
            }
            string kind = Text("recordType");
            if (kind.Length > 0 && kind != "Definition")
            {
                yield return "The file calls itself " + kind + ", and not Definition.";
            }
        }
    }
}
