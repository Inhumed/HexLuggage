using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.VersionCheck
{
    /// <summary>The plugin's program: links packages to winget, asks it for versions and shows them.</summary>
    internal static class Program
    {
        private static int Main()
        {
            return PluginProgram.Run((question, progress) =>
                Answer(question, new WingetSource(Console.Error.WriteLine), Console.Error.WriteLine, progress));
        }

        /// <summary>One question, and its last answer.</summary>
        internal static JObject Answer(JObject question, WingetSource source, Action<string> log,
            Action<string> progress)
        {
            Dictionary<string, string> answers = ((JObject)question["answers"]).Properties()
                .ToDictionary(entry => entry.Name, entry => (string)entry.Value);
            var state = question["state"] as JObject;
            IReadOnlyList<OurPackage> packages = OurPackage.List((JArray)question["packages"]);
            var action = (string)question["action"];
            try
            {
                switch (action)
                {
                    case "check": return new CheckPages(source, log).Answer(packages, state, progress);
                    case "show": return ResultPage.Show(packages, (JArray)question["data"]);
                    default:
                        return new LinkPages(source, log).Answer(packages, action == "linkSelected", state, answers,
                            progress);
                }
            }
            catch (IOException error)
            {
                log("Error: " + error);
                return PluginPages.Finish("error", "winget could not be asked", error.Message + " Nothing was saved.",
                    "Check that winget works on this PC: the command winget search notepad in Terminal has to show a "
                    + "list. Then start again.");
            }
        }
    }
}
