using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Packaging.Files;

namespace Packaging.Preparer
{
    /// <summary>Changes one setting in an .xml file, and leaves the rest as it is.</summary>
    internal static class XmlText
    {
        /// <param name="path">The file.</param>
        /// <param name="section">The element directly below the first one. Added when it is missing.</param>
        /// <param name="name">The attribute.</param>
        /// <param name="value">Its new value. Empty to remove it.</param>
        public static void Set(string path, string section, string name, string value)
        {
            XDocument file = Read(path);
            XNamespace space = file.Root.Name.Namespace;
            XElement[] found = file.Root.Elements(space + section).ToArray();
            if (found.Length == 0 && value.Length > 0)
            {
                found = new[] { new XElement(space + section) };
                file.Root.Add(found[0]);
            }
            foreach (XElement element in found) { element.SetAttributeValue(name, value.Length == 0 ? null : value); }
            FileStore.WriteText(path, file.ToString(SaveOptions.DisableFormatting));
        }

        private static XDocument Read(string path)
        {
            // A DTD can name other files, so it is refused.
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            try
            {
                using (XmlReader reader = XmlReader.Create(new StringReader(FileStore.ReadText(path)), settings))
                {
                    return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
                }
            }
            catch (XmlException error)
            {
                throw new RuleException(Path.GetFileName(path) + " can't be read: " + error.Message);
            }
        }
    }
}
