using System;
using System.ComponentModel;
using System.Globalization;

namespace Packaging.Wizard
{
    /// <summary>How something ended. The log uses the same names.</summary>
    internal enum ResultState { Success, Warning, Error, Info }

    /// <summary>How the work ended, for the result page and the log.</summary>
    internal sealed class WizardResult
    {
        public WizardResult(ResultState state, string heading, string text)
        {
            State = state;
            Heading = heading;
            Text = text;
        }

        public ResultState State { get; }
        public string Heading { get; }
        public string Text { get; }
        public string NextStep { get; set; } = "";
        /// <summary>The code that Windows returned, unchanged. Empty when there is none.</summary>
        public string Code { get; set; } = "";
        public int ExitCode { get; set; }
        /// <summary>True after a build, when the next thing can be another new package.</summary>
        public bool OffersAnother { get; set; }
    }

    /// <summary>A name and a value on the review page. Public, because WPF reads it.</summary>
    public sealed class Row
    {
        public Row(string setting, string value)
        {
            Setting = setting;
            Value = value;
        }

        public string Setting { get; }
        public string Value { get; }
    }

    /// <summary>A line that can be ticked. Public, because WPF reads it.</summary>
    public sealed class TickRow
    {
        internal TickRow(string key, string name, bool isChosen)
        {
            Key = key;
            Name = name;
            IsChosen = isChosen;
        }

        internal string Key { get; }
        public string Name { get; }
        public bool IsChosen { get; set; }
    }

    internal static class ErrorCodes
    {
        /// <summary>
        /// The Windows error code behind an error, such as 0x80070005 for access denied. Empty when there is only a
        /// general code that says nothing.
        /// </summary>
        public static string Get(Exception error)
        {
            Exception innermost = error.GetBaseException();
            if (innermost is Win32Exception windows)
            {
                return windows.NativeErrorCode.ToString(CultureInfo.InvariantCulture);
            }
            string code = "0x" + innermost.HResult.ToString("X8", CultureInfo.InvariantCulture);
            // What .NET gives every plain error.
            return code == "0x80131500" || code == "0x80131501" ? "" : code;
        }

        /// <summary>Words a code the same way on the screen and in the log.</summary>
        public static string GetText(ResultState state, string code)
        {
            if (code.Length == 0) { return ""; }
            return (state == ResultState.Error ? "Error code: " : "Code: ") + code;
        }
    }
}
