using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Packaging.Files;

namespace Packaging.Packages
{
    /// <summary>
    /// Folders that a plugin made for Intake. Each holds a second copy of a whole download, so it goes away once it is
    /// in Intake. A small file beside the folder tells that we made it, and nothing without that file is ever deleted.
    /// </summary>
    public sealed class PreparedFolders
    {
        private const string MarkEnding = ".prepared";
        private const int DaysToKeep = 1;

        private readonly string root;

        /// <param name="root">Where they are. The caller decides, so tests never touch the real one.</param>
        public PreparedFolders(string root) => this.root = root;

        /// <summary>Gives the path for a new one.</summary>
        public string Create()
        {
            string name = Guid.NewGuid().ToString("N").Substring(0, 8);
            FileStore.CreateFolder(root);
            // The mark comes first. Otherwise an interrupted run would leave a folder that nobody may delete.
            FileStore.WriteText(FileStore.Combine(root, name + MarkEnding),
                "The folder " + name + " is a copy for Intake. The tool deletes it, and it can be deleted by hand.");
            string folder = FileStore.Combine(root, name);
            FileStore.CreateFolder(folder);
            return folder;
        }

        /// <summary>Deletes the one that this path is in. Does nothing when the path is somewhere else.</summary>
        /// <returns>What could not be deleted and why, or an empty text.</returns>
        public string Delete(string path)
        {
            string start = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            string full = Path.GetFullPath(path);
            if (!full.StartsWith(start, StringComparison.OrdinalIgnoreCase)) { return ""; }
            string name = full.Substring(start.Length).Split('\\')[0];
            return name.Length > 0 && FileStore.FileExists(GetMark(name)) ? DeleteMarked(name) : "";
        }

        /// <summary>Deletes those that nobody copied to Intake within a day.</summary>
        /// <returns>What could not be deleted and why.</returns>
        public IReadOnlyList<string> DeleteOld()
        {
            if (!FileStore.FolderExists(root)) { return new string[0]; }
            return FileStore.ListFilesIn(root)
                .Where(file => file.EndsWith(MarkEnding, StringComparison.OrdinalIgnoreCase)
                    && FileStore.GetTime(FileStore.Combine(root, file)) < DateTime.Now.AddDays(-DaysToKeep))
                .Select(file => DeleteMarked(file.Substring(0, file.Length - MarkEnding.Length)))
                .Where(problem => problem.Length > 0).ToList();
        }

        private string GetMark(string name) => FileStore.Combine(root, name + MarkEnding);

        private string DeleteMarked(string name)
        {
            string folder = FileStore.Combine(root, name);
            try
            {
                FileStore.DeleteFolder(folder);
                FileStore.DeleteFile(GetMark(name));
                return "";
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                // The mark is still there, so the next try can finish it.
                return "The prepared copy " + LongPath.Shorten(folder) + " could not be deleted. "
                    + LongPath.ShortenAll(error.Message);
            }
        }
    }
}
