using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;

namespace Packaging.Packages
{
    /// <summary>
    /// One new installer that went into Intake, and the older ones that made room for it. It has a folder of its own
    /// with the older ones, and a file that says where everything was. So it can be put back, also much later.
    /// </summary>
    public sealed class IntakeSwap
    {
        private const string RecordName = "Swap.json";
        private const string OldName = "Old";
        private const string NewName = "New";

        private readonly PackagesFolder packages;
        private readonly string folder;
        private readonly JObject record;

        private IntakeSwap(PackagesFolder packages, string folder, JObject record)
        {
            this.packages = packages;
            this.folder = folder;
            this.record = record;
        }

        /// <summary>The name of its folder, which starts with the date and time.</summary>
        public string Id => Path.GetFileName(folder);
        /// <summary>The packages that the installer is for, each as Type\Name.</summary>
        public IReadOnlyList<string> Packages => record["packages"].Values<string>().ToList();
        public string By => (string)record["by"];
        /// <summary>The new file or folder, as a path inside Intake.</summary>
        public string Added => (string)record["added"];
        /// <summary>The older files and folders, as paths inside Intake.</summary>
        public IReadOnlyList<string> Old => record["old"].Values<string>().ToList();

        // Everybody can change the file, so it must not lead to files outside these folders.
        private bool IsValid => record["packages"] is JArray && record["old"] is JArray && Added != null && By != null
            && Old.Concat(new[] { Added }).All(name => !Path.IsPathRooted(name)
                && !name.Split('\\', '/').Any(part => part.Trim(' ', '.').Length == 0));

        private bool IsPutBack => (bool?)record["isPutBack"] ?? false;

        /// <summary>Finds a swap by its own name, or the last one of a package. Null when there is none.</summary>
        public static IntakeSwap Find(IReadOnlyList<IntakeSwap> all, string name)
        {
            bool IsName(string text) => text.Equals(name, StringComparison.OrdinalIgnoreCase);
            return all.FirstOrDefault(swap => IsName(swap.Id))
                ?? all.FirstOrDefault(swap => swap.Packages.Any(key => IsName(key) || IsName(Path.GetFileName(key))));
        }

        /// <summary>The swaps that can be put back, the last one first. Passes over folders that are no swap.</summary>
        /// <param name="packages">The Packages folder.</param>
        /// <param name="problems">Gets a message for each swap that can't be read. The others still can be.</param>
        public static IReadOnlyList<IntakeSwap> List(PackagesFolder packages, ICollection<string> problems)
        {
            var found = new List<IntakeSwap>();
            foreach (string name in FileStore.ListFolders(packages.Replaced))
            {
                string folder = FileStore.Combine(packages.Replaced, name);
                string file = FileStore.Combine(folder, RecordName);
                if (!FileStore.FileExists(file)) { continue; }
                IntakeSwap swap = null;
                try { swap = new IntakeSwap(packages, folder, JObject.Parse(FileStore.ReadText(file))); }
                catch (JsonException) { }
                if (swap == null || !swap.IsValid)
                {
                    problems.Add("This file is damaged. Move the installers in its folder back by hand: " + file);
                    continue;
                }
                found.Add(swap);
            }
            return found.Where(swap => !swap.IsPutBack).Reverse().ToList();
        }

        /// <summary>Moves the old installers out and copies the new one in. If that fails, all is as before.</summary>
        /// <param name="packages">The Packages folder.</param>
        /// <param name="users">The packages that the installer is for.</param>
        /// <param name="source">The new file or folder. It stays where it is.</param>
        /// <param name="added">Where it goes, inside Intake.</param>
        /// <param name="old">What makes room for it, inside Intake.</param>
        internal static IntakeSwap Make(PackagesFolder packages, IReadOnlyList<SavedPackage> users, string source,
            string added, IReadOnlyList<string> old)
        {
            var swap = new IntakeSwap(packages, GetNewFolder(packages, users[0].Name), new JObject
            {
                ["schemaVersion"] = 1, ["by"] = Environment.UserName,
                ["packages"] = new JArray(users.Select(user => user.Type + "\\" + user.Name)),
                ["added"] = added, ["old"] = new JArray(old)
            });
            // Written first, so a crash halfway can be put back too.
            swap.Save();
            try
            {
                swap.MoveAll(old, packages.Intake, swap.GetPlace(OldName));
                string target = FileStore.Combine(packages.Intake, added);
                ThrowIfThere(target);
                Copy(source, target);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException
                || error is PackageException)
            {
                swap.MoveAll(old, swap.GetPlace(OldName), packages.Intake);
                FileStore.DeleteFolder(swap.folder);
                throw;
            }
            return swap;
        }

