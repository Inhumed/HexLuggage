using System;
using System.IO;
using Packaging.Packages;
using Packaging.Plugins;

namespace Packaging.Preparer
{
    /// <summary>The plugin's program.</summary>
    internal static class Program
    {
        private static int Main()
        {
            var pages = new PreparerPages(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Rules"),
                new UserSettings(UserSettings.DefaultFolder).Prepared, new InstallerFiles(), Console.Error.WriteLine);
            return PluginProgram.Run(pages.Answer);
        }
    }
}
