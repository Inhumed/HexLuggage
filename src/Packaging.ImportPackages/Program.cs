using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Packages;
using Packaging.Plugins;

namespace Packaging.ImportPackages
{
    /// <summary>The plugin's program. The tool starts it anew for each page.</summary>
    internal static class Program
    {
        private static int Main()
        {
            return PluginProgram.Run((question, progress) => Answer(question, Console.Error.WriteLine));
        }

        /// <summary>One question, and its answer.</summary>
        internal static JObject Answer(JObject question, Action<string> log)
        {
            Dictionary<string, string> answers = ((JObject)question["answers"]).Properties()
                .ToDictionary(entry => entry.Name, entry => (string)entry.Value);
            try
            {
                var pages = new ImportPages(PackagesFolder.Open((string)question["packagesFolder"]),
                    (string)question["ownFolder"]);
                return pages.Answer(question["state"] as JObject, answers);
            }
            catch (Exception error) when (error is PackageException || error is IOException
                || error is UnauthorizedAccessException)
            {
                log("Error: " + error);
                return PluginPages.Finish("error", "The package was not imported", error.Message, "Nothing was made or "
                    + "changed. Fix this, and start again.");
            }
        }
    }
}
