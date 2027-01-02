using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace Packaging.Tests
{
    /// <summary>The folder src, for the tests that read the code.</summary>
    internal static class SourceFolder
    {
        /// <summary>Where the tests were built, or else beside or above the tests on another PC.</summary>
        public static string Path { get; } = Find(GetThisFile()) ?? Find(AppDomain.CurrentDomain.BaseDirectory)
            ?? throw new DirectoryNotFoundException("Put the folder src beside the folder of the tests.");

        private static string Find(string start)
        {
            for (string folder = System.IO.Path.GetDirectoryName(start); folder != null;
                folder = System.IO.Path.GetDirectoryName(folder))
            {
                string source = System.IO.Path.Combine(folder, "src");
                if (Directory.Exists(System.IO.Path.Combine(source, "Packaging.Wizard"))) { return source; }
            }
            return null;
        }

        private static string GetThisFile([CallerFilePath] string path = "") => path;
    }
}
