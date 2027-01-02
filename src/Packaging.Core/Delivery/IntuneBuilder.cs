using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>What was made for Intune.</summary>
    public sealed class IntuneResult
    {
        public string Folder { get; internal set; }
        /// <summary>The version of the package that it was made from.</summary>
        public string Version { get; internal set; }
        public string InstallCommand { get; internal set; }
        public string UninstallCommand { get; internal set; }
        public string Tool { get; internal set; }
        public IReadOnlyList<string> Warnings { get; internal set; }
    }

    /// <summary>
    /// Makes the files for Intune from the live version of a package, and never changes the package itself. They stand
    /// beside it in Current, and in the version's folder in Archive, so going back to a version brings them back.
    /// </summary>
    public sealed class IntuneBuilder
    {
        public const string SettingsName = "Intune.json";
        /// <summary>What comes after the package's name in the name of the folder with the files.</summary>
        internal const string Suffix = "_intune";

        /// <summary>Intune takes no larger app.</summary>
        private const long LargestSize = 30L * 1024 * 1024 * 1024;

        private readonly PackagesFolder packages;
        private readonly WrapperFiles wrapper;

        public IntuneBuilder(PackagesFolder packages, WrapperFiles wrapper)
        {
            this.packages = packages;
            this.wrapper = wrapper;
        }

        /// <summary>Starts the packing tool with its arguments and returns its text. The tests replace it.</summary>
        internal Func<string, string, string> RunTool { get; set; } = PackingTool.Run;

        /// <param name="type">The package's type.</param>
        /// <param name="name">The package's name.</param>
        /// <param name="toolName">The package that holds the packing tool. Empty when there is only one.</param>
        public IntuneResult Build(string type, string name, string toolName)
        {
            PackingTool tool = PackingTool.Find(packages, toolName);
            string home = packages.GetBuilt(type, name);
            IntuneResult result = null;
            DeliveryFiles.Make(home, work => result = Build(home, type, name, tool, work));
            return result;
        }

        private IntuneResult Build(string home, string type, string name, PackingTool tool, string work)
        {
            SavedPackage live = DeliveryFiles.FindLive(packages, type, name);
            // A copy on this PC with a short path, because the packing tool can't open a long one.
            string source = FileStore.Combine(work, "package");
            FileStore.CopyFolder(PackagePublisher.GetLiveFolder(home, name), source);
            PackagePublisher.CheckCopy("The live package can't be used", source, live.Published);
            IReadOnlyList<string> files = FileStore.ListFiles(source);
            if (files.Sum(file => FileStore.GetSize(FileStore.Combine(source, file))) > LargestSize)
            {
                throw new PackageException("This package is larger than 30 GB, and Intune doesn't take that.");
            }

            DeliveryChoices choices = DeliveryChoices.Read(packages, type, name);
            var settings = new IntuneSettings(packages, live, new DeliveryAnswers(live, choices,
                DeliveryDefaults.Read(packages)));
            settings.Create(files, ReadModule(source, "Packaging.Detection"),
                ReadModule(source, "Packaging.Process"));
            string made = tool.Pack(source, settings.SetupFile, work, RunTool);

            string stage = FileStore.Combine(work, "stage");
            string packed = FileStore.Combine(stage, name + ".intunewin");
            FileStore.CopyFile(made, packed);
            if (settings.DetectionScript.Length > 0)
            {
                FileStore.WriteText(FileStore.Combine(stage, IntuneDetection.ScriptName), settings.DetectionScript);
            }
            choices.CopyFiles(home, stage);
            settings.Content["file"] = new JObject
            {
                ["name"] = name + ".intunewin", ["sha256"] = FileStore.GetHash(packed),
                ["setupFilePath"] = settings.SetupFile,
                ["madeWith"] = new JObject { ["package"] = tool.Name, ["version"] = tool.Version }
            };
            FileStore.WriteText(FileStore.Combine(stage, SettingsName), settings.Content.ToString());

            string current = DeliveryFiles.Save(stage, home, live, Suffix, "Made the files for Intune",
                "With " + tool.Name + " " + tool.Version);
            return new IntuneResult
            {
                Folder = current, Version = live.Published.Id, InstallCommand = settings.InstallCommand,
                UninstallCommand = settings.UninstallCommand, Tool = tool.Name + " " + tool.Version,
                Warnings = settings.Warnings
            };
        }

        /// <summary>The package's own copy, so Intune finds the app in the same way. Scripts alone have none.</summary>
        private string ReadModule(string source, string module)
        {
            string own = FileStore.Combine(FileStore.Combine(source, "Modules"), module + ".psm1");
            return FileStore.FileExists(own) ? FileStore.ReadText(own) : wrapper.ReadModule(module);
        }
    }
}
