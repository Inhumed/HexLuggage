using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.HexHerald
{
    /// <summary>The plugin's program: reads the apps in Intune and compares them with our packages.</summary>
    internal static class Program
    {
        public const string PluginId = "Packager.HexHerald";

        private static int Main()
        {
            return PluginProgram.Run((question, progress) => Answer(question, new IntuneSite(Console.Error.WriteLine),
                Console.Error.WriteLine, progress));
        }

        /// <summary>One question, and its last answer.</summary>
        internal static JObject Answer(JObject question, IntuneSite site, Action<string> log, Action<string> progress)
        {
            Dictionary<string, string> answers = ((JObject)question["answers"]).Properties()
                .ToDictionary(entry => entry.Name, entry => (string)entry.Value);
            var state = question["state"] as JObject;
            var action = (string)question["action"];
            var data = (JArray)question["data"];
            var settings = new HeraldSettings((JObject)question["settings"]);
            string problem = settings.GetProblem();
            if (problem.Length > 0)
            {
                return PluginPages.Finish("error", "The settings are not complete", problem, "Choose Plugins > Manage "
                    + "plugins, and the settings of this plugin. Its README says where the two IDs come from.");
            }
            IReadOnlyList<OurPackage> packages = OurPackage.List((JArray)question["packages"], settings.Tenant);
            if (action == "show") { return ResultPage.Show(packages, data); }
            if (action != "read")
            {
                IReadOnlyList<IntuneApp> apps = ReadPages.GetLast(data, out _);
                return apps == null ? ReadPages.AskToReadFirst()
                    : new LinkPages(packages, apps, settings.Tenant).Answer(action == "linkSelected", state, answers);
            }
            try { return new ReadPages(settings, site, log).Answer(packages, state, answers, progress); }
            catch (IOException error)
            {
                log("Error: " + error);
                return PluginPages.Finish("error", "The apps could not be read", error.Message.TrimEnd('.')
                    + ". The numbers of the last time stay, with their age. Nothing changed in Intune.",
                    "The README of this plugin names the reasons. Then read the apps again.");
            }
        }
    }
}
