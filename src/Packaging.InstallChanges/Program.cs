using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using Packaging.Packages;
using Packaging.Plugins;

namespace Packaging.InstallChanges
{
    /// <summary>
    /// The plugin's program. It runs in three places: on the packager's PC for the tool, in Windows Sandbox to look and
    /// compare, and there as SYSTEM to run the package.
    /// </summary>
    internal static class Program
    {
        internal const string RunPackage = "run-package";

        private static int Main(string[] arguments)
        {
            if (arguments.Length == 0)
            {
                return PluginProgram.Run((question, progress) => Answer(question, new RealSandbox(),
                    AppDomain.CurrentDomain.BaseDirectory, Console.Error.WriteLine, progress));
            }
            const int couldNotRun = 2;
            try
            {
                if (arguments.Length == 5 && arguments[0] == RunPackage)
                {
                    SandboxPc.RunAsSystem(arguments[1], arguments[2], arguments[3] == "real", arguments[4]);
                    return 0;
                }
                if (arguments.Length == 3)
                {
                    SandboxWork.Do(arguments[0], arguments[1], arguments[2]);
                    return 0;
                }
                Console.Error.WriteLine("The packaging tool starts this program.");
            }
            catch (Exception error) { Console.Error.WriteLine("Error: " + error.Message); }
            return couldNotRun;
        }

        private sealed class RealSandbox : ISandbox
        {
            public string GetProblem() => SandboxRun.GetProblem();

            public string Run(JObject work, string packageFolder, bool hasNetwork, TimeSpan limit)
            {
                string own = AppDomain.CurrentDomain.BaseDirectory;
                return new SandboxRun(own, Path.Combine(UserSettings.DefaultFolder, "Sandbox")).RunProgram(
                    Path.Combine(own, "WatchInstall.exe"), work, packageFolder, hasNetwork, limit,
                    CancellationToken.None);
            }
        }

        /// <summary>One question, and its last answer.</summary>
        /// <param name="pluginFolder">The folder of the plugin, which has the script to fill.</param>
        internal static JObject Answer(JObject question, ISandbox sandbox, string pluginFolder, Action<string> log,
            Action<string> progress)
        {
            Dictionary<string, string> answers = ((JObject)question["answers"]).Properties()
                .ToDictionary(entry => entry.Name, entry => (string)entry.Value);
            string template = Path.Combine(pluginFolder, "Cleaning", "Remove-Leftovers.ps1");
            var pages = new ChangesPages(sandbox, (string)question["ownFolder"], template, log, progress);
            try
            {
                return pages.Answer((JObject)question["packages"][0], question["state"] as JObject, answers);
            }
            catch (Exception error) when (error is PackageException || error is IOException
                || error is UnauthorizedAccessException)
            {
                log("Error: " + error);
                return PluginPages.Finish("error", "There is no list of changes", error.Message, "Close the window of "
                    + "Windows Sandbox if it is still open, and try again. Nothing on this PC was changed.");
            }
        }
    }
}
