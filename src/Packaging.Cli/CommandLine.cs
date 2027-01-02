using System;
using System.Collections.Generic;
using System.Linq;

namespace Packaging.Cli
{
    /// <summary>The command line has a mistake. The message says which.</summary>
    internal sealed class UsageException : Exception
    {
        public UsageException(string message) : base(message) { }
    }

    /// <summary>Splits the command line into a command, its values and its options.</summary>
    internal sealed class CommandLine
    {
        private readonly Dictionary<string, List<string>> options =
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        private CommandLine() { }

        public string Command { get; private set; } = "";
        public List<string> Values { get; } = new List<string>();

        /// <param name="arguments">What was typed.</param>
        /// <param name="switches">Options without a value.</param>
        /// <param name="valueOptions">Options that take the next word as their value.</param>
        public static CommandLine Parse(string[] arguments, string[] switches, string[] valueOptions)
        {
            var line = new CommandLine();
            for (int index = 0; index < arguments.Length; index++)
            {
                string word = arguments[index];
                if (!word.StartsWith("--", StringComparison.Ordinal))
                {
                    if (line.Command.Length == 0) { line.Command = word.ToLowerInvariant(); }
                    else { line.Values.Add(word); }
                    continue;
                }
                // The form --note="" is the only way to give an empty value from Windows PowerShell.
                int equals = word.IndexOf('=');
                string attached = equals < 0 ? null : word.Substring(equals + 1);
                if (equals >= 0) { word = word.Substring(0, equals); }
                bool takesValue = valueOptions.Contains(word, StringComparer.OrdinalIgnoreCase);
                if (!takesValue && !switches.Contains(word, StringComparer.OrdinalIgnoreCase))
                {
                    throw new UsageException("Unknown option: " + word);
                }
                if (!takesValue && attached != null) { throw new UsageException(word + " takes no value"); }
                if (takesValue && attached == null)
                {
                    if (++index == arguments.Length) { throw new UsageException(word + " needs a value"); }
                    attached = arguments[index];
                }
                line.Add(word, attached ?? "");
            }
            return line;
        }

        public bool Has(string option) => options.ContainsKey(option);

        /// <summary>The value of an option, or null when it was not given.</summary>
        public string Get(string option) => options.TryGetValue(option, out List<string> values) ? values[0] : null;

        /// <summary>Every value of an option that can be given more than once.</summary>
        public IReadOnlyList<string> GetAll(string option)
        {
            return options.TryGetValue(option, out List<string> values) ? values : new List<string>();
        }

        /// <summary>Stops when an option was given that this command does not use.</summary>
        public void Allow(params string[] names)
        {
            string wrong = options.Keys.FirstOrDefault(name => !names.Contains(name, StringComparer.OrdinalIgnoreCase));
            if (wrong != null) { throw new UsageException(wrong + " does not work with " + Command); }
        }

        private void Add(string option, string value)
        {
            if (!options.ContainsKey(option)) { options[option] = new List<string>(); }
            options[option].Add(value);
        }
    }
}
