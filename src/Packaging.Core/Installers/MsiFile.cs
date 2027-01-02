using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Packaging.Files;

namespace Packaging.Installers
{
    /// <summary>
    /// Reads the tables of an MSI with Windows Installer itself, without installing anything.
    /// </summary>
    public sealed class MsiFile : IDisposable
    {
        // Windows Installer does not open longer paths, with or without the long path prefix.
        private const int LongestPath = 259;

        private readonly string copy;
        private int database;

        private MsiFile(string path)
        {
            string full = LongPath.Shorten(LongPath.Extend(path));
            if (full.Length > LongestPath)
            {
                copy = Path.Combine(Path.GetTempPath(), "packager-" + Guid.NewGuid().ToString("N") + ".msi");
                FileStore.CopyFile(full, copy);
                full = copy;
            }
            int result = MsiNative.MsiOpenDatabaseW(full, (IntPtr)MsiNative.ReadOnly, out database);
            if (result != MsiNative.Success)
            {
                Dispose();
                throw new InstallerException(string.Format(CultureInfo.InvariantCulture,
                    "Windows Installer can't open {0} (error {1}).", Path.GetFileName(path), result));
            }
        }

        public static MsiFile Open(string path) => new MsiFile(path);

        /// <summary>Returns the rows of a query. A table that the MSI does not have gives no rows.</summary>
        public IReadOnlyList<string[]> Query(string table, params string[] columns)
        {
            var rows = new List<string[]>();
            if (!HasTable(table)) { return rows; }
            string query = "SELECT " + string.Join(", ", columns.Select(name => "`" + name + "`"))
                + " FROM `" + table + "`";
            return Run(query);
        }

        public bool HasTable(string name)
        {
            return Run("SELECT `Name` FROM `_Tables`").Any(row => row[0] == name);
        }

        /// <summary>Every property and its default value.</summary>
        public IReadOnlyDictionary<string, string> GetProperties()
        {
            return Query("Property", "Property", "Value").ToDictionary(row => row[0], row => row[1]);
        }

        /// <summary>x86, x64 or arm64, from the platform that the MSI names in its summary.</summary>
        public string GetArchitecture()
        {
            Check(MsiNative.MsiGetSummaryInformationW(database, null, 0, out int summary));
            try
            {
                var text = new StringBuilder(256);
                int length = text.Capacity;
                Check(MsiNative.MsiSummaryInfoGetPropertyW(summary, MsiNative.TemplateProperty, out _, out _, out _,
                    text, ref length));
                string platform = text.ToString().Split(';')[0].Trim();
                switch (platform.ToUpperInvariant())
                {
                    case "X64":
                    case "AMD64": return "x64";
                    case "ARM64": return "arm64";
                    case "INTEL64": return "ia64";
                    // An empty platform means Intel, which is 32-bit.
                    default: return "x86";
                }
            }
            finally
            {
                MsiNative.MsiCloseHandle(summary);
            }
        }

        /// <summary>Reads which product a patch is for and the version it leads to.</summary>
        public static MsiPatchInfo ReadPatch(string path)
        {
            int length = 0;
            int result = MsiNative.MsiExtractPatchXMLDataW(path, 0, null, ref length);
            var xml = new StringBuilder(length + 1);
            length = xml.Capacity;
            if (result == MsiNative.Success || result == MsiNative.MoreData)
            {
                result = MsiNative.MsiExtractPatchXMLDataW(path, 0, xml, ref length);
            }
            if (result != MsiNative.Success)
            {
                throw new InstallerException(string.Format(CultureInfo.InvariantCulture,
                    "Windows Installer can't read the patch {0} (error {1}).", Path.GetFileName(path), result));
            }
            return MsiPatchInfo.Parse(xml.ToString());
        }

        public void Dispose()
        {
            if (database != 0) { MsiNative.MsiCloseHandle(database); }
            database = 0;
            if (copy != null && FileStore.FileExists(copy)) { FileStore.DeleteFile(copy); }
        }

        private List<string[]> Run(string query)
        {
            var rows = new List<string[]>();
            Check(MsiNative.MsiDatabaseOpenViewW(database, query, out int view));
            try
            {
                Check(MsiNative.MsiViewExecute(view, 0));
                while (true)
                {
                    int result = MsiNative.MsiViewFetch(view, out int record);
                    if (result == MsiNative.NoMoreItems) { return rows; }
                    Check(result);
                    try { rows.Add(ReadRow(record)); }
                    finally { MsiNative.MsiCloseHandle(record); }
                }
            }
            finally
            {
                MsiNative.MsiCloseHandle(view);
            }
        }

        private static string[] ReadRow(int record)
        {
            var row = new string[MsiNative.MsiRecordGetFieldCount(record)];
            for (int index = 0; index < row.Length; index++)
            {
                var text = new StringBuilder(256);
                int length = text.Capacity;
                int result = MsiNative.MsiRecordGetStringW(record, index + 1, text, ref length);
                if (result == MsiNative.MoreData)
                {
                    text.Capacity = ++length;
                    result = MsiNative.MsiRecordGetStringW(record, index + 1, text, ref length);
                }
                Check(result);
                row[index] = text.ToString();
            }
            return row;
        }

        private static void Check(int result)
        {
            if (result == MsiNative.Success) { return; }
            throw new InstallerException(string.Format(CultureInfo.InvariantCulture,
                "Windows Installer could not read the file (error {0}).", result));
        }
    }

    /// <summary>What a patch says about itself.</summary>
    public sealed class MsiPatchInfo
    {
        public IReadOnlyList<string> ProductCodes { get; private set; }
        /// <summary>Empty when the patch does not change the version.</summary>
        public string UpdatedVersion { get; private set; }

        public static MsiPatchInfo Parse(string xml)
        {
            List<XElement> targets = XDocument.Parse(xml).Descendants()
                .Where(element => element.Name.LocalName == "TargetProduct").ToList();
            // A patch can hold a step for each older version. The highest result is where it ends up.
            string version = targets.Elements().Where(element => element.Name.LocalName == "UpdatedVersion")
                .Select(element => element.Value.Trim()).Where(text => text.Length > 0)
                .OrderByDescending(text => VersionText.Parse(text)).FirstOrDefault();
            return new MsiPatchInfo
            {
                UpdatedVersion = version ?? "",
                ProductCodes = targets.Elements().Where(element => element.Name.LocalName == "TargetProductCode")
                    .Select(element => element.Value.Trim().ToUpperInvariant()).Distinct().ToList()
            };
        }
    }
}
