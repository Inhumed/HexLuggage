using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>
    /// Microsoft's Win32 Content Prep Tool, which makes .intunewin files. It comes from a package of the type Tools,
    /// because Microsoft's license doesn't let us bring it along.
    /// </summary>
    public sealed class PackingTool
    {
        public const string ProgramName = "IntuneWinAppUtil.exe";
        /// <summary>Where Microsoft offers it.</summary>
        public const string Address = "https://github.com/microsoft/Microsoft-Win32-Content-Prep-Tool";

        private const int TimeLimitMinutes = 60;

        private readonly string folder;
        private readonly PublishedVersion version;

        private PackingTool(string name, string folder, PublishedVersion version)
        {
            Name = name;
            this.folder = folder;
            this.version = version;
        }

        /// <summary>The package that holds the program.</summary>
        public string Name { get; }
        public string Version => version.Id;

        /// <summary>Lists every published tool that holds the program.</summary>
        public static IReadOnlyList<PackingTool> List(PackagesFolder packages)
        {
            var found = new List<PackingTool>();
            foreach (SavedPackage tool in SavedPackage.List(packages))
            {
                if (tool.Use != PackageUse.Tool || tool.Published == null || tool.Problem.Length > 0) { continue; }
                string folder = PackagePublisher.GetLiveFolder(packages.GetBuilt(tool.Type, tool.Name), tool.Name);
                if (!FileStore.FileExists(FileStore.Combine(folder, ProgramName))) { continue; }
                found.Add(new PackingTool(tool.Name, folder, tool.Published));
            }
            return found;
        }

        /// <param name="packages">The Packages folder.</param>
        /// <param name="name">The package to use. Empty when there is only one.</param>
        public static PackingTool Find(PackagesFolder packages, string name)
        {
            IReadOnlyList<PackingTool> found = List(packages);
            PackingTool chosen = name.Length == 0 ? (found.Count == 1 ? found[0] : null)
                : found.FirstOrDefault(tool => tool.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (chosen != null) { return chosen; }
            throw new PackageException(found.Count == 0
                ? "No published package holds " + ProgramName + ", which makes .intunewin files. Get it from "
                    + Address + ", package it as a tool and publish it."
                : (name.Length == 0 ? "More than one package holds " : name + " doesn't hold ") + ProgramName
                    + ". Choose one of: " + string.Join(", ", found.Select(tool => tool.Name)));
        }

        /// <summary>Packs a folder into one file.</summary>
        /// <param name="source">The folder. Everything in it goes along.</param>
        /// <param name="setupFile">The file that Intune's command starts. Never an MSI.</param>
        /// <param name="work">An empty folder on this PC for the program and what it makes.</param>
        /// <param name="run">Starts the program with its arguments and returns its text.</param>
        /// <returns>The file.</returns>
        internal string Pack(string source, string setupFile, string work, Func<string, string, string> run)
        {
            // Never started from the share: somebody could change it between the check and the start.
            string program = FileStore.Combine(work, "tool");
            string output = FileStore.Combine(work, "output");
            FileStore.CopyFolder(folder, program);
            if (FileHashes.GetFingerprint(program, PackageUse.Tool) != version.Fingerprint)
            {
                throw new PackageException("The tool " + Name + " changed after it was published, so it was not used. "
                    + "Go back to a version of it, or publish it again.");
            }
            FileStore.CreateFolder(output);
            string text = run(FileStore.Combine(program, ProgramName), string.Format(
                "-c \"{0}\" -s \"{1}\" -o \"{2}\" -q", source, setupFile, output));
            string[] made = FileStore.ListFiles(output).ToArray();
            if (made.Length != 1)
            {
                throw new PackageException("The tool " + Name + " made no .intunewin file. " + GetError(text));
            }
            string file = FileStore.Combine(output, made[0]);
            string problem = GetProblem(file, setupFile);
            if (problem.Length > 0) { throw new PackageException("The .intunewin file is not right: " + problem); }
            return file;
        }

        /// <summary>
        /// Looks inside the file. With details of an MSI in it, Intune would fill in its own commands and skip ours.
        /// </summary>
        internal static string GetProblem(string file, string setupFile)
        {
            const string details = "IntuneWinPackage/Metadata/Detection.xml";
            try
            {
                using (Stream stream = FileStore.OpenRead(file))
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    ZipArchiveEntry entry = archive.Entries.FirstOrDefault(found =>
                        found.FullName.Replace('\\', '/').Equals(details, StringComparison.OrdinalIgnoreCase));
                    if (entry == null) { return "it holds no " + details + "."; }
                    using (Stream content = entry.Open())
                    {
                        XElement root = XDocument.Load(content).Root;
                        string setup = Find(root, "SetupFile")?.Value ?? "";
                        if (Find(root, "MsiInfo") != null) { return "it holds details of an MSI."; }
                        return setup.Equals(setupFile, StringComparison.OrdinalIgnoreCase) ? ""
                            : "it starts " + setup + " and not " + setupFile + ".";
                    }
                }
            }
            catch (Exception error) when (error is InvalidDataException || error is XmlException)
            {
                return "it can't be read. " + error.Message;
            }
        }

        private static XElement Find(XElement root, string name)
        {
            return root.Elements().FirstOrDefault(element => element.Name.LocalName == name);
        }

        internal static string Run(string program, string arguments)
        {
            var start = new ProcessStartInfo
            {
                FileName = program, Arguments = arguments, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using (Process process = Process.Start(start))
            {
                // A question then ends at once instead of waiting for nobody.
                process.StandardInput.Close();
                var errors = process.StandardError.ReadToEndAsync();
                var output = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(TimeLimitMinutes * 60 * 1000))
                {
                    process.Kill();
                    throw new PackageException("Making the .intunewin file took longer than " + TimeLimitMinutes
                        + " minutes.");
                }
                return output.Result + "\n" + errors.Result;
            }
        }

        private static string GetError(string text)
        {
            string line = text.Split('\n').Select(entry => entry.Trim())
                .FirstOrDefault(entry => entry.StartsWith("ERROR", StringComparison.Ordinal) && !entry.Contains("===")
                    && !entry.Contains("FATAL"));
            return line == null ? "" : "It says: " + line.Substring("ERROR".Length).Trim();
        }
    }
}
