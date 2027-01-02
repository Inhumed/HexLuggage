using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Xml;
using System.Xml.Linq;
using Packaging.Files;

namespace Packaging.Installers
{
    /// <summary>What a package in Store format (.msix or .appx) says about its app. It is not unpacked.</summary>
    public sealed class StorePackage
    {
        // The signature file starts with these four letters, and then comes an ordinary signature.
        private const int MarkLength = 4;
        private const long LongestManifest = 5000000;

        private StorePackage() { }

        /// <summary>The name that Windows uses for the app, such as MSTeams.</summary>
        public string Name { get; private set; }
        public string Version { get; private set; }

        /// <summary>True for a file in this format, by its name.</summary>
        public static bool IsName(string path)
        {
            return new[] { ".msix", ".appx" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
        }

        /// <exception cref="InstallerException">It is damaged, or a bundle of more than one package.</exception>
        public static StorePackage Read(string path)
        {
            return Open(path, archive =>
            {
                ZipArchiveEntry entry = archive.GetEntry("AppxManifest.xml");
                if (entry == null || entry.Length > LongestManifest) { throw NotReadable(path, null); }
                // A DTD can name other files, so it is refused.
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
                using (Stream stream = entry.Open())
                using (XmlReader reader = XmlReader.Create(stream, settings))
                {
                    XElement root = XDocument.Load(reader).Root;
                    XElement identity = root.Element(root.Name.Namespace + "Identity");
                    string name = (string)identity?.Attribute("Name") ?? "";
                    string version = (string)identity?.Attribute("Version") ?? "";
                    return name.Length > 0 && VersionText.Parse(version) != null
                        ? new StorePackage { Name = name, Version = version } : throw NotReadable(path, null);
                }
            });
        }

        /// <summary>Who signed it. Only Windows can say whether that signature is valid.</summary>
        internal static string ReadSigner(string path)
        {
            return Open(path, archive =>
            {
                ZipArchiveEntry entry = archive.GetEntry("AppxSignature.p7x");
                if (entry == null || entry.Length > LongestManifest) { throw NotReadable(path, null); }
                using (Stream stream = entry.Open())
                using (var memory = new MemoryStream())
                {
                    stream.CopyTo(memory);
                    var message = new SignedCms();
                    message.Decode(memory.ToArray().Skip(MarkLength).ToArray());
                    X509Certificate2 certificate = message.SignerInfos.Cast<SignerInfo>().FirstOrDefault()?.Certificate;
                    return certificate?.GetNameInfo(X509NameType.SimpleName, forIssuer: false)
                        ?? throw NotReadable(path, null);
                }
            });
        }

        private static T Open<T>(string path, Func<ZipArchive, T> read)
        {
            try
            {
                using (Stream stream = FileStore.OpenRead(path))
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    return read(archive);
                }
            }
            catch (Exception error) when (error is InvalidDataException || error is XmlException
                || error is CryptographicException)
            {
                throw NotReadable(path, error);
            }
        }

        private static InstallerException NotReadable(string path, Exception inner)
        {
            return new InstallerException(Path.GetFileName(path) + " is damaged, or not a package for one app in Store "
                + "format.", inner);
        }
    }
}
