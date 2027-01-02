using System.Text.RegularExpressions;

namespace Packaging.Packages
{
    /// <summary>The folder on the PC for a program that has no installer.</summary>
    public static class ProgramFolder
    {
        public const string Start = @"%ProgramFiles%\";

        /// <summary>A folder with the app's name, or an empty text when the name gives none.</summary>
        public static string Suggest(string appName)
        {
            string name = Regex.Replace(PackageName.RemoveVersion(appName), "[\\\\/:*?\"<>|%\u0000-\u001f]+", " ");
            name = Regex.Replace(name, @"\s+", " ").Trim(' ', '.');
            return name.Length == 0 ? "" : Start + name;
        }

        /// <summary>Says how to fix the folder, or returns an empty text.</summary>
        public static string GetProblem(string folder)
        {
            // The wrapper uses the same rule. Only administrators can write there, so nobody else can change a
            // program that others start.
            return Regex.IsMatch(folder, @"^%ProgramFiles%(\\[^\\/:*?""<>|%]*[^\\/:*?""<>|%. ])+$",
                RegexOptions.IgnoreCase) ? ""
                : "Use a folder in Program Files, such as " + Start + "Sample App.";
        }
    }
}
