using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Packaging.Files;

namespace Packaging.Installers
{
    /// <summary>One package that a WiX bundle installs.</summary>
    public sealed class BundlePackage
    {
        /// <summary>Msi, Msp, Exe or Msu.</summary>
        public string Kind { get; set; }
        public string FileName { get; set; }
        /// <summary>Name of the file inside the bundle's own cabinet.</summary>
        public string StoredName { get; set; }
    }

    /// <summary>
    /// Reads the .wixburn part of a bundle. It says where the cabinets are that hold the bundle's files.
    /// </summary>
    public sealed class WixBundle
    {
        private const uint Magic = 0x00f14300;
        private const int HeaderSize = 52;
        private const int CabinetFormat = 1;

        public string BundleId { get; private set; }
        /// <summary>Start and length of each cabinet. The first holds the bundle's own description.</summary>
        public IReadOnlyList<Tuple<long, long>> Cabinets { get; private set; }

        /// <summary>Returns the bundle's description of itself, or null when the program is not a bundle.</summary>
        public static WixBundle TryRead(ProgramFile program)
        {
            ProgramSection section = program.FindSection(".wixburn");
            if (section == null || section.Size < HeaderSize) { return null; }
            byte[] data = program.ReadBytes(section.Offset, (int)Math.Min(section.Size, 4096));
            if (BitConverter.ToUInt32(data, 0) != Magic) { return null; }

            var id = new byte[16];
            Array.Copy(data, 8, id, 0, id.Length);
            return new WixBundle
            {
                BundleId = new Guid(id).ToString("B").ToUpperInvariant(),
                Cabinets = ReadCabinets(data)
            };
        }

        private static IReadOnlyList<Tuple<long, long>> ReadCabinets(byte[] data)
        {
            var cabinets = new List<Tuple<long, long>>();
            long programSize = BitConverter.ToUInt32(data, 24);
            long signatureOffset = BitConverter.ToUInt32(data, 32);
            long signatureSize = BitConverter.ToUInt32(data, 36);
            int count = (int)BitConverter.ToUInt32(data, 44);
            if (BitConverter.ToUInt32(data, 40) != CabinetFormat) { return cabinets; }

            long offset = programSize;
            for (int index = 0; index < count && 48 + index * 4 + 4 <= data.Length; index++)
            {
                long size = BitConverter.ToUInt32(data, 48 + index * 4);
                if (size > 0) { cabinets.Add(Tuple.Create(offset, size)); }
                offset += size;
                // A signed bundle has the program's own signature between the first and the second cabinet.
                if (index == 0 && signatureOffset > 0) { offset = signatureOffset + signatureSize; }
            }
            return cabinets;
        }

        /// <summary>Reads the packages from the bundle's description, the file named 0 in its first cabinet.</summary>
        public static IReadOnlyList<BundlePackage> ReadPackages(string manifestPath)
        {
            XElement root;
            using (Stream stream = FileStore.OpenRead(manifestPath)) { root = XElement.Load(stream); }
            // The names are the same in every WiX version, but the XML namespace is not.
            Dictionary<string, XElement> payloads = root.Elements()
                .Where(element => element.Name.LocalName == "Payload")
                .ToDictionary(element => (string)element.Attribute("Id"));

            var packages = new List<BundlePackage>();
            foreach (XElement entry in root.Elements().Where(e => e.Name.LocalName == "Chain").Elements())
            {
                string kind = entry.Name.LocalName;
                if (!kind.EndsWith("Package", StringComparison.Ordinal)) { continue; }
                string id = entry.Elements().Where(e => e.Name.LocalName == "PayloadRef")
                    .Select(e => (string)e.Attribute("Id")).FirstOrDefault();
                XElement payload = id != null && payloads.ContainsKey(id) ? payloads[id] : null;
                packages.Add(new BundlePackage
                {
                    Kind = kind.Substring(0, kind.Length - "Package".Length),
                    FileName = Path.GetFileName(((string)payload?.Attribute("FilePath") ?? "").Replace('\\', '/')),
                    StoredName = (string)payload?.Attribute("SourcePath") ?? ""
                });
            }
            return packages;
        }
    }
}
