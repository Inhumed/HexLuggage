using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;

namespace Packaging.Packages
{
    /// <summary>What the wrapper says about a Package.json.</summary>
    public sealed class SettingsVerdict
    {
        /// <summary>Empty when the settings are fine.</summary>
        public string Problem { get; set; }
        /// <summary>The modules that the steps need, on top of the ones in every package.</summary>
        public IReadOnlyList<string> Modules { get; set; }
    }

    /// <summary>
    /// The PowerShell wrapper that goes into every package.
    /// </summary>
    /// <remarks>
    /// The rules for Package.json live in the wrapper's own module. The tool asks that module instead of having a
    /// second copy of the rules that could differ.
    /// </remarks>
    public sealed class WrapperFiles
    {
        // It answers in seconds, but the first start after a restart of the PC once took more than a minute.
        private const int TimeLimitSeconds = 180;

        // Finds the module and the settings through variables, so no path has to be quoted.
        private const string Question = "$ErrorActionPreference = 'Stop'; "
            + "Import-Module -Name $env:PACKAGER_MODULE; "
            + "$text = Get-Content -LiteralPath $env:PACKAGER_SETTINGS -Raw -Encoding UTF8; "
            + "$settings = $text | ConvertFrom-Json; "
            + "$problem = [string](Get-SettingProblem -Setting $settings); "
            + "$modules = @(); if (-not $problem) { $modules = @(Get-NeededModule -Setting $settings) }; "
            + "ConvertTo-Json -Compress -InputObject @{ problem = $problem; modules = $modules }";

        private static readonly string[] AlwaysNeeded =
        {
            "Packaging.Rights", "Packaging.Logging", "Packaging.Settings", "Packaging.Process", "Packaging.Detection",
            "Packaging.Firewall", "Packaging.Leftover", "Packaging.Result"
        };

        // Each one also removes what it added. Packaging.Leftover finds what is left from an earlier version.
        private static readonly string[] RemoveTheirOwn =
        {
            "Packaging.Copy", "Packaging.Shortcut", "Packaging.Updater", "Packaging.UserApp",
            "Packaging.UserSetting", "Packaging.UserShortcut"
        };

        // The module that has a program of its own, with the same name. Windows only answers it in the user's session.
        private const string WithProgram = "Packaging.Presentation";

        private readonly string folder;

        /// <param name="folder">Folder with Invoke-Package.ps1 and Modules.</param>
        public WrapperFiles(string folder)
        {
            this.folder = folder;
            if (!FileStore.FileExists(ScriptPath))
            {
                throw new PackageException("The wrapper is missing from the tool's own folder: " + ScriptPath);
            }
        }

        private string ScriptPath => FileStore.Combine(folder, "Invoke-Package.ps1");

        private string MyModules => FileStore.Combine(folder, "Modules");

        private string GetModulePath(string name) => FileStore.Combine(MyModules, name + ".psm1");

        /// <summary>The text of one of the wrapper's modules.</summary>
        internal string ReadModule(string name) => FileStore.ReadText(GetModulePath(name));

        /// <summary>Copies the wrapper and only the modules that this package needs.</summary>
        public void CopyTo(string packageFolder, IEnumerable<string> neededModules)
        {
            FileStore.CopyFile(ScriptPath, FileStore.Combine(packageFolder, "Invoke-Package.ps1"));
            string modules = FileStore.Combine(packageFolder, "Modules");
            foreach (string name in AlwaysNeeded.Concat(neededModules).Distinct())
            {
                FileStore.CopyFile(GetModulePath(name), FileStore.Combine(modules, name + ".psm1"));
            }
            if (neededModules.Contains(WithProgram))
            {
                string program = WithProgram + ".exe";
                FileStore.CopyFile(FileStore.Combine(MyModules, program), FileStore.Combine(modules, program));
            }
        }

        /// <summary>The modules in this package that a later version needs, to remove what this one added.</summary>
        internal static IEnumerable<string> ListForLater(string packageFolder)
        {
            string modules = FileStore.Combine(packageFolder, "Modules");
            return RemoveTheirOwn.Where(name => FileStore.FileExists(FileStore.Combine(modules, name + ".psm1")));
        }

        /// <summary>False when the package holds another version of the wrapper.</summary>
        internal bool IsIn(string packageFolder)
        {
            string modules = FileStore.Combine(packageFolder, "Modules");
            return IsSame(ScriptPath, FileStore.Combine(packageFolder, "Invoke-Package.ps1"))
                && FileStore.FolderExists(modules) && FileStore.ListFiles(modules).All(name =>
                    IsSame(FileStore.Combine(MyModules, name), FileStore.Combine(modules, name)));
        }

        private static bool IsSame(string mine, string other)
        {
            return FileStore.FileExists(mine) && FileStore.FileExists(other)
                && FileStore.GetHash(mine) == FileStore.GetHash(other);
        }

        /// <summary>Lets the wrapper's own module check the settings.</summary>
        public SettingsVerdict Check(JObject settings)
        {
            // The files are not listed yet at this point, and the module wants to see the list.
            var complete = (JObject)settings.DeepClone();
            if (complete["files"] == null) { complete["files"] = new JObject(); }
            string file = Path.Combine(Path.GetTempPath(), "packager-" + Guid.NewGuid().ToString("N") + ".json");
            FileStore.WriteText(file, complete.ToString());
            try
            {
                JObject answer = Ask(file);
                return new SettingsVerdict
                {
                    Problem = (string)answer["problem"] ?? "",
                    Modules = answer["modules"].Values<string>().ToList()
                };
            }
            finally
            {
                FileStore.DeleteFile(file);
            }
        }

        private JObject Ask(string settingsFile)
        {
            var start = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"" + Question + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.EnvironmentVariables["PACKAGER_MODULE"] = GetModulePath("Packaging.Settings");
            start.EnvironmentVariables["PACKAGER_SETTINGS"] = settingsFile;
            // A module path from PowerShell 7 would make Windows PowerShell load the wrong modules.
            start.EnvironmentVariables.Remove("PSModulePath");
            using (Process process = Process.Start(start))
            {
                var errors = process.StandardError.ReadToEndAsync();
                var output = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(TimeLimitSeconds * 1000))
                {
                    process.Kill();
                    throw new PackageException("Windows PowerShell did not answer within "
                        + TimeLimitSeconds / 60 + " minutes. Try again.");
                }
                try
                {
                    return JObject.Parse(output.Result);
                }
                catch (JsonException error)
                {
                    throw new PackageException("Windows PowerShell could not check the settings: "
                        + errors.Result.Trim(), error);
                }
            }
        }
    }
}
