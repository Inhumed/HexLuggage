using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.LogCollector
{
    /// <summary>The plugin's program: counts what the packages on the PCs returned.</summary>
    internal static class Program
    {
        private const int UsualDays = 28;
        private const int MostDays = 90;

        private static int Main()
        {
            return PluginProgram.Run((question, progress) => Answer(question, DateTime.UtcNow, Console.Error.WriteLine,
                progress));
        }

        /// <summary>One question, and its last answer.</summary>
        internal static JObject Answer(JObject question, DateTime now, Action<string> log, Action<string> progress)
        {
            Dictionary<string, string> answers = ((JObject)question["answers"]).Properties()
                .ToDictionary(entry => entry.Name, entry => (string)entry.Value);
            var state = question["state"] as JObject;
            var action = (string)question["action"];
            string path = ((string)question["settings"]["folder"] ?? "").Trim();
            int days = int.TryParse((string)question["settings"]["days"], out int entered)
                ? Math.Min(Math.Max(entered, 1), MostDays) : UsualDays;
            if (action == "script")
            {
                string source = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Collector");
                return new ScriptPages(source, path, log).Answer(state, answers);
            }
            if (path.Length == 0)
            {
                return PluginPages.Finish("info", "No shared folder is set", "The PCs put their results in a shared "
                    + "folder, and this plugin doesn't know it yet.", "Enter it under Plugins > Manage plugins, in the "
                    + "settings of this plugin. Plugins > Get the script for the PCs helps with the rest.");
            }
            SharedFolder Read(int period) => SharedFolder.Read(path, now.AddDays(-period), log, progress);
            try
            {
                switch (action)
                {
                    case "count": return Totals.Supply(Read(days), (JArray)question["packages"]);
                    case "assistant":
                        return new AssistantPages(Read, now, new Random(), log).Answer(state, answers, days);
                    case "clean": return new CleanPages(path, now, log).Answer(state, answers, progress);
                    default: return ResultPage.Show(Read(days), days, now);
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                log("Error: " + error);
                return PluginPages.Finish("error", action == "assistant" && state != null
                    ? "The files could not be saved" : "The shared folder could not be read", error.Message,
                    "Check the network and whether you may open the folder. Then try again.");
            }
        }
    }
}
