using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.CveLookup
{
    /// <summary>The plugin's program. One question, and one answer.</summary>
    internal static class Program
    {
        private static int Main()
        {
            return PluginProgram.Run((question, progress) =>
                Answer(question, new CveSource(Console.Error.WriteLine), Console.Error.WriteLine, progress));
        }

        /// <summary>One question, and its last answer.</summary>
        internal static JObject Answer(JObject question, CveSource source, Action<string> log, Action<string> progress)
        {
            Dictionary<string, string> answers = ((JObject)question["answers"]).Properties()
                .ToDictionary(entry => entry.Name, entry => (string)entry.Value);
            var state = question["state"] as JObject;
            var packages = (JArray)question["packages"];
            var action = (string)question["action"];
            try
            {
                var library = new CveLibrary(source, new CveCache((string)question["ownFolder"]));
                return action == "lookup" ? new LookupPages(library, log).Answer(packages, state, progress)
                    : new LinkPages(library, log).Answer(packages, action == "linkSelected", state, answers, progress);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                log("Error: " + error);
                return PluginPages.Finish("error", "The list could not be asked", error.Message + " Nothing was saved.",
                    "Check the internet connection, and whether your company lets this PC reach services.nvd.nist.gov. "
                    + "Then start again.");
            }
        }
    }
}
