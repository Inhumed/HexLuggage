using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Packaging.Preparer
{
    /// <summary>Names with * for any text, as in a folder window. Case doesn't matter.</summary>
    internal static class Pattern
    {
        public static bool Fits(string text, string pattern)
        {
            return Regex.IsMatch(text, "^" + Regex.Escape(pattern).Replace(@"\*", ".*") + "$",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);
        }

        public static bool FitsAny(string text, IEnumerable<string> patterns)
        {
            return patterns.Any(pattern => Fits(text, pattern));
        }
    }
}
