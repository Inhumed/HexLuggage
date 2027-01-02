using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Files;

namespace Packaging.Packages
{
    /// <summary>
    /// Passwords and other short texts that a package's own script needs, in two files beside the installer. This hides
    /// them from a casual look and does not protect them, because the key is in the second file (decision 0003). The
    /// module Packaging.Secrets.psm1 reads the same files in the package.
    /// </summary>
    public static class HiddenValues
    {
        public const string ValuesName = "Secrets.json";
        public const string KeyName = "Secrets.key";
        internal const string ModuleName = "Packaging.Secrets";

        /// <summary>The longest text that Windows PowerShell keeps in a secure string.</summary>
        private const int MostCharacters = 65536;
        private const int KeyBytes = 32;
        // How ConvertFrom-SecureString starts every text that it made with a key.
        private const string Header = "76492d1116743f0423413b16050a5345";

        /// <summary>Says how to fix the name, or returns an empty text.</summary>
        public static string GetNameProblem(string name)
        {
            return Regex.IsMatch(name, "^[A-Za-z0-9_.-]+$") ? ""
                : "Use only letters, digits, dots, hyphens and underscores, such as ServicePassword.";
        }

        /// <summary>The names of the values that are hidden in this folder.</summary>
        public static IReadOnlyList<string> ListNames(string folder)
        {
            return ReadValues(folder).Properties().Select(value => value.Name).ToList();
        }

        /// <summary>Hides one value beside the ones that are there. The same name gets the new value.</summary>
        public static void Save(string folder, string name, SecureString value)
        {
            string problem = GetNameProblem(name);
            if (problem.Length > 0) { throw new PackageException(problem); }
            if (value.Length == 0) { throw new PackageException("There is no value to hide."); }
            JObject values = ReadValues(folder);
            string keyFile = FileStore.Combine(folder, KeyName);
            if (!FileStore.FileExists(keyFile))
            {
                if (values.Count > 0) { throw new PackageException(KeyGone); }
                FileStore.WriteText(keyFile, Convert.ToBase64String(GetRandomBytes()));
            }
            values[name] = Hide(value, ReadKey(folder));
            FileStore.WriteText(FileStore.Combine(folder, ValuesName), values.ToString());
            if (FindUnreadable(folder).Contains(name))
            {
                throw new PackageException("The value was saved, but it doesn't open again.");
            }
        }

        /// <summary>The names of the values that the key doesn't open. Never returns a value.</summary>
        public static IReadOnlyList<string> FindUnreadable(string folder)
        {
            JObject values = ReadValues(folder);
            if (values.Count == 0) { return new string[0]; }
            byte[] key = ReadKey(folder);
            return values.Properties().Where(value => !Opens(value.Value, key)).Select(value => value.Name).ToList();
        }

        /// <summary>Reads a small text file as one value.</summary>
        public static SecureString ReadFile(string path)
        {
            if (!FileStore.FileExists(path)) { throw new PackageException("There is no such file."); }
            if (FileStore.GetSize(path) > MostCharacters * 4L) { throw new PackageException(TooLong); }
            string text = FileStore.ReadText(path);
            // U+FFFD stands for bytes that are not UTF-8.
            if (text.Contains("\0") || text.Contains("\uFFFD"))
            {
                throw new PackageException("This is not a text file in UTF-8. Only text can be hidden.");
            }
            if (text.Length > MostCharacters) { throw new PackageException(TooLong); }
            var value = new SecureString();
            foreach (char letter in text) { value.AppendChar(letter); }
            value.MakeReadOnly();
            return value;
        }

        /// <summary>The lines with which one of the package's own scripts reads a value.</summary>
        public static string GetScript(string name)
        {
            return string.Join(Environment.NewLine,
                "Import-Module -Name \"$PSScriptRoot\\..\\Modules\\" + ModuleName + ".psm1\"",
                "$secret = Get-PackageSecret -Name '" + name + "' -FilesFolder \"$PSScriptRoot\\..\\Files\"",
                "# For a program that takes a user name and a password as an object.",
                "$credential = New-Object System.Management.Automation.PSCredential('<user name>', $secret)",
                "# Only for something that needs the plain text. Never write it to a log.",
                "$text = $credential.GetNetworkCredential().Password") + Environment.NewLine;
        }

