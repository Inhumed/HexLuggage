using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Installers;

namespace Packaging.Packages
{
    /// <summary>How a package is used. The names are also in Definition.json and Record.json.</summary>
    public enum PackageUse
    {
        /// <summary>BMC and Intune start our wrapper, which runs the installer.</summary>
        Wrapper,
        /// <summary>BMC and Intune start what the packager made. We add nothing to the files.</summary>
        Plain,
        /// <summary>A program that packagers use themselves. It is never deployed.</summary>
        Tool
    }

    /// <summary>Files that go into a package exactly as they are, without the wrapper.</summary>
    public sealed class PlainSource
    {
        private PlainSource() { }

        /// <summary>The folder that holds the files.</summary>
        public string Folder { get; private set; }
        /// <summary>The files, as paths inside the folder.</summary>
        public IReadOnlyList<string> Files { get; private set; }
        /// <summary>The only file, or the only program at the top of the folder. Null when there are more.</summary>
        public InstallerInfo Main { get; private set; }
        public Finding AppName { get; private set; }
        public Finding Version => Main?.Version ?? Finding.Missing;
        public string SuggestedName => PackageName.Suggest(Main?.Publisher.Value ?? "", AppName.Value);

        /// <summary>Reads a file or a folder. Nothing in it is run.</summary>
        public static PlainSource Read(string path)
        {
            var source = new PlainSource();
            string title;
            if (FileStore.FolderExists(path))
            {
                source.Folder = path;
                source.Files = FileStore.ListFiles(path);
                title = Path.GetFileName(path.TrimEnd('\\', '/'));
                if (source.Files.Count == 0) { throw new PackageException("The folder is empty: " + path); }
            }
            else if (FileStore.FileExists(path))
            {
                source.Folder = Path.GetDirectoryName(LongPath.Shorten(LongPath.Extend(path)));
                source.Files = new[] { Path.GetFileName(path) };
                title = Path.GetFileNameWithoutExtension(path);
            }
            else { throw new PackageException("There is no such file or folder: " + path); }

            string main = FindMain(source.Files);
            if (main != null) { source.Main = InstallerReader.Read(FileStore.Combine(source.Folder, main)); }
            source.AppName = source.Main?.Name.Value.Length > 0 ? source.Main.Name
                : new Finding(title, Certainty.Suggested, "the name of the file or folder");
            return source;
        }

        private static string FindMain(IReadOnlyList<string> files)
        {
            if (files.Count == 1) { return files[0]; }
            string[] programs = files.Where(file => Path.GetFileName(file) == file
                && file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).ToArray();
            return programs.Length == 1 ? programs[0] : null;
        }
    }

    /// <summary>The hash of every file in a folder, and one hash for all of them together.</summary>
    internal static class FileHashes
    {
        /// <summary>Lists each file, with a backslash between folders, and its SHA-256.</summary>
        public static JObject Read(string folder)
        {
            var hashes = new JObject();
            foreach (string file in FileStore.ListFiles(folder))
            {
                hashes[PackageChecker.ToPackagePath(file)] = FileStore.GetHash(FileStore.Combine(folder, file));
            }
            return hashes;
        }

        /// <summary>What proves that a package is still the one that was recorded.</summary>
        public static string GetFingerprint(string package, PackageUse use)
        {
            if (use == PackageUse.Wrapper)
            {
                // It holds the hash of every other file.
                string settings = FileStore.Combine(package, PackageChecker.SettingsName);
                return FileStore.FileExists(settings) ? FileStore.GetHash(settings) : "";
            }
            return FileStore.FolderExists(package) ? GetFingerprint(Read(package)) : "";
        }

        /// <summary>The same for files without the wrapper, from the list of their hashes.</summary>
        public static string GetFingerprint(JObject hashes)
        {
            // Sorted by code, so every PC gives the same result. No file name can hold a line break.
            IEnumerable<string> lines = hashes.Properties()
                .OrderBy(entry => entry.Name.ToUpperInvariant(), StringComparer.Ordinal)
                .Select(entry => entry.Name.ToUpperInvariant() + "\n" + (string)entry.Value + "\n");
            return FileStore.GetTextHash(string.Concat(lines));
        }

        public static PackageUse ReadUse(JToken text)
        {
            return Enum.TryParse((string)text, out PackageUse use) ? use : PackageUse.Wrapper;
        }
    }
}
