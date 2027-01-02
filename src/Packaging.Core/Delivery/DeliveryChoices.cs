using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Delivery
{
    /// <summary>
    /// What the packager entered for Intune and BMC. Kept beside the versions of a package, so the next version uses
    /// it too.
    /// An entry that was never made has a default, see DeliveryAnswers.
    /// </summary>
    public sealed class DeliveryChoices
    {
        public const string FileName = "DeliveryChoices.json";

        private readonly SortedDictionary<string, string> values =
            new SortedDictionary<string, string>(StringComparer.Ordinal);
        // The file as it was read, to notice that somebody else changed it.
        private string before = "";

        /// <summary>What the packager entered, or null when nothing was.</summary>
        public string Find(string key) => values.TryGetValue(key, out string value) ? value : null;

        /// <summary>Sets an entry. An empty value goes back to the default.</summary>
        public void Set(string key, string value)
        {
            DeliveryField field = DeliveryField.Find(key);
            if (string.IsNullOrWhiteSpace(value))
            {
                values.Remove(field.Key);
                return;
            }
            string problem = field.GetProblem(value);
            if (problem.Length > 0) { throw new PackageException(field.Key + ": " + problem); }
            values[field.Key] = field.Clean(value);
        }

        public static DeliveryChoices Read(PackagesFolder packages, string type, string name)
        {
            string path = GetPath(packages, type, name);
            var choices = new DeliveryChoices();
            if (!FileStore.FileExists(path)) { return choices; }
            choices.before = FileStore.ReadText(path);
            try
            {
                foreach (JProperty entry in ((JObject)JObject.Parse(choices.before)["choices"]).Properties())
                {
                    choices.Set(entry.Name, (string)entry.Value);
                }
            }
            catch (Exception error) when (error is JsonException || error is InvalidCastException
                || error is NullReferenceException || error is ArgumentException)
            {
                throw new PackageException("The answers for Intune and BMC can't be read: " + path, error);
            }
            return choices;
        }

        /// <summary>Saves the answers of a template, when nobody has entered anything for the package yet.</summary>
        internal static void SaveFirst(PackagesFolder packages, string type, string name, JObject answers)
        {
            if (FileStore.FileExists(GetPath(packages, type, name))) { return; }
            var choices = new DeliveryChoices();
            foreach (JProperty answer in answers.Properties()) { choices.Set(answer.Name, (string)answer.Value); }
            choices.Save(packages, type, name);
        }

        /// <summary>Saves them. Refuses when somebody else changed them after they were read.</summary>
        public void Save(PackagesFolder packages, string type, string name)
        {
            string path = GetPath(packages, type, name);
            // Between the look and the save, nobody else may save.
            PackageLock.Wait(path, () => SaveReserved(path, packages.GetBuilt(type, name)));
        }

        private void SaveReserved(string path, string home)
        {
            string now = FileStore.FileExists(path) ? FileStore.ReadText(path) : "";
            if (now != before)
            {
                throw new PackageException("Somebody changed these answers while you had them open. Open them again.");
            }
            KeepFiles(home);
            var content = new JObject { ["schemaVersion"] = 1, ["choices"] = JObject.FromObject(values) };
            before = content.ToString();
            FileStore.WriteText(path, before);
        }

        /// <summary>Copies the files that the answers name, such as the logo, from the package's folder.</summary>
        internal void CopyFiles(string home, string target)
        {
            foreach (DeliveryField field in DeliveryField.All.Where(field => field.IsFile))
            {
                string file = Find(field.Key);
                if (file == null) { continue; }
                string kept = FileStore.Combine(home, file);
                if (!FileStore.FileExists(kept))
                {
                    throw new PackageException(field.Title + ": the file " + kept + " is gone. Choose it again.");
                }
                FileStore.CopyFile(kept, FileStore.Combine(target, file));
            }
        }

        /// <summary>
        /// Keeps a copy of each chosen file beside the answers, so the next version and other packagers have it too.
        /// </summary>
        private void KeepFiles(string home)
        {
            foreach (DeliveryField field in DeliveryField.All.Where(field => field.IsFile))
            {
                string file = Find(field.Key) ?? "";
                string kept = file;
                // A full path is a new choice. Only a name is the copy that is there already.
                if (Path.IsPathRooted(file))
                {
                    if (!FileStore.FileExists(file))
                    {
                        throw new PackageException(field.Title + ": there is no file " + file);
                    }
                    kept = field.KeptName + Path.GetExtension(file).ToLowerInvariant();
                    ReplaceFile(file, FileStore.Combine(home, kept));
                    values[field.Key] = kept;
                }
                foreach (string extension in field.Extensions.Where(extension => field.KeptName + extension != kept))
                {
                    FileStore.DeleteFile(FileStore.Combine(home, field.KeptName + extension));
                }
            }
        }

        /// <summary>The older file only goes when the new one is there under another name.</summary>
        private static void ReplaceFile(string source, string target)
        {
            // Somebody picked the copy itself.
            if (source.Equals(target, StringComparison.OrdinalIgnoreCase)) { return; }
            string partial = target + ".new";
            FileStore.DeleteFile(partial);
            FileStore.CopyFile(source, partial);
            FileStore.DeleteFile(target);
            FileStore.CopyFile(partial, target);
            FileStore.DeleteFile(partial);
        }

        private static string GetPath(PackagesFolder packages, string type, string name)
        {
            return FileStore.Combine(packages.GetBuilt(type, name), FileName);
        }
    }
}
