using System;
using Packaging.Installers;

namespace Packaging.Packages
{
    /// <summary>
    /// The MSI property that accepts a license for every user. Without it, the app asks each user at its first start.
    /// </summary>
    public sealed class MsiLicense
    {
        // From Adobe's list of properties: with YES, the license doesn't appear at the first start.
        private static readonly MsiLicense Acrobat = new MsiLicense("Adobe Acrobat", "Adobe", "EULA_ACCEPT", "YES");

        private readonly string product;
        private readonly string maker;

        private MsiLicense(string product, string maker, string property, string value)
        {
            this.product = product;
            this.maker = maker;
            Property = property;
            Value = value;
        }

        public string Property { get; }
        public string Value { get; }

        /// <summary>The license of the app in this MSI, or null when we don't know how to accept it.</summary>
        public static MsiLicense Find(Source source)
        {
            bool isKnown = source.Main.Name.Value.StartsWith(Acrobat.product, StringComparison.OrdinalIgnoreCase)
                && source.Main.Publisher.Value.StartsWith(Acrobat.maker, StringComparison.OrdinalIgnoreCase);
            return isKnown ? Acrobat : null;
        }
    }
}
