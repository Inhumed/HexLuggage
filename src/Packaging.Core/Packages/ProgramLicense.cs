using System;
using System.Collections.Generic;
using Packaging.Installers;

namespace Packaging.Packages
{
    /// <summary>
    /// How a program without an installer remembers that a user accepted its license. Such a program asks every user the
    /// first time, and a script that starts it would wait for an answer that never comes.
    /// </summary>
    public sealed class ProgramLicense
    {
        private static readonly ProgramLicense Sysinternals = new ProgramLicense("The Sysinternals license is accepted",
            "EulaAccepted", @"Software\Sysinternals",
            // These two tools don't look at the value for all tools. Seen in a test with the real ones.
            @"Software\Sysinternals\ldmdump", @"Software\Sysinternals\Portmon");

        private ProgramLicense(string name, string valueName, params string[] keys)
        {
            Name = name;
            ValueName = valueName;
            Keys = keys;
        }

        public string Name { get; }
        /// <summary>The keys in each user's own part of the registry. The value is 1 when it was accepted.</summary>
        public IReadOnlyList<string> Keys { get; }
        public string ValueName { get; }

        /// <summary>The license of this program, or null when we don't know how it remembers the answer.</summary>
        public static ProgramLicense Find(Source source)
        {
            bool isKnown = source.Main.Publisher.Value.StartsWith("Sysinternals", StringComparison.OrdinalIgnoreCase);
            return isKnown ? Sysinternals : null;
        }
    }
}
