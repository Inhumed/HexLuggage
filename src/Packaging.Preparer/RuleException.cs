using System;

namespace Packaging.Preparer
{
    /// <summary>A rule stopped, because something is not as it expects.</summary>
    internal sealed class RuleException : Exception
    {
        public RuleException(string message, string key = "") : base(message) => Key = key;

        /// <summary>The field to correct. Empty when no other entry would help.</summary>
        public string Key { get; }
    }
}
