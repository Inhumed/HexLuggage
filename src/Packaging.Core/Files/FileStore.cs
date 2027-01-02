using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Packaging.Files
{
    /// <summary>
    /// The one place that touches files. Every method copes with paths past 260 characters.
    /// </summary>
    public static class FileStore
    {
        private const int ReplaceExisting = 1;
        private const int AccessDenied = 5;
        private const int FileInUse = 32;

        private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        // .NET Framework can't replace a file in one step, apart from File.Replace, which can stop halfway.
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool MoveFileExW(string source, string target, int flags);

        public static bool FileExists(string path) => File.Exists(LongPath.Extend(path));

        public static bool FolderExists(string path) => Directory.Exists(LongPath.Extend(path));

        /// <summary>True when the folder holds no files and no folders.</summary>
        public static bool IsEmptyFolder(string path)
        {
            return !Directory.EnumerateFileSystemEntries(LongPath.Extend(path)).Any();
        }

        public static long GetSize(string path) => new FileInfo(LongPath.Extend(path)).Length;

        public static void CreateFolder(string path) => Directory.CreateDirectory(LongPath.Extend(path));

        public static Stream OpenRead(string path)
        {
            return new FileStream(LongPath.Extend(path), FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        /// <summary>Reads a file. Tries again for a moment, because somebody else can be replacing it just now.</summary>
        public static string ReadText(string path) => ReadText(path, 50);

        /// <summary>Reads a file that another program has only just written. Waits longer when it is in use.</summary>
        public static string ReadNewText(string path) => ReadText(path, 200);

        private static string ReadText(string path, int pause)
        {
            string text = "";
            TryAgain(() => text = File.ReadAllText(LongPath.Extend(path), Utf8), () => FileExists(path), pause);
            return text;
        }

        /// <summary>
        /// Writes a file under a temporary name first, and then puts it in place in one step. So after a crash the old
        /// file or the new one is there, and never half a file or none.
        /// </summary>
        public static void WriteText(string path, string text)
        {
            string target = LongPath.Extend(path);
            string partial = target + ".new";
            CreateFolder(Path.GetDirectoryName(target));
            byte[] content = Utf8.GetBytes(text);
            using (var stream = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(content, 0, content.Length);
                // On the disk before it takes the old file's place. Otherwise a power loss could leave an empty one.
                stream.Flush(flushToDisk: true);
            }
            try { TryAgain(() => ReplaceFile(partial, target), () => File.Exists(partial)); }
            catch
            {
                File.Delete(partial);
                throw;
            }
        }

        private static void ReplaceFile(string source, string target)
        {
            if (MoveFileExW(source, target, ReplaceExisting)) { return; }
            var reason = new Win32Exception(Marshal.GetLastWin32Error());
            if (IsDenied(reason.NativeErrorCode)) { throw GetDenied(target); }
            throw new IOException(reason.Message + ": " + LongPath.Shorten(target), reason);
        }

        /// <summary>Copies one file and checks that the copy is the same. Never overwrites a file.</summary>
        public static void CopyFile(string source, string target)
        {
            CreateFolder(Path.GetDirectoryName(LongPath.Extend(target)));
            File.Copy(LongPath.Extend(source), LongPath.Extend(target), overwrite: false);
            // A copy of a read-only file would be read-only too, and then could not be replaced later.
            File.SetAttributes(LongPath.Extend(target), FileAttributes.Normal);
            if (GetHash(source) != GetHash(target))
            {
                throw new IOException("The copy is not the same as the original: " + LongPath.Shorten(target));
            }
        }

        /// <summary>Copies a folder with everything in it. Returns how many files were copied.</summary>
        public static int CopyFolder(string source, string target)
        {
            CreateFolder(target);
            IReadOnlyList<string> files = ListFiles(source);
            foreach (string relative in files)
            {
                CopyFile(Combine(source, relative), Combine(target, relative));
            }
            return files.Count;
        }

        /// <summary>Lists every file in a folder and its subfolders, as sorted paths inside that folder.</summary>
        public static IReadOnlyList<string> ListFiles(string folder)
        {
            string root = LongPath.Extend(folder).TrimEnd(Path.DirectorySeparatorChar);
            return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Select(file => file.Substring(root.Length + 1))
                .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static void DeleteFolder(string path)
        {
            var folder = new DirectoryInfo(LongPath.Extend(path));
            if (!folder.Exists) { return; }
            AllowDelete(folder);
            folder.Delete(recursive: true);
        }

        /// <summary>
        /// A read-only file can't be deleted. What is behind a link is not ours, so only the link itself goes. The
        /// .NET Framework itself stops with "The parameter is incorrect" when it meets a junction.
        /// </summary>
        private static void AllowDelete(DirectoryInfo folder)
        {
            if (IsLink(folder)) { return; }
            foreach (FileInfo file in folder.EnumerateFiles())
            {
                // Not through FileInfo: where that is denied, it says ArgumentException, which nobody expects. And only
                // where it is needed, because some may delete a file but not change what it is marked as.
                if (file.IsReadOnly) { File.SetAttributes(file.FullName, FileAttributes.Normal); }
            }
            foreach (DirectoryInfo inside in folder.GetDirectories())
            {
                if (IsLink(inside)) { inside.Delete(); } else { AllowDelete(inside); }
            }
        }

        private static bool IsLink(DirectoryInfo folder) => (folder.Attributes & FileAttributes.ReparsePoint) != 0;

        /// <summary>Returns false when it stays, for example because a program has one of its files open.</summary>
        public static bool TryDeleteFolder(string path)
        {
            try
            {
                DeleteFolder(path);
                return true;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>
        /// Puts a finished folder in the place of another one. When anything fails, what was there comes back.
        /// </summary>
        /// <param name="finished">The new folder, on the same drive or share.</param>
        /// <param name="target">Its place.</param>
        /// <param name="finish">What belongs to it and can still fail.</param>
        public static void ReplaceFolder(string finished, string target, Action finish = null)
        {
            string old = target + ".old";
            // From a time when this was cut off in between.
            if (FolderExists(old) && !FolderExists(target)) { MoveFolder(old, target); }
            DeleteFolder(old);
            if (FolderExists(target)) { MoveFolder(target, old); }
            try
            {
                MoveFolder(finished, target);
                finish?.Invoke();
            }
            catch
            {
                if (FolderExists(target)) { MoveFolder(target, finished); }
                if (FolderExists(old)) { MoveFolder(old, target); }
                throw;
            }
            // When a program has one of its files open, it goes the next time.
            TryDeleteFolder(old);
        }

        public static DateTime GetTime(string path) => File.GetLastWriteTime(LongPath.Extend(path));

        /// <summary>The names of the folders directly inside a folder. Empty when it is not there.</summary>
        public static IReadOnlyList<string> ListFolders(string folder)
        {
            if (!FolderExists(folder)) { return new string[0]; }
            return new DirectoryInfo(LongPath.Extend(folder)).GetDirectories().Select(entry => entry.Name)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The names of the files directly inside a folder.</summary>
        public static IReadOnlyList<string> ListFilesIn(string folder)
        {
            return new DirectoryInfo(LongPath.Extend(folder)).GetFiles().Select(entry => entry.Name)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static void DeleteFile(string path) => File.Delete(LongPath.Extend(path));

        /// <summary>Renames a folder, on the same drive or share.</summary>
        public static void MoveFolder(string source, string target)
        {
            Move(source, () => Directory.Move(LongPath.Extend(source), LongPath.Extend(target)),
                () => FolderExists(source) && !FolderExists(target));
        }

        /// <summary>Moves a file on the same drive or share. Never overwrites a file.</summary>
        public static void MoveFile(string source, string target)
        {
            Move(source, () => File.Move(LongPath.Extend(source), LongPath.Extend(target)),
                () => FileExists(source) && !FileExists(target));
        }

        private static void Move(string source, Action work, Func<bool> canTryAgain)
        {
            try { TryAgain(work, canTryAgain); }
            catch (Exception error) when (IsDenied(error)) { throw GetDenied(source); }
        }

        /// <summary>.NET has two kinds of errors for this: one for files, and a more general one for folders.</summary>
        internal static bool IsDenied(Exception error)
        {
            // The lower half is Windows' own number.
            return error is UnauthorizedAccessException || (error is IOException && IsDenied(error.HResult & 0xFFFF));
        }

        private static bool IsDenied(int code) => code == AccessDenied || code == FileInUse;

        /// <summary>
        /// Windows only says that access is denied. The wizard shows the innermost error, so that one is left out.
        /// </summary>
        private static UnauthorizedAccessException GetDenied(string path)
        {
            return new UnauthorizedAccessException("A program may have this open, or a file in it: "
                + LongPath.Shorten(path) + ". Close that program and try again. If it stays, ask whether you may "
                + "change files there.");
        }

        /// <summary>Tries for two seconds, because a virus scanner often holds a new file for a moment.</summary>
        private static void TryAgain(Action work, Func<bool> canTryAgain, int pause = 200)
        {
            const int attempts = 10;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    work();
                    return;
                }
                catch (Exception error) when (attempt < attempts && canTryAgain()
                    && (error is IOException || error is UnauthorizedAccessException))
                {
                    Thread.Sleep(pause);
                }
            }
        }

        internal static string GetTextHash(string text)
        {
            using (SHA256 algorithm = SHA256.Create())
            {
                return BitConverter.ToString(algorithm.ComputeHash(Utf8.GetBytes(text))).Replace("-", "");
            }
        }

        /// <summary>Returns the SHA-256 hash in capitals, as the wrapper and Get-FileHash write it.</summary>
        public static string GetHash(string path)
        {
            using (Stream stream = OpenRead(path))
            using (SHA256 algorithm = SHA256.Create())
            {
                return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", "");
            }
        }

        /// <summary>
        /// The path for a file from an archive, or null when it would land outside the folder. Also null when the path
        /// is too long for the parts of Windows that unpack.
        /// </summary>
        public static string GetSafeTarget(string folder, string name)
        {
            const int longestPath = 259;
            string[] parts = (name ?? "").Split('\\', '/');
            bool isSafe = parts.All(part => part.Trim(' ', '.').Length > 0
                && part.IndexOfAny(new[] { ':', '\0' }) < 0);
            string target = isSafe ? Combine(folder, string.Join("\\", parts)) : null;
            return target != null && target.Length <= longestPath ? target : null;
        }

        /// <summary>Joins paths without .NET Framework's own length check.</summary>
        public static string Combine(string folder, string relative)
        {
            return folder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar + relative;
        }
    }
}
