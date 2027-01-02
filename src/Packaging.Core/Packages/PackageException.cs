using System;

namespace Packaging.Packages
{
    /// <summary>The package can't be made or used as asked. The message says why, for the packager.</summary>
    public sealed class PackageException : Exception
    {
        public PackageException(string message) : base(message) { }
        public PackageException(string message, Exception inner) : base(message, inner) { }
    }
}
