using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;

namespace Packaging.Packages
{
    /// <summary>The folder with every package. It can be on any drive or share, and can be moved.</summary>
    public sealed class PackagesFolder
    {
        public static readonly string[] Types =
        {
            "Applications", "Dependencies", "Tools", "Configurations", "Fixes", "Provisioning"
        };

        private const string MarkerName = "Packages.json";
        private static readonly string[] Subfolders = { "Intake", "Generated", "Built" };

        private PackagesFolder(string path)
        {
            Path = path;
        }

        public string Path { get; }

        /// <summary>Opens a Packages folder that is already there.</summary>
        public static PackagesFolder Open(string path)
        {
            string full = LongPath.Shorten(LongPath.Extend(path));
            if (!FileStore.FolderExists(full))
            {
                throw new PackageException("The Packages folder is not there: " + full);
            }
            string missing = Subfolders.FirstOrDefault(name => !FileStore.FolderExists(FileStore.Combine(full, name)));
            string marker = FileStore.Combine(full, MarkerName);
            if (missing != null || !FileStore.FileExists(marker))
            {
                throw new PackageException("This is not a Packages folder, because it has no "
                    + (missing ?? MarkerName) + ": " + full);
            }
            CheckToolVersion(marker);
            return new PackagesFolder(full);
        }

        /// <summary>Makes a Packages folder. The folder must be new, empty or a Packages folder already.</summary>
        public static PackagesFolder Create(string path)
        {
            string marker = FileStore.Combine(path, MarkerName);
            if (FileStore.FileExists(marker)) { return Open(path); }
            if (!IsUsable(path))
            {
                throw new PackageException("The folder already holds other files. Choose a new or empty one: " + path);
            }
            foreach (string name in Subfolders) { FileStore.CreateFolder(FileStore.Combine(path, name)); }
            var content = new JObject
            {
                ["schemaVersion"] = 1,
                // An older tool may only read this folder. Raise it when the files here change their form.
                ["minimumToolVersion"] = "0.3.0"
            };
            FileStore.WriteText(marker, content.ToString());
            return Open(path);
        }

        /// <summary>True for a Packages folder, and for a new or empty folder that can become one.</summary>
        public static bool IsUsable(string path)
        {
            return FileStore.FileExists(FileStore.Combine(path, MarkerName))
                || !FileStore.FolderExists(path) || FileStore.IsEmptyFolder(path);
        }

        /// <summary>The folder for installers that no package was made from yet.</summary>
        public string Intake => FileStore.Combine(Path, "Intake");

        /// <summary>Holds older installers that made room for newer ones in Intake. Made on first use.</summary>
        public string Replaced => FileStore.Combine(Path, "Intake Replaced");

        /// <summary>Changes Intake, one packager at a time.</summary>
        internal void ChangeIntake(Action work) => PackageLock.Wait(Intake, work);

        /// <summary>The folder where a package is made and tested, before it is published.</summary>
        public string GetGenerated(string type, string name) => GetHome("Generated", type, name);

        /// <summary>The folder with the published versions of a package.</summary>
        public string GetBuilt(string type, string name) => GetHome("Built", type, name);

        /// <summary>
        /// Finds the type of a package by its name, so nobody has to type it. The same name can be there under two
        /// types, and then the type is needed.
        /// </summary>
        /// <param name="find">GetGenerated or GetBuilt.</param>
        /// <param name="name">The package's name.</param>
        /// <param name="type">Empty to look under every type.</param>
        public string FindType(Func<string, string, string> find, string name, string type)
        {
            // Also keeps a path out of the name.
            if (!PackageName.IsValid(name)) { throw new PackageException("This is not a package name: " + name); }
            string[] found = Types.Where(entry => type.Length == 0
                || entry.Equals(type, StringComparison.OrdinalIgnoreCase))
                .Where(entry => FileStore.FolderExists(find(entry, name))).ToArray();
            if (found.Length == 1) { return found[0]; }
            throw new PackageException(found.Length == 0 ? "There is no package " + name + " there."
                : name + " is there more than once. Say which with --type: " + string.Join(", ", found));
        }

        private string GetHome(string area, string type, string name)
        {
            string known = Types.FirstOrDefault(entry => entry.Equals(type, StringComparison.OrdinalIgnoreCase));
            if (known == null)
            {
                throw new PackageException("The type must be one of: " + string.Join(", ", Types));
            }
            return string.Join(System.IO.Path.DirectorySeparatorChar.ToString(), Path, area, known, name);
        }

        /// <summary>The settings that everybody who uses this folder shares.</summary>
        internal JObject ReadSettings() => JObject.Parse(FileStore.ReadText(FileStore.Combine(Path, MarkerName)));

        /// <summary>Changes them, one packager at a time, so nobody's change gets lost.</summary>
        internal void ChangeSettings(Action<JObject> change)
        {
            string file = FileStore.Combine(Path, MarkerName);
            PackageLock.Wait(file, () =>
            {
                JObject settings = ReadSettings();
                change(settings);
                FileStore.WriteText(file, settings.ToString());
            });
        }

        private static void CheckToolVersion(string marker)
        {
            string minimum = (string)JObject.Parse(FileStore.ReadText(marker))["minimumToolVersion"];
            if (Version.TryParse(minimum, out Version needed) && needed > ToolInfo.Version)
            {
                throw new PackageException("A newer version of this tool uses this Packages folder. Update to "
                    + minimum + " or later.");
            }
        }
    }
}
