using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Packaging.Files;

namespace Packaging.InstallChanges
{
    /// <summary>All files and registry values at one moment, without what Windows changes all the time.</summary>
    internal sealed class Look
    {
        public const string Folder = "<folder>";
        public const string Key = "<key>";
        private const char Separator = '\0';
        private const int LongestValue = 300;

        /// <summary>For each path, its size and time, or that it is a folder.</summary>
        public Dictionary<string, string> Files { get; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>For each value, what is in it. See MakeName.</summary>
        public Dictionary<string, string> Registry { get; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Folders and keys that could not be read.</summary>
        public List<string> Unreadable { get; } = new List<string>();

        public static Look Take()
        {
            var look = new Look();
            string drive = Path.GetPathRoot(Environment.SystemDirectory);
            look.ReadFolder(drive, path => LeftOut.IsFile(path.Substring(drive.Length)));
            using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (RegistryKey users = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64))
            {
                foreach (string name in LeftOut.MachineKeys) { look.ReadKey(machine, name, @"HKLM\" + name); }
                foreach (string name in users.GetSubKeyNames().Where(name => !LeftOut.IsUser(name)))
                {
                    look.ReadKey(users, name, @"HKU\" + name);
                }
            }
            return look;
        }

        /// <summary>One name for a value of a key. An empty value name stands for the key itself.</summary>
        public static string MakeName(string key, string value) => value.Length == 0 ? key : key + Separator + value;

        /// <summary>The key and the value. The value is empty for the key itself.</summary>
        public static string[] SplitName(string name)
        {
            int at = name.IndexOf(Separator);
            return at < 0 ? new[] { name, "" } : new[] { name.Substring(0, at), name.Substring(at + 1) };
        }

        internal void ReadFolder(string folder, Func<string, bool> isLeftOut)
        {
            // A list and no recursion, because folders can be very deep.
            var open = new Stack<string>(new[] { folder });
            while (open.Count > 0)
            {
                string current = open.Pop();
                FileSystemInfo[] entries;
                try { entries = new DirectoryInfo(LongPath.Extend(current)).GetFileSystemInfos(); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    Unreadable.Add(current);
                    continue;
                }
                foreach (FileSystemInfo entry in entries)
                {
                    string path = Path.Combine(current, entry.Name);
                    if (isLeftOut(path)) { continue; }
                    bool isFolder = entry.Attributes.HasFlag(FileAttributes.Directory);
                    Files[path] = isFolder ? Folder
                        : ((FileInfo)entry).Length + " bytes, " + entry.LastWriteTimeUtc.ToString("s");
                    // A link to another folder would show its files twice, or never end.
                    if (isFolder && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) { open.Push(path); }
                }
            }
        }

        internal void ReadKey(RegistryKey parent, string name, string path)
        {
            if (LeftOut.IsKey(path)) { return; }
            try
            {
                using (RegistryKey key = parent.OpenSubKey(name))
                {
                    if (key == null) { return; }
                    Registry[path] = Key;
                    foreach (string value in key.GetValueNames())
                    {
                        object data = key.GetValue(value, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        // Windows shows the value without a name like this, too.
                        Registry[MakeName(path, value.Length == 0 ? "(Default)" : value)] = Describe(data);
                    }
                    foreach (string inner in key.GetSubKeyNames()) { ReadKey(key, inner, path + @"\" + inner); }
                }
            }
            catch (Exception error) when (error is SecurityException || error is UnauthorizedAccessException
                || error is IOException)
            {
                Unreadable.Add(path);
            }
        }

        internal static string Describe(object data)
        {
            string text = data is byte[] bytes ? bytes.Length + " bytes " + BitConverter.ToString(bytes)
                : data is string[] lines ? string.Join(" | ", lines) : Convert.ToString(data);
            if (text.Length <= LongestValue) { return text; }
            // Two long texts can start the same way.
            using (SHA256 hash = SHA256.Create())
            {
                byte[] sum = hash.ComputeHash(Encoding.UTF8.GetBytes(text));
                return text.Substring(0, LongestValue) + "... (" + text.Length + " characters, "
                    + BitConverter.ToString(sum, 0, 8).Replace("-", "") + ")";
            }
        }
    }
}
