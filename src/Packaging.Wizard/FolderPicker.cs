using System;
using System.Runtime.InteropServices;

namespace Packaging.Wizard
{
    /// <summary>
    /// Windows' own dialog to pick a folder, with a box to type or paste a path. .NET Framework only has the old one
    /// with the folder tree, where a folder on the network is hard to reach.
    /// </summary>
    internal static class FolderPicker
    {
        // The names and numbers are the ones of Windows, from shobjidl_core.h.
        private const uint PickFolders = 0x20;
        private const uint OnlyRealFolders = 0x40;
        private const uint MustExist = 0x800;
        private const uint FilePath = 0x80058000;
        private const int Cancelled = unchecked((int)0x800704C7);

        /// <param name="title">The title of the dialog.</param>
        /// <param name="start">The folder to start in, or null for the one that was used last.</param>
        /// <returns>The full path, or null when nothing was picked.</returns>
        public static string Pick(string title, string start)
        {
            var dialog = (IFileDialog)new FileOpenDialog();
            try
            {
                dialog.GetOptions(out uint options);
                dialog.SetOptions(options | PickFolders | OnlyRealFolders | MustExist);
                dialog.SetTitle(title);
                Guid itemId = typeof(IShellItem).GUID;
                // A folder that can't be opened is no reason to stop. The dialog then starts where it likes.
                if (start != null
                    && SHCreateItemFromParsingName(start, IntPtr.Zero, ref itemId, out IShellItem item) == 0)
                {
                    dialog.SetFolder(item);
                }
                int answer = dialog.Show(GetActiveWindow());
                if (answer == Cancelled) { return null; }
                Marshal.ThrowExceptionForHR(answer);
                dialog.GetResult(out IShellItem picked);
                picked.GetDisplayName(FilePath, out string path);
                return path;
            }
            finally
            {
                Marshal.FinalReleaseComObject(dialog);
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id,
            out IShellItem item);

        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        private class FileOpenDialog { }

        // Windows finds a method by its place in the list, so the ones that are not used have to stay.
        [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(uint count, IntPtr types);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem folder);
            void SetFolder(IShellItem folder);
            void GetFolder(out IShellItem folder);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr context, ref Guid handler, ref Guid id, out IntPtr result);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        }
    }
}
