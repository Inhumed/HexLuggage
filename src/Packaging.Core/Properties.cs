using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Packaging.Core.Tests")]
// The plugin that prepares installers reads its rules as strictly as the tool reads a plugin.
[assembly: InternalsVisibleTo("PrepareInstaller")]
[assembly: InternalsVisibleTo("ImportPackages")]