        /// <summary>The two files, when both are among the files of an installer.</summary>
        public static IReadOnlyList<string> FindIn(Installers.Source source)
        {
            string[] files = { source.FindFile(ValuesName), source.FindFile(KeyName) };
            return files.Contains(null) ? new string[0] : files;
        }

        private const string KeyGone = "There are hidden values here, but their key " + KeyName + " is gone. Remove "
            + ValuesName + " and hide them again.";
        private const string TooLong = "This is too long. At most 65536 characters can be hidden.";

        private static JObject ReadValues(string folder)
        {
            string path = FileStore.Combine(folder, ValuesName);
            if (!FileStore.FileExists(path)) { return new JObject(); }
            try { return JObject.Parse(FileStore.ReadText(path)); }
            catch (JsonException error)
            {
                throw new PackageException(ValuesName + " in this folder doesn't hold hidden values.", error);
            }
        }

        private static byte[] ReadKey(string folder)
        {
            string path = FileStore.Combine(folder, KeyName);
            if (!FileStore.FileExists(path)) { throw new PackageException(KeyGone); }
            try
            {
                byte[] key = Convert.FromBase64String(FileStore.ReadText(path).Trim());
                if (key.Length == KeyBytes) { return key; }
            }
            catch (FormatException) { }
            throw new PackageException(KeyName + " in this folder is not a key for hidden values.");
        }

        private static byte[] GetRandomBytes()
        {
            var bytes = new byte[KeyBytes];
            using (var random = RandomNumberGenerator.Create()) { random.GetBytes(bytes); }
            return bytes;
        }

        /// <summary>Makes the same text as ConvertFrom-SecureString -Key.</summary>
        private static string Hide(SecureString value, byte[] key)
        {
            byte[] plain = GetBytes(value);
            try
            {
                using (var aes = Aes.Create())
                {
                    aes.Key = key;
                    using (ICryptoTransform encryptor = aes.CreateEncryptor())
                    {
                        byte[] hidden = encryptor.TransformFinalBlock(plain, 0, plain.Length);
                        string hex = string.Concat(hidden.Select(part => part.ToString("x2")));
                        string text = "2|" + Convert.ToBase64String(aes.IV) + "|" + hex;
                        return Header + Convert.ToBase64String(Encoding.Unicode.GetBytes(text));
                    }
                }
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }

        private static bool Opens(JToken value, byte[] key)
        {
            var text = value.Type == JTokenType.String ? (string)value : "";
            if (!text.StartsWith(Header, StringComparison.Ordinal)) { return false; }
            try
            {
                string[] parts = Encoding.Unicode.GetString(Convert.FromBase64String(text.Substring(Header.Length)))
                    .Split('|');
                if (parts.Length != 3) { return false; }
                byte[] hidden = Enumerable.Range(0, parts[2].Length / 2)
                    .Select(at => Convert.ToByte(parts[2].Substring(at * 2, 2), 16)).ToArray();
                using (var aes = Aes.Create())
                {
                    aes.Key = key;
                    aes.IV = Convert.FromBase64String(parts[1]);
                    using (ICryptoTransform decryptor = aes.CreateDecryptor())
                    {
                        byte[] plain = decryptor.TransformFinalBlock(hidden, 0, hidden.Length);
                        Array.Clear(plain, 0, plain.Length);
                        return plain.Length > 0 && plain.Length % 2 == 0;
                    }
                }
            }
            catch (Exception error) when (error is FormatException || error is CryptographicException
                || error is ArgumentException)
            {
                return false;
            }
        }

        private static byte[] GetBytes(SecureString value)
        {
            IntPtr memory = Marshal.SecureStringToGlobalAllocUnicode(value);
            try
            {
                var bytes = new byte[value.Length * 2];
                Marshal.Copy(memory, bytes, 0, bytes.Length);
                return bytes;
            }
            finally
            {
                Marshal.ZeroFreeGlobalAllocUnicode(memory);
            }
        }
    }
}
