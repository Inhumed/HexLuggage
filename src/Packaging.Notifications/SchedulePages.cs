using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Plugins;

namespace Packaging.Notifications
{
    /// <summary>
    /// Writes a small script that makes a scheduled task in Windows. The person reads it and starts it, so this plugin
    /// changes nothing on the PC.
    /// </summary>
    internal sealed class SchedulePages
    {
        private const string FileName = "Register-PackageNews.ps1";

        private readonly string template;
        private readonly Action<string> log;

        /// <param name="template">The script in this plugin's folder.</param>
        public SchedulePages(string template, Action<string> log)
        {
            this.template = template;
            this.log = log;
        }

        public JObject Answer(JObject state, IReadOnlyDictionary<string, string> answers)
        {
            if (state == null) { return Ask(); }
            string tool = answers["tool"].Trim();
            if (!Path.GetFileName(tool).Equals("packager.exe", StringComparison.OrdinalIgnoreCase)
                || !FileStore.FileExists(tool))
            {
                return PluginPages.Refuse("tool", "Choose packager.exe in the folder of this tool.");
            }
            if (!DateTime.TryParseExact(answers["time"].Trim(), "H:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTime time))
            {
                return PluginPages.Refuse("time", "Enter a time such as 7:30 or 16:00.");
            }
            if (!FileStore.FolderExists(answers["folder"]))
            {
                return PluginPages.Refuse("folder", "This folder is not there.");
            }
            string target = FileStore.Combine(answers["folder"], FileName);
            if (FileStore.FileExists(target))
            {
                return PluginPages.Refuse("folder", "It already has a file " + FileName + ". Choose another one.");
            }
            string[] first = new[] { "holes", "newer", "results" }.Where(key => answers[key] == "yes").ToArray();
            string text = FileStore.ReadText(template).Replace("{tool}", tool.Replace("'", "''"))
                .Replace("{time}", time.ToString("HH:mm", CultureInfo.InvariantCulture))
                .Replace("'{first}'", string.Join(", ", first.Select(key => "'" + GetCommand(key) + "'")));
            FileStore.WriteText(target, text);
            log("Wrote " + target);
            JObject done = PluginPages.Finish("success", "The script is ready", "It makes the task \"Package news\" in "
                + "Windows, for you alone. The task runs on workdays at " + answers["time"].Trim() + " while you are "
                + "signed in, and a black window shows while it runs.",
                "Send a test message first, so that Windows knows your sign-in. Then read " + FileName
                + " and run it in PowerShell, without administrator rights.");
            done["folder"] = answers["folder"];
            return done;
        }

        private static string GetCommand(string key)
        {
            return key == "holes" ? "plugin run Packager.CveLookup lookup --yes"
                : key == "newer" ? "plugin run Packager.VersionCheck check --yes"
                : "plugin run Packager.LogCollector count --yes";
        }

        private static JObject Ask()
        {
            JObject Field(string key, string title, string kind, string value, string hint = "") => new JObject
            {
                ["key"] = key, ["title"] = title, ["kind"] = kind, ["value"] = value, ["hint"] = hint,
                ["required"] = true
            };
            return PluginPages.Show("Send news every workday", "You get a small script that makes a scheduled task in "
                + "Windows. The task sends one message when something is new, and none when nothing is. It runs under "
                + "your account, so your password is stored nowhere.", "_Write the script", new JObject(),
                new JObject[0], new[]
                {
                    Field("tool", "packager.exe of this tool", "file", "", "It is beside PackagerWizard.exe."),
                    Field("time", "Time", "text", "7:30", "Your PC has to be on, with you signed in. If not, the task "
                        + "runs as soon as it can."),
                    Field("holes", "Look for security holes first", "yesno", "yes", "Needs the plugin CVE lookup."),
                    Field("newer", "Ask winget for newer versions first", "yesno", "yes",
                        "Needs the plugin Version check."),
                    Field("results", "Count the package results first", "yesno", "no",
                        "Needs the plugin Log collector with its shared folder."),
                    Field("folder", "Put the script in", "folder", "")
                });
        }
    }
}
