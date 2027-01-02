using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Packaging.Installers
{
    /// <summary>The few functions of Windows Installer that the tool needs. All of them only read.</summary>
    internal static class MsiNative
    {
        public const int Success = 0;
        public const int MoreData = 234;
        public const int NoMoreItems = 259;
        public const int ReadOnly = 0;
        
        public const int TemplateProperty = 7;

        [DllImport("msi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern int MsiOpenDatabaseW(string path, IntPtr mode, out int database);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern int MsiDatabaseOpenViewW(int database, string query, out int view);

        [DllImport("msi.dll", ExactSpelling = true)]
        public static extern int MsiViewExecute(int view, int record);

        [DllImport("msi.dll", ExactSpelling = true)]
        public static extern int MsiViewFetch(int view, out int record);

        [DllImport("msi.dll", ExactSpelling = true)]
        public static extern int MsiRecordGetFieldCount(int record);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern int MsiRecordGetStringW(int record, int field, StringBuilder value, ref int length);

        [DllImport("msi.dll", ExactSpelling = true)]
        public static extern int MsiCloseHandle(int handle);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern int MsiGetSummaryInformationW(int database, string path, int updates, out int summary);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern int MsiSummaryInfoGetPropertyW(int summary, int property, out int type, out int number,
            out long time, StringBuilder value, ref int length);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern int MsiExtractPatchXMLDataW(string path, int reserved, StringBuilder xml, ref int length);
    }
}
