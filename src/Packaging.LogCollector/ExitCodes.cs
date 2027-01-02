using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Packaging.LogCollector
{
    /// <summary>What a code means and what to do, from docs/exit-codes.md.</summary>
    internal static class ExitCodes
    {
        private static readonly Dictionary<int, string[]> Known = Read();

        private static Dictionary<int, string[]> Read()
        {
            using (var reader = new StreamReader(typeof(ExitCodes).Assembly.GetManifestResourceStream("exit-codes.md")))
            {
                // | 70001 | What it means | What to do |
                return reader.ReadToEnd().Split('\n').Select(line => line.Trim().Trim('|').Split('|')
                    .Select(cell => cell.Trim().Replace("`", "")).ToArray())
                    .Where(cells => cells.Length == 3 && int.TryParse(cells[0], out _))
                    // No result is from Detect, so here such a code is the installer's own.
                    .Where(cells => !cells[1].StartsWith("Detect only", StringComparison.Ordinal))
                    .ToDictionary(cells => int.Parse(cells[0], CultureInfo.InvariantCulture), cells => cells);
            }
        }

        public static string GetMeaning(int code)
        {
            if (Known.TryGetValue(code, out string[] cells)) { return cells[1]; }
            // Windows Installer's own codes. Windows has a sentence for each of them, in its own language.
            return code >= 1601 && code <= 1654 ? "From Windows Installer: " + new Win32Exception(code).Message.Trim()
                : "From the installer itself. Its maker explains it";
        }

        public static string GetAdvice(int code)
        {
            return Known.TryGetValue(code, out string[] cells) ? cells[2]
                : "Look at the lines below, or at the whole log on one of the PCs";
        }
    }
}
