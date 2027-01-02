using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Installers;

namespace Packaging.Packages
{
    /// <summary>
    /// What packagers want to remember about a package, such as where its installer comes from. It is not part of the
    /// package itself, so it can change without a new build.
    /// </summary>
    public sealed class PackageDetails
    {
        public const string FileName = "Details.json";

        // The file as it was read, to notice that somebody else changed it.
        private string before = "";

        public string Note { get; set; } = "";
        /// <summary>The web page or file where the installer comes from.</summary>
        public string Address { get; set; } = "";
        /// <summary>For example, which of the downloads to take.</summary>
        public string Instructions { get; set; } = "";
        /// <summary>The newest version that the packager saw, also when there is no package for it yet.</summary>
        public string LatestVersion { get; set; } = "";
        /// <summary>Why the saved details can't be read. Empty when they can.</summary>
        public string Problem { get; private set; } = "";

        public bool IsEmpty => Note.Length + Address.Length + Instructions.Length + LatestVersion.Length == 0;

        /// <summary>Says how to fix the entries, or returns an empty text.</summary>
        public static string GetVersionProblem(string version)
        {
            return version.Length == 0 || VersionText.Parse(version) != null ? ""
                : "Use numbers with dots between them, such as 8.7.1.";
        }

        /// <summary>True for an address that a browser may open. Never a program or a file.</summary>
        public static bool IsWebAddress(string address)
        {
            return Uri.TryCreate(address, UriKind.Absolute, out Uri uri)
                && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
        }

        public static PackageDetails Read(PackagesFolder packages, string type, string name)
        {
            string path = GetPath(packages, type, name);
            if (!FileStore.FileExists(path)) { return new PackageDetails(); }
            var details = new PackageDetails();
            try
            {
                details.before = FileStore.ReadText(path);
                details.Fill(JObject.Parse(details.before));
            }
            catch (Exception error) when (error is JsonException || error is IOException
                || error is UnauthorizedAccessException || error is ArgumentException)
            {
                // The package itself still works, so this must not stop anybody.
                details.Problem = FileName + " can't be read: " + error.Message;
            }
            return details;
        }

        /// <summary>Saves them. Refuses when somebody else changed them after they were read.</summary>
        public void Save(PackagesFolder packages, string type, string name)
        {
            // Between the look and the save, nobody else may save.
            using (Reserve(packages, type, name)) { SaveReserved(GetPath(packages, type, name)); }
        }

        /// <summary>
        /// Keeps others from saving details for a moment. Its file is beside the package's folder, because publishing
        /// removes that.
        /// </summary>
        internal static PackageLock Reserve(PackagesFolder packages, string type, string name)
        {
            return PackageLock.WaitFor(packages.GetGenerated(type, name) + ".details");
        }

        private void SaveReserved(string path)
        {
            string now = FileStore.FileExists(path) ? FileStore.ReadText(path) : "";
            if (now != before)
            {
                throw new PackageException("Somebody changed these details while you had them open. Open them again.");
            }
            string text = ToJson().ToString();
            FileStore.WriteText(path, text);
            before = text;
            Problem = "";
        }

        /// <summary>Gives a package these details, for example under its new name. What it has already stays.</summary>
        public void CopyTo(PackagesFolder packages, string type, string name)
        {
            if (IsEmpty || FileStore.FileExists(GetPath(packages, type, name))) { return; }
            FromJson(ToJson()).Save(packages, type, name);
        }

        /// <summary>
        /// Saves where the installer comes from, after a build that started with these details. A package that has no
        /// details yet gets all of these. What somebody else saved in the meantime stays.
        /// </summary>
        /// <returns>What was not saved, and why. Empty when all of it was.</returns>
        public string KeepSource(PackagesFolder packages, string type, string name, string address,
            string instructions)
        {
            bool isSaved = FileStore.FileExists(GetPath(packages, type, name));
            PackageDetails now = isSaved ? Read(packages, type, name) : FromJson(ToJson());
            bool isChanged = address != Address || instructions != Instructions;
            if (isSaved ? !isChanged : now.IsEmpty && !isChanged) { return ""; }
            if (now.Problem.Length > 0) { throw new PackageException(now.Problem); }
            var lost = new List<string>();
            now.Address = Choose("download address", Address, address, now.Address, lost);
            now.Instructions = Choose("instructions", Instructions, instructions, now.Instructions, lost);
            now.Save(packages, type, name);
            return lost.Count == 0 ? "" : "Not saved: the " + string.Join(" and the ", lost)
                + ", because this package has other ones by now. Notes, in the menu Package, shows them.";
        }

        // Somebody's own text wins, but not over one that they never saw.
        private static string Choose(string what, string shown, string entered, string saved, ICollection<string> lost)
        {
            if (entered == shown || entered == saved) { return saved; }
            if (saved == shown || saved.Length == 0) { return entered; }
            lost.Add(what);
            return saved;
        }

        /// <summary>Takes the details along when a package is published for the first time.</summary>
        internal static void MoveToBuilt(string generated, string home)
        {
            string old = FileStore.Combine(generated, FileName);
            if (!FileStore.FileExists(old)) { return; }
            FileStore.WriteText(FileStore.Combine(home, FileName), FileStore.ReadText(old));
        }

        internal static PackageDetails FromJson(JObject data)
        {
            var details = new PackageDetails();
            details.Fill(data);
            return details;
        }

        internal JObject ToJson()
        {
            return new JObject
            {
                ["schemaVersion"] = 1, ["note"] = Note, ["address"] = Address, ["instructions"] = Instructions,
                ["latestVersion"] = LatestVersion
            };
        }

        private void Fill(JObject data)
        {
            Note = (string)data["note"] ?? "";
            Address = (string)data["address"] ?? "";
            Instructions = (string)data["instructions"] ?? "";
            LatestVersion = (string)data["latestVersion"] ?? "";
        }

        // With the published versions, or with the build while there are none.
        private static string GetPath(PackagesFolder packages, string type, string name)
        {
            string built = packages.GetBuilt(type, name);
            bool isPublished = FileStore.FileExists(FileStore.Combine(built, PackageRecord.FileName));
            return FileStore.Combine(isPublished ? built : packages.GetGenerated(type, name), FileName);
        }
    }
}