        /// <summary>
        /// Puts the old installers back in Intake. The new one goes to this swap's folder, because its original may be
        /// gone by now.
        /// </summary>
        public void PutBack()
        {
            packages.ChangeIntake(() =>
            {
                string[] added = { Added };
                MoveAll(added, packages.Intake, GetPlace(NewName));
                try { MoveAll(Old, GetPlace(OldName), packages.Intake); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException
                    || error is PackageException)
                {
                    MoveAll(added, GetPlace(NewName), packages.Intake);
                    throw;
                }
                record["isPutBack"] = true;
                Save();
            });
        }

        /// <summary>Copies a file or a folder. Leaves nothing behind when that fails.</summary>
        internal static void Copy(string source, string target)
        {
            bool isFolder = FileStore.FolderExists(source);
            try
            {
                if (isFolder) { FileStore.CopyFolder(source, target); }
                else { FileStore.CopyFile(source, target); }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                if (isFolder) { FileStore.DeleteFolder(target); }
                else if (FileStore.FileExists(target)) { FileStore.DeleteFile(target); }
                throw;
            }
        }

        internal static void ThrowIfThere(string path)
        {
            if (!FileStore.FileExists(path) && !FileStore.FolderExists(path)) { return; }
            throw new PackageException("Intake already has " + Path.GetFileName(path) + ". Nothing was changed. Rename "
                + "or move that one first: " + path);
        }

        /// <summary>Moves all of them, or none. Passes over what isn't there, so a broken swap can be undone.</summary>
        private void MoveAll(IEnumerable<string> names, string from, string to)
        {
            string[] there = names.Where(name => IsThere(from, name)).ToArray();
            string taken = there.FirstOrDefault(name => IsThere(to, name));
            if (taken != null) { ThrowIfThere(FileStore.Combine(to, taken)); }
            var moved = new List<string>();
            try
            {
                foreach (string name in there)
                {
                    Move(from, to, name);
                    moved.Add(name);
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                foreach (string name in moved) { Move(to, from, name); }
                throw;
            }
        }

        private static void Move(string from, string to, string name)
        {
            string source = FileStore.Combine(from, name);
            string target = FileStore.Combine(to, name);
            FileStore.CreateFolder(Path.GetDirectoryName(target));
            if (FileStore.FolderExists(source)) { FileStore.MoveFolder(source, target); }
            else { FileStore.MoveFile(source, target); }
            string home = Path.GetDirectoryName(source);
            if (home.Length > from.Length && FileStore.IsEmptyFolder(home)) { FileStore.DeleteFolder(home); }
        }

        private static bool IsThere(string folder, string name)
        {
            string path = FileStore.Combine(folder, name);
            return FileStore.FileExists(path) || FileStore.FolderExists(path);
        }

        private static string GetNewFolder(PackagesFolder packages, string name)
        {
            string start = DateTime.Now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture) + " " + name;
            string folder = FileStore.Combine(packages.Replaced, start);
            for (int number = 2; FileStore.FolderExists(folder); number++)
            {
                folder = FileStore.Combine(packages.Replaced, start + " " + number);
            }
            return folder;
        }

        private string GetPlace(string name) => FileStore.Combine(folder, name);

        private void Save() => FileStore.WriteText(GetPlace(RecordName), record.ToString());
    }
}
