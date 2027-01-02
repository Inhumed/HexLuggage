using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using Packaging.Files;

namespace Packaging.AppDiscovery
{
    /// <summary>
    /// A report as columns and rows, whoever made it. Only the names of the columns are known before somebody chose
    /// them, and a column that nobody chose is never kept.
    /// </summary>
    internal sealed class ReportFile
    {
        // A report often starts with a title and a date. The names of the columns come after that.
        private const int MostLinesBefore = 30;

        internal const string IsExcel = "This is an Excel file. Save it as CSV in Excel first.";

        private readonly string path;
        private readonly bool isXml;
        private readonly string rowPath;
        private readonly int headerLine;

        private ReportFile(string path, bool isXml, string rowPath, int headerLine, IReadOnlyList<string> columns)
        {
            this.path = path;
            this.isXml = isXml;
            this.rowPath = rowPath;
            this.headerLine = headerLine;
            Columns = columns;
        }

        public IReadOnlyList<string> Columns { get; }

        /// <summary>Finds the rows and the names of the columns.</summary>
        /// <exception cref="InvalidDataException">There are none.</exception>
        public static ReportFile Open(string path)
        {
            bool isXml = Path.GetExtension(path).Equals(".xml", StringComparison.OrdinalIgnoreCase);
            if (Path.GetExtension(path).StartsWith(".xls", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(IsExcel);
            }
            string rowPath = isXml ? XmlRows.FindRow(path) : "";
            List<IReadOnlyList<KeyValuePair<string, string>>> start = (isXml ? XmlRows.Read(path, rowPath)
                : CsvRows.Read(path)).Take(MostLinesBefore).ToList();
            bool hasNames = isXml && start.Any(row => row.Select(cell => cell.Key).Distinct().Count() > 1);
            if (hasNames)
            {
                // A row leaves out what it doesn't have, so one row alone doesn't show all columns.
                return Check(new ReportFile(path, true, rowPath, -1, XmlRows.Read(path, rowPath)
                    .SelectMany(row => row.Select(cell => cell.Key)).Distinct().ToList()));
            }
            int widest = start.Count == 0 ? 0 : start.Max(row => row.Count(cell => cell.Value.Length > 0));
            int header = start.FindIndex(row => row.Count(cell => cell.Value.Length > 0) == widest);
            return Check(new ReportFile(path, isXml, rowPath, header, header < 0 ? new string[0]
                : start[header].Select(cell => cell.Value).ToArray()));
        }

        private static ReportFile Check(ReportFile report)
        {
            string[] names = report.Columns.Where(name => name.Length > 0).ToArray();
            if (names.Length == 0)
            {
                throw new InvalidDataException("The file has no rows with the names of apps in it.");
            }
            string twice = names.GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(group => group.Count() > 1)?.Key;
            return twice == null ? report
                : throw new InvalidDataException("The column " + twice + " is in the file twice, so nobody can tell "
                    + "which one is meant. Rename one of them.");
        }

        /// <summary>The cells of the chosen columns, row by row. The others are passed over.</summary>
        /// <param name="chosen">The names of columns. Empty for one that isn't there.</param>
        public IEnumerable<string[]> ReadRows(IReadOnlyList<string> chosen)
        {
            IEnumerable<IReadOnlyList<KeyValuePair<string, string>>> rows = isXml ? XmlRows.Read(path, rowPath)
                : CsvRows.Read(path);
            if (headerLine < 0)
            {
                foreach (IReadOnlyList<KeyValuePair<string, string>> row in rows)
                {
                    yield return chosen.Select(name => name.Length == 0 ? ""
                        : row.FirstOrDefault(cell => cell.Key == name).Value ?? "").ToArray();
                }
                yield break;
            }
            int[] places = chosen.Select(name => name.Length == 0 ? -1 : Columns.ToList().IndexOf(name)).ToArray();
            foreach (IReadOnlyList<KeyValuePair<string, string>> row in rows.Skip(headerLine + 1))
            {
                yield return places.Select(place => place < 0 || place >= row.Count ? "" : row[place].Value).ToArray();
            }
        }
    }

    /// <summary>Reads CSV as Excel and report programs write it.</summary>
    internal static class CsvRows
    {
        public static IEnumerable<IReadOnlyList<KeyValuePair<string, string>>> Read(string path)
        {
            char between = FindSeparator(path);
            using (StreamReader reader = Open(path))
            {
                var row = new List<KeyValuePair<string, string>>();
                var cell = new StringBuilder();
                bool isQuoted = false;
                void EndCell()
                {
                    row.Add(new KeyValuePair<string, string>("", cell.ToString().Trim()));
                    cell.Clear();
                }
                for (int next; (next = reader.Read()) >= 0;)
                {
                    var letter = (char)next;
                    if (isQuoted)
                    {
                        // Two quotes inside a quoted cell mean one.
                        if (letter != '"') { cell.Append(letter); }
                        else if (reader.Peek() == '"') { cell.Append((char)reader.Read()); }
                        else { isQuoted = false; }
                    }
                    else if (letter == '"' && cell.ToString().Trim().Length == 0) { isQuoted = true; }
                    else if (letter == between) { EndCell(); }
                    else if (letter == '\n')
                    {
                        EndCell();
                        if (row.Any(item => item.Value.Length > 0)) { yield return row; }
                        row = new List<KeyValuePair<string, string>>();
                    }
                    else if (letter != '\r') { cell.Append(letter); }
                }
                EndCell();
                if (isQuoted) { throw new InvalidDataException("The file ends in the middle of a cell."); }
                if (row.Any(item => item.Value.Length > 0)) { yield return row; }
            }
        }

