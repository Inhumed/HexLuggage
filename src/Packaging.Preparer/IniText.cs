using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Packaging.Files;

namespace Packaging.Preparer
{
    /// <summary>Changes one line of an .ini file, and keeps every other byte as it is.</summary>
    internal static class IniText
    {
        public static void Set(string path, string section, string name, string value)
        {
            byte[] data;
            using (Stream stream = FileStore.OpenRead(path))
            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                data = copy.ToArray();
            }
            Encoding encoding = FindEncoding(data);
            byte[] mark = encoding.GetPreamble();
            string text = SetIn(encoding.GetString(data, mark.Length, data.Length - mark.Length), section, name, value);
            FileStore.DeleteFile(path);
            using (var target = new FileStream(LongPath.Extend(path), FileMode.CreateNew))
            {
                foreach (byte[] part in new[] { mark, encoding.GetBytes(text) }) { target.Write(part, 0, part.Length); }
            }
        }

        private static Encoding FindEncoding(byte[] data)
        {
            var marked = new Encoding[] { new UTF8Encoding(true), Encoding.Unicode };
            return marked.FirstOrDefault(encoding => data.Take(encoding.GetPreamble().Length)
                .SequenceEqual(encoding.GetPreamble()))
                // Without a mark every byte becomes one letter and back again, whatever it stands for.
                ?? Encoding.GetEncoding("iso-8859-1");
        }

        internal static string SetIn(string text, string section, string name, string value)
        {
            string newLine = text.Contains("\r\n") || !text.Contains("\n") ? "\r\n" : "\n";
            List<string> lines = text.Split(new[] { newLine }, StringSplitOptions.None).ToList();
            int start = lines.FindIndex(line => IsSection(line, section));
            string entry = name + "=" + value;
            if (start < 0) { throw new RuleException("It has no part [" + section + "]."); }
            int next = lines.FindIndex(start + 1, line => line.TrimStart().StartsWith("[", StringComparison.Ordinal));
            int end = next < 0 ? lines.Count : next;
            int found = lines.FindIndex(start + 1, end - start - 1, line =>
                line.Split('=')[0].Trim().Equals(name, StringComparison.OrdinalIgnoreCase) && line.Contains("="));
            if (found < 0) { lines.Insert(start + 1, entry); }
            else { lines[found] = entry; }
            return string.Join(newLine, lines);
        }

        private static bool IsSection(string line, string section)
        {
            return line.Trim().Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase);
        }
    }
}
