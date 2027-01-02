using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Packaging.Delivery
{
    /// <summary>One operational rule for BMC, which runs one action of a package.</summary>
    public sealed class BmcRule
    {
        internal BmcRule(string action, string package, string command, IEnumerable<int> codes)
        {
            Name = "[" + action + "] " + package;
            FileName = "BMC-OpRule-" + action + "-" + package + ".xml";
            Command = command;
            Codes = codes.Distinct().OrderBy(code => code).ToList();
        }

        /// <summary>BMC finds an existing rule by this name.</summary>
        public string Name { get; }
        public string FileName { get; }
        public string Command { get; }
        /// <summary>The codes that count as success.</summary>
        public IReadOnlyList<int> Codes { get; }

        /// <summary>The rule as BMC imports it.</summary>
        /// <param name="packageName">What BMC calls the package.</param>
        /// <param name="notes">Where the rule comes from.</param>
        /// <param name="checksum">Must be the one of the live package.</param>
        internal string ToXml(string packageName, string notes, BmcChecksum checksum)
        {
            // With an empty checksum, BMC would detach the package from the rule.
            if (checksum.State != ChecksumState.Current || checksum.Checksum.Length == 0)
            {
                throw new InvalidOperationException("A rule needs the checksum of the live package.");
            }
            var values = new Dictionary<string, string>
            {
                ["RuleName"] = Name, ["Notes"] = notes, ["ProgramPath"] = Command,
                ["ValidReturnCodes"] = string.Join(", ", Codes), ["PackageName"] = packageName,
                ["PackageChecksum"] = checksum.Checksum, ["ArchiveName"] = checksum.ZipName,
                ["PackageSizeKb"] = checksum.SizeKb.ToString(),
                ["PackageCompressedKb"] = checksum.CompressedKb.ToString(),
                ["PackageFileCount"] = checksum.FileCount.ToString()
            };
            string text = Regex.Replace(ReadTemplate(), "<!--.*?-->\r?\n", "", RegexOptions.Singleline);
            text = Regex.Replace(text, @"\{\{(\w+)\}\}", blank =>
                SecurityElement.Escape(values[blank.Groups[1].Value]));
            // Fails here, and not in BMC, when something in it is not valid XML.
            XDocument.Parse(text);
            return text;
        }

        private static string ReadTemplate()
        {
            using (Stream template = Assembly.GetExecutingAssembly().GetManifestResourceStream("BmcRule.xml"))
            using (var reader = new StreamReader(template))
            {
                return reader.ReadToEnd();
            }
        }
    }
}