        /// <summary>Excel writes the sign of the region, such as a semicolon.</summary>
        private static char FindSeparator(string path)
        {
            using (StreamReader reader = Open(path))
            {
                var start = new char[64 * 1024];
                string text = new string(start, 0, reader.ReadBlock(start, 0, start.Length));
                return new[] { ',', ';', '\t', '|' }.OrderByDescending(sign => text.Count(letter => letter == sign))
                    .First();
            }
        }

        private static StreamReader Open(string path)
        {
            Stream stream = FileStore.OpenRead(path);
            try
            {
                // Without a mark at the start, it is UTF-8 or, from an older program, the code page of this PC.
                Encoding encoding = IsUtf8(stream) ? new UTF8Encoding(false) : Encoding.Default;
                stream.Position = 0;
                return new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: true);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        private static bool IsUtf8(Stream stream)
        {
            var reader = new StreamReader(stream, new UTF8Encoding(false, true), true, 4096, leaveOpen: true);
            var part = new char[4096];
            try
            {
                while (reader.Read(part, 0, part.Length) > 0) { }
                return true;
            }
            catch (DecoderFallbackException) { return false; }
        }
    }

    /// <summary>
    /// Reads any XML with one element for each row. A cell is an attribute of that element, or an element in it
    /// without others inside.
    /// </summary>
    internal static class XmlRows
    {
        private sealed class Element
        {
            public string Path;
            public string Name;
            public bool HasElements;
            public readonly StringBuilder Text = new StringBuilder();
            public readonly List<KeyValuePair<string, string>> Cells = new List<KeyValuePair<string, string>>();
        }

        /// <summary>The element that comes most often with two cells or more. Empty when there is none.</summary>
        public static string FindRow(string path)
        {
            var found = new Dictionary<string, int>();
            foreach (Element element in Walk(path).Where(element => element.Cells.Count > 1))
            {
                found[element.Path] = found.TryGetValue(element.Path, out int count) ? count + 1 : 1;
            }
            return found.OrderByDescending(pair => pair.Value).Select(pair => pair.Key).FirstOrDefault() ?? "";
        }

        public static IEnumerable<IReadOnlyList<KeyValuePair<string, string>>> Read(string path, string rowPath)
        {
            return Walk(path).Where(element => element.Path == rowPath).Select(element => element.Cells);
        }

        private static IEnumerable<Element> Walk(string path)
        {
            // A report can name files or web addresses to read along. They are refused.
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true,
                IgnoreProcessingInstructions = true
            };
            using (Stream stream = FileStore.OpenRead(path))
            using (XmlReader reader = XmlReader.Create(stream, settings))
            {
                var open = new Stack<Element>();
                while (reader.Read())
                {
                    bool isEnd = reader.NodeType == XmlNodeType.EndElement;
                    if (reader.NodeType == XmlNodeType.Element)
                    {
                        // Excel leaves out empty cells there, so the columns would move.
                        if (reader.NamespaceURI == "urn:schemas-microsoft-com:office:spreadsheet")
                        {
                            throw new InvalidDataException(ReportFile.IsExcel);
                        }
                        isEnd = reader.IsEmptyElement;
                        open.Push(Start(reader, open.Count > 0 ? open.Peek() : null));
                    }
                    else if (open.Count > 0 && (reader.NodeType == XmlNodeType.Text
                        || reader.NodeType == XmlNodeType.CDATA)) { open.Peek().Text.Append(reader.Value); }
                    if (!isEnd) { continue; }
                    Element done = open.Pop();
                    if (open.Count > 0 && !done.HasElements)
                    {
                        open.Peek().Cells.Add(new KeyValuePair<string, string>(done.Name, done.Text.ToString().Trim()));
                    }
                    yield return done;
                }
            }
        }

        private static Element Start(XmlReader reader, Element parent)
        {
            if (parent != null) { parent.HasElements = true; }
            var element = new Element { Name = reader.LocalName, Path = parent?.Path + "/" + reader.LocalName };
            while (reader.MoveToNextAttribute())
            {
                bool isNamespace = reader.Prefix == "xmlns" || reader.Name == "xmlns";
                if (!isNamespace)
                {
                    element.Cells.Add(new KeyValuePair<string, string>(reader.LocalName, reader.Value.Trim()));
                }
            }
            reader.MoveToElement();
            return element;
        }
    }
}
