using System;

namespace Packaging.Packages
{
    public static class ToolInfo
    {
        public static Version Version
        {
            get
            {
                Version version = typeof(ToolInfo).Assembly.GetName().Version;
                return new Version(version.Major, version.Minor, version.Build);
            }
        }
    }
}
