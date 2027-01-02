using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Plugins
{
    /// <summary>A plugin in a folder. It only runs when an administrator approved exactly these files.</summary>
    public sealed class Plugin
    {
        internal Plugin(string id, string folder)
        {
            Id = id;
            Folder = folder;
        }

        public string Id { get; }
        public string Folder { get; }
        /// <summary>What the plugin says about itself. Null when that can't be read.</summary>
        public PluginManifest Manifest { get; internal set; }
        /// <summary>Why it can't be used. Empty when it can.</summary>
        public string Problem { get; internal set; } = "";
        public string ApprovedBy { get; internal set; } = "";
        public DateTime ApprovedAt { get; internal set; }

        public string Name => Manifest?.Name ?? Id;

        /// <summary>Reads a plugin that nobody approved yet, such as one that is being written.</summary>
        public static Plugin Read(string folder)
        {
            string full = LongPath.Shorten(LongPath.Extend(folder));
            PluginManifest manifest = PluginManifest.Read(full);
            return new Plugin(manifest.Id, full) { Manifest = manifest };
        }

        /// <summary>One hash for all its files together. Any change gives another one.</summary>
        public string GetFingerprint() => FileHashes.GetFingerprint(Folder, PackageUse.Plain);
    }

    /// <summary>
    /// The approved plugins on this PC. Nothing is signed, so an administrator approves each version instead: that
    /// copies it to a folder only administrators can change, and writes down one hash for all of its files.
    /// </summary>
    public sealed class PluginStore
    {
        // Neither can be part of a plugin's id.
        private const string Incoming = "~new";
        private const string Outgoing = "~old";

        private readonly string root;

        /// <param name="root">The folder with the approved plugins. It doesn't have to be there.</param>
        /// <param name="guard">Checks who can change that folder.</param>
        public PluginStore(string root, FolderGuard guard = null)
        {
            this.root = root;
            Guard = guard ?? new FolderGuard();
        }

        /// <summary>Beside other programs, because users can't write there.</summary>
        public static string DefaultFolder => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Packager Plugins");

        public FolderGuard Guard { get; }

        /// <summary>Lists every plugin in the folder. One that can't be used says why.</summary>
        public IReadOnlyList<Plugin> List()
        {
            return FileStore.ListFolders(root).Where(PackageName.IsValid).Select(Check).ToList();
        }

        /// <summary>Finds a plugin and checks it again, because it may have changed since the list was made.</summary>
        public Plugin Open(string id)
        {
            string name = FileStore.ListFolders(root).Where(PackageName.IsValid).FirstOrDefault(entry =>
                entry.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (name == null) { throw new PackageException("There is no approved plugin " + id + " on this PC."); }
            Plugin plugin = Check(name);
            if (plugin.Problem.Length > 0) { throw new PackageException(plugin.Problem); }
            return plugin;
        }

        private Plugin Check(string id)
        {
            var plugin = new Plugin(id, FileStore.Combine(root, id));
            try
            {
                CheckRights(root);
                CheckRights(plugin.Folder);
                string record = GetRecordPath(id);
                if (!FileStore.FileExists(record)) { throw NotApproved(id); }
                CheckRights(record);
                ReadApproval(plugin, PluginJson.Parse(FileStore.ReadText(record), "The approval of " + id));
            }
            catch (Exception error) when (error is PackageException || error is IOException
                || error is UnauthorizedAccessException)
            {
                plugin.Problem = error.Message;
            }
            return plugin;
        }

        private static void ReadApproval(Plugin plugin, JObject approval)
        {
            // Only after this is anything else in the plugin's folder looked at.
            if ((string)approval["fingerprint"] != plugin.GetFingerprint())
            {
                throw new PackageException(plugin.Id + " changed after it was approved, so it is not used. An "
                    + "administrator has to approve it again.");
            }
            plugin.Manifest = PluginManifest.Read(plugin.Folder);
            bool isSame = plugin.Manifest.Id.Equals(plugin.Id, StringComparison.OrdinalIgnoreCase);
            if (!isSame) { throw NotApproved(plugin.Id); }
            plugin.ApprovedBy = (string)approval["approvedBy"] ?? "";
            if (DateTime.TryParse((string)approval["approvedAt"], System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out DateTime at))
            {
                plugin.ApprovedAt = at.ToLocalTime();
            }
        }

        /// <summary>
        /// Says when this PC has approved the same version with other files. Empty when not. One number for two
        /// contents would hide from people what they run.
        /// </summary>
        public string FindReusedVersion(Plugin plugin)
        {
            Plugin approved = List().FirstOrDefault(entry => entry.Problem.Length == 0
                && entry.Id.Equals(plugin.Id, StringComparison.OrdinalIgnoreCase));
            bool isReused = approved != null && approved.Manifest.Version == plugin.Manifest.Version
                && approved.GetFingerprint() != plugin.GetFingerprint();
            return !isReused ? "" : "This PC has approved version " + plugin.Manifest.Version + " with other files. A "
                + "changed file needs a new version number, so ask its maker what is different.";
        }

        /// <summary>Copies a plugin to this PC's folder and approves it. Replaces an earlier version.</summary>
        /// <param name="source">The folder with the plugin.</param>
        /// <param name="fingerprint">The hash of the files that the administrator looked at.</param>
        public Plugin Approve(string source, string fingerprint)
        {
            CheckAdministrator("approve");
            if (FileStore.FolderExists(root)) { CheckRights(root); }
            Guard.Protect(root);
            string id = Plugin.Read(source).Id;
            string stage = FileStore.Combine(root, id + Incoming);
            FileStore.DeleteFolder(stage);
            try
            {
                FileStore.CopyFolder(source, stage);
                // The copy is what counts. Somebody may have changed the source after it was looked at.
                Plugin copy = Plugin.Read(stage);
                if (copy.Id != id || !copy.GetFingerprint().Equals(fingerprint, StringComparison.OrdinalIgnoreCase))
                {
                    throw new PackageException("These are not the files that you looked at. Show the plugin again, and "
                        + "use the fingerprint that you see then.");
                }
                Replace(id, stage, copy);
            }
            finally
            {
                FileStore.DeleteFolder(stage);
            }
            return Open(id);
        }

        private void Replace(string id, string stage, Plugin copy)
        {
            string fingerprint = copy.GetFingerprint();
            TakeAway(id);
            FileStore.MoveFolder(stage, FileStore.Combine(root, id));
            Guard.GiveToAdministrators(FileStore.Combine(root, id));
            // Last, so that a plugin is only approved when all of it is there.
            FileStore.WriteText(GetRecordPath(id), new JObject
            {
                ["id"] = id, ["version"] = copy.Manifest.Version, ["fingerprint"] = fingerprint,
                ["approvedBy"] = Environment.UserName, ["approvedAt"] = DateTime.UtcNow.ToString("o")
            }.ToString());
            Guard.GiveToAdministrators(GetRecordPath(id));
        }

        /// <summary>Removes a plugin from this PC. What it saved with packages stays there.</summary>
        public void Remove(string id)
        {
            CheckAdministrator("remove");
            string name = FileStore.ListFolders(root).Where(PackageName.IsValid).FirstOrDefault(entry =>
                entry.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (name == null) { throw new PackageException("There is no plugin " + id + " on this PC."); }
            TakeAway(name);
        }

        private void TakeAway(string id)
        {
            string folder = FileStore.Combine(root, id);
            string old = FileStore.Combine(root, id + Outgoing);
            FileStore.DeleteFolder(old);
            if (FileStore.FolderExists(folder))
            {
                try
                {
                    // All of it or nothing: this fails while the plugin runs, and then nothing has changed.
                    FileStore.MoveFolder(folder, old);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    throw new PackageException(id + " is in use. Close every window of this tool on this PC and try "
                        + "again.", error);
                }
            }
            if (FileStore.FileExists(GetRecordPath(id))) { FileStore.DeleteFile(GetRecordPath(id)); }
            FileStore.DeleteFolder(old);
        }

        private string GetRecordPath(string id) => FileStore.Combine(root, id + ".json");

        private static PackageException NotApproved(string id)
        {
            return new PackageException("No administrator of this PC approved " + id + ".");
        }

        private void CheckAdministrator(string work)
        {
            if (Guard.IsAdministrator) { return; }
            throw new PackageException("Only an administrator can " + work + " a plugin. Open a Terminal with Run as "
                + "administrator and try again.");
        }

        private void CheckRights(string path)
        {
            string problem = Guard.GetProblem(path);
            if (problem.Length == 0) { return; }
            throw new PackageException("Plugins are not used, because more people than administrators can change their "
                + "folder: " + problem + ". Remove it and approve the plugins again. Path: " + path);
        }
    }
}
