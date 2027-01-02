using System;
using System.Collections.Generic;
using System.Linq;

namespace Packaging.InstallChanges
{
    /// <summary>One file, folder, key or value that is new or different.</summary>
    internal sealed class Change
    {
        public const string New = "New";
        public const string Changed = "Changed";
        public const string Gone = "Gone";

        /// <summary>New, Changed or Gone.</summary>
        public string How { get; set; } = "";
        public bool IsRegistry { get; set; }
        /// <summary>A folder, or a whole key.</summary>
        public bool IsFolder { get; set; }
        /// <summary>The path of the file or the key.</summary>
        public string Path { get; set; } = "";
        /// <summary>The name of a value in a key. Empty for anything else.</summary>
        public string Name { get; set; } = "";
        /// <summary>What is in it now, or was in it.</summary>
        public string Text { get; set; } = "";
        /// <summary>Still there, or still different, after the uninstall.</summary>
        public bool IsLeft { get; set; }

        /// <summary>What is different, without the names in the third list.</summary>
        public static IEnumerable<Change> List(Look before, Look after, ISet<string> own)
        {
            return List(before.Files, after.Files, false, own)
                .Concat(List(before.Registry, after.Registry, true, own));
        }

        /// <summary>The names of everything that is different. Windows did it when nothing else ran.</summary>
        public static HashSet<string> ListNames(Look before, Look after)
        {
            return new HashSet<string>(Compare(before.Files, after.Files).Concat(Compare(before.Registry,
                after.Registry)), StringComparer.OrdinalIgnoreCase);
        }

        private static IEnumerable<Change> List(Dictionary<string, string> before, Dictionary<string, string> after,
            bool isRegistry, ISet<string> own)
        {
            foreach (string name in Compare(before, after).Where(name => !own.Contains(name)))
            {
                bool was = before.TryGetValue(name, out string old), isThere = after.TryGetValue(name, out string now);
                string[] parts = isRegistry ? Look.SplitName(name) : new[] { name, "" };
                string text = isThere ? now : old;
                bool isFolder = text == Look.Folder && !isRegistry || isRegistry && parts[1].Length == 0;
                yield return new Change
                {
                    How = !was ? New : isThere ? Changed : Gone, IsRegistry = isRegistry, IsFolder = isFolder,
                    Path = parts[0], Name = parts[1], Text = isFolder ? "" : text
                };
            }
        }

        private static IEnumerable<string> Compare(Dictionary<string, string> before, Dictionary<string, string> after)
        {
            return after.Where(entry => !before.TryGetValue(entry.Key, out string old) || old != entry.Value)
                .Select(entry => entry.Key).Concat(before.Keys.Where(name => !after.ContainsKey(name)))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase);
        }
    }
}
