using System.Text.RegularExpressions;

namespace Packaging.Plugins
{
    /// <summary>Compares the names of products, which each source writes in its own way.</summary>
    public static class ProductName
    {
        /// <summary>Takes out what isn't part of a name: 'Sample 8.9 (64-bit x64)' becomes Sample.</summary>
        public static string Shorten(string app)
        {
            string text = Regex.Replace(app, @"\([^)]*\)|\[[^\]]*\]", " ");
            text = Regex.Replace(text, @"(?<!\S)(v?\d+(\.\d+)+|x64|x86|64-bit|32-bit|en-us)(?!\S)", " ",
                RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"[\s\u00ae\u2122]+", " ").Trim(' ', '-', ',');
            // Until nothing changes, so that a name that was shortened before stays the same.
            return text.Length == 0 || text == app ? app : Shorten(text);
        }

        /// <summary>Makes Notepad++, notepad_plus_plus and notepad-plus-plus the same.</summary>
        public static string Simplify(string name)
        {
            string spelled = name.ToLowerInvariant().Replace("+", "plus").Replace("#", "sharp");
            return Regex.Replace(spelled, @"[^\p{L}\p{N}]", "");
        }
    }
}
