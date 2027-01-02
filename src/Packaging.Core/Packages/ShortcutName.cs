using System.Text.RegularExpressions;

namespace Packaging.Packages
{
    /// <summary>The name of a desktop shortcut, which is also the name of its file.</summary>
    public static class ShortcutName
    {
        private const int LongestName = 100;

        /// <summary>The app's name without its version and without what a file name can't have.</summary>
        public static string Suggest(string appName)
        {
            return Regex.Replace(PackageName.RemoveVersion(appName), "[\\\\/:*?\"<>|\\x00-\\x1F]", "").Trim();
        }

        /// <summary>Says how to fix a name that Windows doesn't allow, or returns an empty text.</summary>
        public static string GetProblem(string name)
        {
            if (name.Trim().Length == 0) { return "Enter a name for the shortcut."; }
            if (Regex.IsMatch(name, "[\\\\/:*?\"<>|\\x00-\\x1F]"))
            {
                return "Windows doesn't allow \\ / : * ? \" < > | in a shortcut's name.";
            }
            // Windows keeps these names for devices, also with an extension after them.
            if (Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM\d|LPT\d)\s*(\.|$)", RegexOptions.IgnoreCase))
            {
                return "Windows keeps this name for itself. Choose another one.";
            }
            if (Regex.IsMatch(name, @"\.lnk$", RegexOptions.IgnoreCase))
            {
                return "Leave out .lnk. The package adds it.";
            }
            return name.Length > LongestName ? "Use " + LongestName + " characters or fewer." : "";
        }
    }
}
