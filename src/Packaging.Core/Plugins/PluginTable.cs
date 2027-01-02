using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Packaging.Installers;
using Packaging.Packages;

namespace Packaging.Plugins
{
    /// <summary>One large number on top of a page. Choosing it shows only the rows that it counts.</summary>
    public sealed class PluginNumber
    {
        private PluginNumber() { }

        public string Title { get; private set; }
        /// <summary>A number, or words such as Not known.</summary>
        public string Value { get; private set; }
        /// <summary>What it counts, in one sentence.</summary>
        public string Text { get; private set; }
        /// <summary>The tag of the rows that it counts. Empty when there are none to show.</summary>
        public string Tag { get; private set; }

        internal static PluginNumber Read(JObject data, string place)
        {
            PluginJson json = PluginJson.Read(data, "A number in " + place, "title", "value", "text", "tag");
            return new PluginNumber
            {
                Title = json.GetText("title", 60, isRequired: true),
                Value = json.GetText("value", 40, isRequired: true),
                Text = json.GetText("text", 300), Tag = json.GetText("tag", 40)
            };
        }
    }

    public sealed class PluginColumn
    {
        public const string Text = "text";
        public const string Number = "number";
        public const string Version = "version";

        private PluginColumn() { }

        public string Key { get; private set; }
        public string Title { get; private set; }
        /// <summary>Decides how the column sorts.</summary>
        public string Kind { get; private set; }

        internal static PluginColumn Read(JObject data, string place)
        {
            PluginJson json = PluginJson.Read(data, "A column in " + place, "key", "title", "kind");
            var column = new PluginColumn
            {
                Key = json.GetText("key", 40, isRequired: true), Title = json.GetText("title", 60, isRequired: true),
                Kind = json.GetChoice("kind", Text, Number, Version)
            };
            return PluginField.IsKey(column.Key) ? column
                : throw PluginJson.Refuse(place + " has a column with the wrong key " + column.Key);
        }
    }

    public sealed class PluginTableRow
    {
        private PluginTableRow() { }

        /// <summary>For each column its text. A column without one is missing here.</summary>
        public IReadOnlyDictionary<string, string> Cells { get; private set; }
        /// <summary>success, warning, error or info.</summary>
        public string State { get; private set; }
        /// <summary>Which of the numbers on top count this row.</summary>
        public IReadOnlyList<string> Tags { get; private set; }
        /// <summary>More about the row, for when it is selected.</summary>
        public string Detail { get; private set; }

        public string this[string column] => Cells.TryGetValue(column, out string text) ? text : "";

        internal static PluginTableRow Read(JObject data, string place)
        {
            PluginJson json = PluginJson.Read(data, "A row of the table in " + place, "cells", "state", "tags",
                "detail");
            return new PluginTableRow
            {
                Cells = json.GetValues("cells", PluginTable.MostColumns, 500),
                State = json.GetChoice("state", "info", "success", "warning", "error"),
                Tags = json.GetTexts("tags", 40), Detail = json.GetText("detail", 4000)
            };
        }
    }

    /// <summary>A table on a plugin's page. The window searches, sorts and exports it without asking the plugin.</summary>
    public sealed class PluginTable
    {
        internal const int MostColumns = 20;
        private const int MostRows = 5000;

        private PluginTable() { }

        public IReadOnlyList<PluginColumn> Columns { get; private set; }
        public IReadOnlyList<PluginTableRow> Rows { get; private set; }

        internal static PluginTable Read(JObject data, string place)
        {
            string here = "The table in " + place;
            PluginJson json = PluginJson.Read(data, here, "columns", "rows");
            var table = new PluginTable
            {
                Columns = json.GetObjects("columns", column => PluginColumn.Read(column, here)),
                Rows = json.GetObjects("rows", row => PluginTableRow.Read(row, place))
            };
            List<string> keys = table.Columns.Select(column => column.Key).ToList();
            if (keys.Count == 0 || keys.Count > MostColumns || keys.Distinct().Count() < keys.Count)
            {
                throw PluginJson.Refuse(here + " needs 1 to " + MostColumns + " columns with different keys");
            }
            if (table.Rows.Count > MostRows)
            {
                throw PluginJson.Refuse(here + " has more than " + MostRows + " rows");
            }
            string unknown = table.Rows.SelectMany(row => row.Cells.Keys).FirstOrDefault(key => !keys.Contains(key));
            return unknown == null ? table : throw PluginJson.Refuse(here + " has no column " + unknown);
        }

        /// <summary>The rows with this tag that hold every word, in any column.</summary>
        public IReadOnlyList<PluginTableRow> Find(string tag, string words)
        {
            string[] wanted = words.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return Rows.Where(row => (tag.Length == 0 || row.Tags.Contains(tag)) && wanted.All(word =>
                row.Cells.Values.Any(text => text.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0)))
                .ToList();
        }

        /// <summary>Sorts by one column. What is not a number or a version there comes last, either way.</summary>
        public static IReadOnlyList<PluginTableRow> Sort(IReadOnlyList<PluginTableRow> rows, PluginColumn column,
            bool isDescending)
        {
            if (column.Kind == PluginColumn.Text)
            {
                return Order(rows.Where(row => row[column.Key].Length > 0), row => row[column.Key],
                    StringComparer.CurrentCultureIgnoreCase, isDescending)
                    .Concat(rows.Where(row => row[column.Key].Length == 0)).ToList();
            }
            List<KeyValuePair<PluginTableRow, Version>> values = rows.Select(row =>
                new KeyValuePair<PluginTableRow, Version>(row, ReadValue(row[column.Key], column.Kind))).ToList();
            return Order(values.Where(pair => pair.Value != null), pair => pair.Value, Comparer<Version>.Default,
                isDescending).Concat(values.Where(pair => pair.Value == null)).Select(pair => pair.Key).ToList();
        }

        private static IEnumerable<T> Order<T, TKey>(IEnumerable<T> rows, Func<T, TKey> key, IComparer<TKey> comparer,
            bool isDescending)
        {
            return isDescending ? rows.OrderByDescending(key, comparer) : rows.OrderBy(key, comparer);
        }

        /// <summary>Reads what the cell starts with, such as the 9 in "9 of 120". Null when that is no number.</summary>
        private static Version ReadValue(string text, string kind)
        {
            if (text.Length == 0 || !char.IsDigit(text[0])) { return null; }
            if (kind == PluginColumn.Version) { return VersionText.Parse(text); }
            string digits = new string(text.TakeWhile(char.IsDigit).ToArray());
            return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                ? new Version(number, 0) : null;
        }

        /// <summary>The rows as a CSV file for Excel, in the order that they are given.</summary>
        public string Export(IReadOnlyList<PluginTableRow> rows)
        {
            var text = new StringBuilder();
            text.Append(string.Join(",", Columns.Select(column => Quote(column.Title)))).Append("\r\n");
            foreach (PluginTableRow row in rows)
            {
                text.Append(string.Join(",", Columns.Select(column => Quote(row[column.Key])))).Append("\r\n");
            }
            return text.ToString();
        }

        private static string Quote(string text)
        {
            // Excel would run a text that starts like this as a formula.
            if (text.Length > 0 && "=+-@\t\r".IndexOf(text[0]) >= 0) { text = "'" + text; }
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }
    }
}
