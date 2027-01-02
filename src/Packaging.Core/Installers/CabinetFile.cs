using System;
using System.IO;
using System.Runtime.InteropServices;
using Packaging.Files;

namespace Packaging.Installers
{
    /// <summary>Unpacks a cabinet file with the code that is part of Windows.</summary>
    internal static class CabinetFile
    {
        private const uint FileInCabinet = 0x11;
        private const uint NeedNewCabinet = 0x12;
        private const uint FileExtracted = 0x13;
        private const uint Continue = 0;
        private const uint Abort = 0;
        private const uint Extract = 1;
        private const uint NotSupported = 50;
        // The name comes first, followed by the size, an error, a date, a time and the attributes.
        private static readonly int TargetPosition = IntPtr.Size + 14;

        private delegate uint Callback(IntPtr context, uint notification, IntPtr first, IntPtr second);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupIterateCabinetW(string cabinet, int reserved, Callback handler, IntPtr context);

        /// <summary>Unpacks every file. Returns false when the cabinet is damaged, incomplete or not safe.</summary>
        public static bool TryUnpack(string cabinet, string targetFolder)
        {
            string root = Path.GetFullPath(targetFolder);
            FileStore.CreateFolder(root);
            Exception failure = null;
            uint Handle(IntPtr context, uint notification, IntPtr first, IntPtr second)
            {
                try
                {
                    switch (notification)
                    {
                        case FileInCabinet: return ChooseTarget(first, root);
                        case FileExtracted: return (uint)Marshal.ReadInt32(first, 2 * IntPtr.Size);
                        // The rest of the files are in another cabinet, which is not here.
                        case NeedNewCabinet: return NotSupported;
                        default: return Continue;
                    }
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    // An exception can't pass through Windows' own code, so it is thrown again below.
                    failure = error;
                    return notification == FileInCabinet ? Abort : NotSupported;
                }
            }

            Callback handler = Handle;
            bool isUnpacked = SetupIterateCabinetW(cabinet, 0, handler, IntPtr.Zero);
            GC.KeepAlive(handler);
            if (failure != null) { throw new IOException("Unpacking failed: " + failure.Message, failure); }
            return isUnpacked;
        }

        private static uint ChooseTarget(IntPtr file, string root)
        {
            string target = FileStore.GetSafeTarget(root, Marshal.PtrToStringUni(Marshal.ReadIntPtr(file)));
            if (target == null) { return Abort; }
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            char[] text = (target + '\0').ToCharArray();
            Marshal.Copy(text, 0, IntPtr.Add(file, TargetPosition), text.Length);
            return Extract;
        }
    }
}
