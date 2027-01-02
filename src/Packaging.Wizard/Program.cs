using System;
using System.IO;
using System.Linq;
using System.Windows;
using Packaging.Packages;
using Packaging.Plugins;

namespace Packaging.Wizard
{
    /// <summary>
    /// Opens the wizard. Returns 0 when done or cancelled, 1 when finished with problems and 2 when the last package
    /// failed.
    /// </summary>
    internal static class Program
    {
        private const int CouldNotRun = 2;
        private const string NoPlugins = "--no-plugins";

        /// <param name="arguments">
        /// Optional: an installer to start with, --home with another folder for the settings and logs, and --no-plugins
        /// when a plugin is in the way.
        /// </param>
        [STAThread]
        private static int Main(string[] arguments)
        {
            ToolLog log = null;
            try
            {
                bool usesPlugins = !arguments.Contains(NoPlugins);
                arguments = arguments.Where(word => word != NoPlugins).ToArray();
                int option = Array.IndexOf(arguments, "--home");
                string home = option >= 0 && option + 1 < arguments.Length
                    ? Path.GetFullPath(arguments[option + 1]) : UserSettings.DefaultFolder;
                string installer = arguments.Where(
                    (word, index) => option < 0 || (index != option && index != option + 1)).FirstOrDefault() ?? "";

                log = new ToolLog(Path.Combine(home, "Logs"), "wizard", "wizard");
                log.Write("Info", string.Format("Start: wizard {0}, Windows {1}", ToolInfo.Version,
                    Environment.OSVersion.Version));
                var settings = new UserSettings(home);
                using (var window = new PackageWindow(log, settings, AppDomain.CurrentDomain.BaseDirectory, installer,
                    usesPlugins ? new PluginStore(PluginStore.DefaultFolder) : null))
                {
                    int code = window.Run(ReadTheme(settings));
                    log.End(code);
                    return code;
                }
            }
            catch (Exception error)
            {
                log?.Write("Error", error.ToString());
                log?.End(CouldNotRun);
                // A standard message box, because there is no window to show the error in.
                MessageBox.Show("Error: " + error.GetBaseException().Message, "Packager couldn't open",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return CouldNotRun;
            }
            finally
            {
                log?.Dispose();
            }
        }

        private static string ReadTheme(UserSettings settings)
        {
            // The first page reports a damaged settings file, with a way to repair it.
            try { return settings.GetTheme(); }
            catch (PackageException) { return "System"; }
        }
    }
}
