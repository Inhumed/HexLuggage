using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Plugins;

namespace Packaging.LogCollector
{
    /// <summary>Copies the scripts for the shared folder and for the PCs, with the commands that fit.</summary>
    internal sealed class ScriptPages
    {
        private const string Name = "Packager.ResultCollector";

        private readonly string source;
        private readonly string path;
        private readonly Action<string> log;

        /// <param name="source">The folder Collector of this plugin.</param>
        /// <param name="path">The shared folder. It can be empty.</param>
        public ScriptPages(string source, string path, Action<string> log)
        {
            this.source = source;
            this.path = path;
            this.log = log;
        }

        public JObject Answer(JObject state, IDictionary<string, string> answers)
        {
            if (state == null) { return Ask(); }
            string shared = answers["shared"].Trim().TrimEnd('\\');
            // It goes into a command line, and a PC reaches a drive letter of somebody else never.
            if (!shared.StartsWith(@"\\", StringComparison.Ordinal)
                || shared.IndexOfAny(new[] { '"', '\'', '\n' }) >= 0)
            {
                return PluginPages.Refuse("shared", @"Enter a path such as \\server.example.com\PackageResults.");
            }
            string target = FileStore.Combine(answers["folder"], Name);
            if (!FileStore.FolderExists(answers["folder"]))
            {
                return PluginPages.Refuse("folder", "This folder is not there.");
            }
            if (FileStore.FolderExists(target))
            {
                return PluginPages.Refuse("folder", "It already has a folder " + Name + ". Choose another one.");
            }
            int files = FileStore.CopyFolder(source, target);
            FileStore.WriteText(FileStore.Combine(target, "Commands.txt"), GetCommands(shared));
            log("Copied " + files + " scripts to " + target);
            JObject done = PluginPages.Finish("success", "The scripts are ready", "Commands.txt has the commands: one "
                + "to set the rights on the shared folder, once, and one that each PC runs daily as SYSTEM.",
                "Test it with two PCs first. Then enter the shared folder in the settings of this plugin.");
            done["folder"] = target;
            return done;
        }

        private JObject Ask()
        {
            return PluginPages.Show("Get the script for the PCs", "A small script on each PC copies the results of "
                + "your packages to a shared folder once a day. BMC or Intune sends it out. An install never waits for "
                + "it.",
                "_Copy the scripts", new JObject(), new JObject[0], new[]
                {
                    new JObject
                    {
                        ["key"] = "shared", ["title"] = "Shared folder", ["kind"] = "text", ["required"] = true,
                        ["value"] = path, ["hint"] = @"As the PCs reach it, such as \\server.example.com\PackageResults"
                    },
                    new JObject
                    {
                        ["key"] = "folder", ["title"] = "Put the scripts in", ["kind"] = "folder", ["required"] = true
                    }
                });
        }

        private static string GetCommands(string shared)
        {
            const string shell = "powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File ";
            return string.Join("\r\n",
                "1. Once, on the server with the shared folder, as an administrator. Use the folder's own path there.",
                "   The group of the PCs may only add to their own folder. The readers see and delete everything.",
                "",
                shell + "Set-ResultFolderRight.ps1 -Path \"the folder behind that share\" -Computers "
                    + "\"DOMAIN\\Domain Computers\" -Readers \"DOMAIN\\Packaging team\" -WhatIf",
                "",
                "   It only shows what it would do. Run it again without -WhatIf.",
                "",
                "2. Every day on each PC, as SYSTEM. Spread it over some hours.",
                "",
                shell + "Send-PackageResult.ps1 -ResultFolder \"" + shared + "\"",
                "",
                "   0 is done, 1 is done with some results left out, 2 is not done, such as without the network.",
                "");
        }
    }
}
