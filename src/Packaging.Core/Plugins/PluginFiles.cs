using System;
using System.Security.Cryptography;
using System.Text;

namespace Packaging.Plugins
{
    /// <summary>For a plugin that is a C# program: names for its own files.</summary>
    public static class PluginFiles
    {
        /// <summary>A short name for a folder, whose path can't be the name of a file.</summary>
        public static string GetShortName(string path)
        {
            using (SHA256 hash = SHA256.Create())
            {
                byte[] sum = hash.ComputeHash(Encoding.UTF8.GetBytes(path.TrimEnd('\\').ToLowerInvariant()));
                return BitConverter.ToString(sum, 0, 8).Replace("-", "");
            }
        }
    }
}
