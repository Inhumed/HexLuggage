using System.Collections.Generic;
using System.Linq;

namespace Packaging.InstallChanges
{
    /// <summary>Fills the script that comes with the plugin. A person reads it before a package gets it.</summary>
    internal static class CleaningScript
    {
        public static string Fill(string template, Leftovers left)
        {
            // Nobody knows what an installer writes into a name, so each one becomes a plain text in single quotes.
            string Quote(string text) => "'" + text.Replace("'", "''") + "'";
            string List(IEnumerable<string> items) => string.Join(",\r\n    ", items);
            return template
                .Replace("'{folder}'", List(left.Folders.Select(folder => "(Join-Path ${env:" + folder.Key + "} "
                    + Quote(folder.Value) + ")")))
                .Replace("'{key}'", List(left.Keys.Select(key => Quote(@"HKLM:\" + key))))
                .Replace("'{service}'", List(left.Services.Select(Quote)))
                .Replace("'{task}'", List(left.Tasks.Select(task => Quote(@"\" + task))));
        }

        /// <summary>A line break or a typographic quote would end the text. Then the script isn't made.</summary>
        public static bool IsSafe(Leftovers left)
        {
            return left.Folders.Select(folder => folder.Value).Concat(left.Keys).Concat(left.Services)
                .Concat(left.Tasks).All(text => text.All(sign => !char.IsControl(sign)
                    && (sign < '\u2018' || sign > '\u201F') && !"*?[]`".Contains(sign)));
        }
    }
}
