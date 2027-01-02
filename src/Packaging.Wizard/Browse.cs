using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Packaging.Wizard
{
    /// <summary>Windows' own dialogs to pick a file or folder. Each one puts the choice in a text box.</summary>
    internal static class Browse
    {
        private const string Installers = "Installers (*.msi;*.exe)|*.msi;*.exe|All files (*.*)|*.*";

        public static void ForInstaller(TextBox box)
        {
            Pick(box, "Choose an installer", Installers);
        }

        /// <summary>Returns the full paths, or an empty list when nothing was picked.</summary>
        public static IReadOnlyList<string> ForInstallers(bool onlyOne = false)
        {
            var picker = new OpenFileDialog
            {
                Title = onlyOne ? "Choose an installer" : "Choose installers", Filter = Installers,
                Multiselect = !onlyOne
            };
            return picker.ShowDialog() == true ? picker.FileNames : new string[0];
        }

        /// <summary>Returns the full path, or null when nothing was picked.</summary>
        public static string ForScript()
        {
            var picker = new OpenFileDialog
            {
                Title = "Choose a script", Filter = "PowerShell scripts (*.ps1)|*.ps1"
            };
            return picker.ShowDialog() == true ? picker.FileName : null;
        }

        public static void ForText(TextBox box) => Pick(box, "Choose a text file", "All files (*.*)|*.*");

        public static void ForAnyFile(TextBox box, string title) => Pick(box, title, "All files (*.*)|*.*");

        public static void ForSevenZip(TextBox box)
        {
            Pick(box, "Choose 7z.exe", "7-Zip (7z.exe)|7z.exe");
        }

        public static void ForFile(TextBox box, string title, IEnumerable<string> extensions)
        {
            string patterns = string.Join(";", extensions.Select(extension => "*" + extension));
            Pick(box, title, patterns + "|" + patterns);
        }

        private const string Choices = "Choices for a package (*.json)|*.json";

        /// <summary>Returns the file with exported choices, or null when nothing was picked.</summary>
        public static string ForChoices()
        {
            var picker = new OpenFileDialog { Title = "Choose the file with the choices", Filter = Choices };
            return picker.ShowDialog() == true ? picker.FileName : null;
        }

        /// <summary>Returns where to save the choices, or null. Windows asks before it replaces a file.</summary>
        public static string ForNewChoices(string name)
        {
            var picker = new SaveFileDialog
            {
                Title = "Save the choices", Filter = Choices, FileName = name + ".json", AddExtension = true
            };
            return picker.ShowDialog() == true ? picker.FileName : null;
        }

        /// <summary>Returns where to save a table, or null. Windows asks before it replaces a file.</summary>
        public static string ForNewTable(string name)
        {
            string allowed = string.Concat(name.Split(Path.GetInvalidFileNameChars()));
            var picker = new SaveFileDialog
            {
                Title = "Save the table", Filter = "Table for Excel (*.csv)|*.csv", FileName = allowed + ".csv",
                AddExtension = true
            };
            return picker.ShowDialog() == true ? picker.FileName : null;
        }

        /// <summary>Returns false when nothing was picked.</summary>
        public static bool ForFolder(TextBox box)
        {
            string folder = ForFolder(box.Text);
            if (folder == null) { return false; }
            box.Text = folder;
            return true;
        }

        /// <param name="start">The folder to start in. It may be empty or gone.</param>
        /// <returns>The full path, or null when nothing was picked.</returns>
        public static string ForFolder(string start)
        {
            return FolderPicker.Pick("Choose a folder", Directory.Exists(start) ? start : null);
        }

        private static void Pick(TextBox box, string title, string filter)
        {
            var picker = new OpenFileDialog { Title = title, Filter = filter };
            if (picker.ShowDialog() == true) { box.Text = picker.FileName; }
        }
    }
}
