using System;
using System.Collections.Generic;

namespace Packaging.Installers
{
    public enum InstallerKind { Unknown, Msi, MsiPatch, WixBundle, InnoSetup, Nsis, InstallShield }

    /// <summary>How sure the tool is of a value it filled in.</summary>
    public enum Certainty { Missing, Suggested, Recognized }

    /// <summary>A value with where it came from, so the packager can judge it.</summary>
    public sealed class Finding
    {
        public Finding(string value, Certainty certainty, string source)
        {
            Value = value;
            Certainty = certainty;
            Source = source;
        }

        public string Value { get; }
        public Certainty Certainty { get; }
        public string Source { get; }

        public static Finding Missing { get; } = new Finding("", Certainty.Missing, "");

        /// <summary>A recognized value, or a missing one when the text is empty.</summary>
        public static Finding From(string value, string source)
        {
            string text = (value ?? "").Trim();
            return text.Length == 0 ? Missing : new Finding(text, Certainty.Recognized, source);
        }
    }

    /// <summary>What the tool read from one installer file.</summary>
    public sealed class InstallerInfo
    {
        public string Path { get; set; }
        public string FileName { get; set; }
        public InstallerKind Kind { get; set; }
        public Finding Name { get; set; } = Finding.Missing;
        public Finding Version { get; set; } = Finding.Missing;
        public Finding Publisher { get; set; } = Finding.Missing;
        public Finding Architecture { get; set; } = Finding.Missing;
        public string Sha256 { get; set; } = "";
        public Signature Signature { get; set; }

        /// <summary>Only for an MSI.</summary>
        public string ProductCode { get; set; } = "";
        /// <summary>
        /// Only for an MSI, its property ALLUSERS: 1 installs for the whole PC, 2 lets a property decide, and empty
        /// installs for the account that runs it.
        /// </summary>
        public string AllUsers { get; set; } = "";
        /// <summary>Only for an MSI: the property that changes the install folder.</summary>
        public Finding InstallFolderProperty { get; set; } = Finding.Missing;
        /// <summary>Only for an MSI: cabinet files that must sit beside it.</summary>
        public IReadOnlyList<string> OutsideCabinets { get; set; } = Array.Empty<string>();
        /// <summary>Only for a program: Windows starts it only with administrator rights.</summary>
        public bool NeedsAdministrator { get; set; }
        /// <summary>Only for a WiX bundle: the name of its key in Windows' list of installed apps.</summary>
        public string BundleId { get; set; } = "";
        /// <summary>The silent install arguments from the rule that prepared its folder.</summary>
        public Finding PreparedInstall { get; internal set; } = Finding.Missing;
        /// <summary>The silent uninstall arguments from that rule.</summary>
        public string PreparedUninstall { get; internal set; } = "";
        /// <summary>The name of the app in Store format that this program installs, from that rule.</summary>
        public string StoreApp { get; internal set; } = "";
        /// <summary>What the uninstall leaves behind, from that rule.</summary>
        public IReadOnlyList<string> AlsoRemove { get; internal set; } = Array.Empty<string>();
        /// <summary>Only for a WiX bundle: how many packages it installs.</summary>
        public int BundlePackageCount { get; set; }
    }

    /// <summary>The file can't be read as an installer.</summary>
    public sealed class InstallerException : Exception
    {
        public InstallerException(string message) : base(message) { }
        public InstallerException(string message, Exception inner) : base(message, inner) { }

        /// <summary>The files to choose from, when the folder holds more than one installer.</summary>
        public IReadOnlyList<string> Choices { get; set; } = Array.Empty<string>();
    }
}
