using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.AppDiscovery
{
    /// <summary>The plugin's program: reads a report, sorts its apps and shows them.</summary>
    internal static class Program
    {
        private static int Main()
        {
            return PluginProgram.Run((question, progress) => Answer(question, Console.Error.WriteLine, progress));
        }

        /// <summary>One question, and its last answer.</summary>
        internal static JObject Answer(JObject question, Action<string> log, Action<string> progress)
        {
            Dictionary<string, string> answers = ((JObject)question["answers"]).Properties()
                .ToDictionary(entry => entry.Name, entry => (string)entry.Value);
            var state = question["state"] as JObject;
            IReadOnlyList<OurPackage> packages = OurPackage.List((JArray)question["packages"]);
            var decisions = new Decisions((JObject)question["choices"], packages);
            // A limit of 0 or less means the same as 1: every number shows.
            int fewest = int.TryParse((string)question["settings"]["fewest"], out int limit) ? Math.Max(1, limit) : 5;
            try
            {
                switch ((string)question["action"])
                {
                    case "read": return new ReadPages(decisions, fewest, log).Answer(state, answers, progress);
                    case "sort": return new SortPages(decisions, Inventory.Read(question)).Answer(state, answers);
                    default: return ResultPage.Show(Inventory.Read(question), decisions, fewest);
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException
                || error is XmlException || error is InvalidDataException)
            {
                log("Error: " + error);
                return PluginPages.Finish("error", "The report could not be read", error.Message, "Nothing was saved. "
                    + "Check the file, or export it again as CSV or XML. Then start again.");
            }
        }
    }
}
