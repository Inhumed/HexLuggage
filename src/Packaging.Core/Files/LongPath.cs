using System;
using System.IO;

namespace Packaging.Files
{
    /// <summary>
    /// Lets .NET Framework open paths past 260 characters on any PC.
    /// </summary>
    /// <remarks>
    /// Windows only accepts a long path as it is when the PC's LongPathsEnabled setting and the program's manifest both
    /// allow it. The prefix skips that limit without either, so nothing on the packager's PC has to change.
    /// </remarks>
    public static class LongPath
    {
        private const string Prefix = @"\\?\";
        private const string SharePrefix = @"\\?\UNC\";

        /// <summary>Returns the full path with the prefix.</summary>
        public static string Extend(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) { throw new ArgumentException("A path is needed.", nameof(path)); }
            if (path.StartsWith(Prefix, StringComparison.Ordinal)) { return path; }

            string full = Path.GetFullPath(path);
            // Only Windows knows the prefix. The core's own tests also run elsewhere.
            if (Path.DirectorySeparatorChar != '\\') { return full; }
            if (full.StartsWith(@"\\", StringComparison.Ordinal)) { return SharePrefix + full.Substring(2); }
            return Prefix + full;
        }

        /// <summary>The same for every path in a message, because Windows' own messages repeat the prefix.</summary>
        public static string ShortenAll(string text) => text.Replace(SharePrefix, @"\\").Replace(Prefix, "");

        /// <summary>Returns the path as people write it, without the prefix.</summary>
        public static string Shorten(string path)
        {
            if (path == null) { return null; }
            if (path.StartsWith(SharePrefix, StringComparison.Ordinal))
            {
                return @"\\" + path.Substring(SharePrefix.Length);
            }
            return path.StartsWith(Prefix, StringComparison.Ordinal) ? path.Substring(Prefix.Length) : path;
        }
    }
}
