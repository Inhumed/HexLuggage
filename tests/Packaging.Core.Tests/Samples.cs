using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Packaging.Tests
{
    /// <summary>Makes the smallest files that look like an installer. None of them can run.</summary>
    internal static class Samples
    {
        /// <summary>A program with one part that holds a text, and files added behind it.</summary>
        public static byte[] Program(string inside, string added = "", string section = ".text", byte[] data = null)
        {
            const int headerStart = 64;
            const int dataStart = 512;
            byte[] content = data ?? Encoding.ASCII.GetBytes("\0" + inside + "\0");
            var file = new byte[dataStart + content.Length];
            file[0] = (byte)'M';
            file[1] = (byte)'Z';
            file[60] = headerStart;
            Encoding.ASCII.GetBytes("PE").CopyTo(file, headerStart);
            BitConverter.GetBytes((ushort)0x14C).CopyTo(file, headerStart + 4);
            file[headerStart + 6] = 1; // one part
            int table = headerStart + 24;
            Encoding.ASCII.GetBytes(section).CopyTo(file, table);
            BitConverter.GetBytes(content.Length).CopyTo(file, table + 16);
            BitConverter.GetBytes(dataStart).CopyTo(file, table + 20);
            content.CopyTo(file, dataStart);
            return file.Concat(Encoding.ASCII.GetBytes(added)).ToArray();
        }

        /// <summary>The .wixburn part of a bundle.</summary>
        public static byte[] BundleHeader(Guid id, int programSize, int signatureOffset, int signatureSize,
            params int[] cabinets)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(0x00f14300u);
                writer.Write(2);
                writer.Write(id.ToByteArray());
                writer.Write(programSize);
                writer.Write(0);
                writer.Write(signatureOffset);
                writer.Write(signatureSize);
                writer.Write(1);
                writer.Write(cabinets.Length);
                foreach (int size in cabinets) { writer.Write(size); }
                writer.Write(new byte[16]);
                return stream.ToArray();
            }
        }

        /// <summary>Makes a real MSI without files, with Windows Installer itself.</summary>
        public static void WriteMsi(string path, IDictionary<string, string> properties, params string[] more)
        {
            const int createNew = 3;
            dynamic installer = Activator.CreateInstance(Type.GetTypeFromProgID("WindowsInstaller.Installer"));
            dynamic database = installer.OpenDatabase(path, createNew);
            var commands = new List<string>
            {
                "CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` LONGCHAR NOT NULL LOCALIZABLE "
                    + "PRIMARY KEY `Property`)"
            };
            commands.AddRange(properties.Select(pair =>
                "INSERT INTO `Property` (`Property`, `Value`) VALUES ('" + pair.Key + "', '" + pair.Value + "')"));
            foreach (string command in commands.Concat(more))
            {
                dynamic view = database.OpenView(command);
                view.Execute();
                view.Close();
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(view);
            }
            dynamic summary = database.SummaryInformation(1);
            summary.Property[7] = "x64;1033";
            summary.Persist();
            database.Commit();
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(summary);
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(database);
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(installer);
        }

        /// <summary>Puts a file in a cabinet with the program that is part of Windows. Returns the cabinet.</summary>
        public static string WriteCabinet(string file)
        {
            string cabinet = file + ".cab";
            var start = new ProcessStartInfo("makecab.exe", "\"" + file + "\" \"" + cabinet + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using (Process process = Process.Start(start))
            {
                process.WaitForExit();
                if (process.ExitCode != 0) { throw new IOException("makecab failed: " + process.ExitCode); }
            }
            return cabinet;
        }

        public static string WriteZip(string file, bool isCompressed)
        {
            string zip = file + ".zip";
            using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                archive.CreateEntryFromFile(file, Path.GetFileName(file),
                    isCompressed ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
            }
            return zip;
        }

        public static Dictionary<string, string> MsiProperties(string name = "Sample App")
        {
            return new Dictionary<string, string>
            {
                ["ProductName"] = name,
                ["ProductVersion"] = "1.2.3",
                ["Manufacturer"] = "Sample Inc.",
                ["ProductCode"] = "{11111111-2222-3333-4444-555555555555}",
                ["DESKTOPICON"] = "1"
            };
        }
    }
}
