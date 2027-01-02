using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;
using Packaging.Plugins;

namespace Packaging.Installers
{
    /// <summary>
    /// What a plugin knows about a folder that it prepared, in a file beside the installer. Some programs say only
    /// little about what they install, such as another version than the app's.
    /// </summary>
    public sealed class PreparedInstaller
    {
        public const string FileName = "Packager.Prepared.json";

        /// <summary>The file directly in the folder that starts the install.</summary>
        public string Main { get; set; } = "";
        public string Name { get; set; } = "";
        public string Publisher { get; set; } = "";
        public string Version { get; set; } = "";
        public string InstallArguments { get; set; } = "";
        public string UninstallArguments { get; set; } = "";
        /// <summary>
        /// For an app in Store format, which Windows lists nowhere as installed: the name in its package. The program
        /// that installs it also removes it.
        /// </summary>
        public string StoreApp { get; set; } = "";
        /// <summary>Other apps that it installs and that its uninstall leaves, as Windows lists them.</summary>
        public IReadOnlyList<string> AlsoRemove { get; set; } = new string[0];

        public void Write(string folder)
        {
            var data = new JObject
            {
                ["schemaVersion"] = 1, ["main"] = Main, ["name"] = Name, ["publisher"] = Publisher,
                ["version"] = Version, ["installArguments"] = InstallArguments,
                ["uninstallArguments"] = UninstallArguments
            };
            if (StoreApp.Length > 0) { data["storeApp"] = StoreApp; }
            if (AlsoRemove.Count > 0) { data["alsoRemove"] = new JArray(AlsoRemove); }
            FileStore.WriteText(FileStore.Combine(folder, FileName), data.ToString());
        }

        /// <summary>Returns null when nobody prepared the folder.</summary>
        /// <exception cref="InstallerException">The file is damaged.</exception>
        public static PreparedInstaller TryRead(string folder)
        {
            string path = FileStore.Combine(folder, FileName);
            if (!FileStore.FileExists(path)) { return null; }
            try
            {
                PluginJson json = PluginJson.Read(PluginJson.Parse(FileStore.ReadText(path), FileName), FileName,
                    "schemaVersion", "main", "name", "publisher", "version", "installArguments", "uninstallArguments",
                    "storeApp", "alsoRemove");
                if (json["schemaVersion"]?.Type != JTokenType.Integer || (int)json["schemaVersion"] != 1)
                {
                    throw PluginJson.Refuse(FileName + ": schemaVersion must be 1");
                }
                return new PreparedInstaller
                {
                    Main = json.GetText("main", 200, true), Name = json.GetText("name", 200),
                    Publisher = json.GetText("publisher", 200), Version = json.GetText("version", 50),
                    InstallArguments = json.GetText("installArguments", 500),
                    UninstallArguments = json.GetText("uninstallArguments", 500),
                    StoreApp = json.GetText("storeApp", 100), AlsoRemove = json.GetTexts("alsoRemove", 200)
                };
            }
            catch (PackageException error) { throw new InstallerException(error.Message, error); }
        }

        /// <summary>Fills in what it knows. The rest stays as the installer says.</summary>
        internal void AddTo(InstallerInfo info)
        {
            const string source = "the rule that prepared it";
            if (Name.Length > 0) { info.Name = Finding.From(Name, source); }
            if (Publisher.Length > 0) { info.Publisher = Finding.From(Publisher, source); }
            if (Version.Length > 0) { info.Version = Finding.From(Version, source); }
            info.PreparedInstall = Finding.From(InstallArguments, source);
            info.PreparedUninstall = UninstallArguments;
            info.StoreApp = StoreApp;
            info.AlsoRemove = AlsoRemove;
        }
    }
}
