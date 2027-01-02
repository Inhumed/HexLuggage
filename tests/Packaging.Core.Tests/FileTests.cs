using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using Packaging.Files;
using Packaging.Packages;
using Xunit;

namespace Packaging.Tests
{
    public class FileTests : TemporaryFolder
    {
        [Theory]
        [InlineData(@"\\server\share\a.txt", @"\\?\UNC\server\share\a.txt")]
        [InlineData(@"D:\a\..\b.txt", @"\\?\D:\b.txt")]
        [InlineData(@"\\?\D:\b.txt", @"\\?\D:\b.txt")]
        public void Adds_the_prefix_once(string path, string expected)
        {
            Assert.Equal(expected, LongPath.Extend(path));
        }

        [Theory]
        [InlineData(@"\\?\UNC\server\share\a.txt", @"\\server\share\a.txt")]
        [InlineData(@"\\?\D:\b.txt", @"D:\b.txt")]
        [InlineData(@"D:\b.txt", @"D:\b.txt")]
        public void Takes_the_prefix_off(string path, string expected)
        {
            Assert.Equal(expected, LongPath.Shorten(path));
            Assert.Equal("'" + expected + "' is denied", LongPath.ShortenAll("'" + path + "' is denied"));
        }

        [Fact]
        public void Copies_a_folder_with_a_path_past_260_characters()
        {
            string inside = string.Join(@"\", Enumerable.Repeat(new string('a', 50), 6)) + @"\file.txt";
            Write(@"source\" + inside, "deep");
            string target = Path.Combine(Root, "target");

            Assert.Equal(1, FileStore.CopyFolder(Path.Combine(Root, "source"), target));

            Assert.Equal(inside, Assert.Single(FileStore.ListFiles(target)));
            Assert.Equal("deep", FileStore.ReadText(FileStore.Combine(target, inside)));
        }

        [Fact]
        public void Never_overwrites_a_file_by_copying()
        {
            Assert.ThrowsAny<IOException>(() => FileStore.CopyFile(Write("a.txt"), Write("b.txt")));
        }

        [Fact]
        public void Replaces_a_file_without_a_moment_when_it_is_missing()
        {
            string file = Write("record.json", "old");
            int missing = 0;
            bool isDone = false;
            var reader = new Thread(() =>
            {
                while (!Volatile.Read(ref isDone)) { if (!File.Exists(file)) { missing++; } }
            });
            reader.Start();
            for (int count = 0; count < 500; count++) { FileStore.WriteText(file, "new " + count); }
            Volatile.Write(ref isDone, true);
            reader.Join();
            Assert.Equal(0, missing);
            Assert.Equal("new 499", FileStore.ReadText(file));
            Assert.Equal(new[] { "record.json" }, FileStore.ListFiles(Root));
        }

        [Fact]
        public void Keeps_the_old_file_when_it_cannot_be_replaced()
        {
            string file = Write("record.json", "old");
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Exception error = Assert.ThrowsAny<Exception>(() => FileStore.WriteText(file, "new"));
                Assert.Contains("A program may have this open, or a file in it: " + file, error.Message);
            }
            Assert.Equal("old", FileStore.ReadText(file));
            Assert.Equal(new[] { "record.json" }, FileStore.ListFiles(Root));
        }

        [Theory]
        [InlineData(5, true)]
        [InlineData(32, true)]
        [InlineData(112, false)]
        public void Knows_when_something_is_open(int code, bool isDenied)
        {
            // .NET's own error for a folder with an open file in it. Its text only says that access is denied.
            Assert.Equal(isDenied, FileStore.IsDenied(new IOException("x", unchecked((int)0x80070000) | code)));
        }

        // On a share that a person may only read, this once ended the program.
        [Theory]
        [InlineData(FileAttributes.Normal, true, true)]
        [InlineData(FileAttributes.ReadOnly, true, true)]
        [InlineData(FileAttributes.ReadOnly, false, true)]
        [InlineData(FileAttributes.Normal, false, false)]
        public void Says_that_a_folder_stays_without_the_rights(FileAttributes attributes, bool noDelete, bool stays)
        {
            string file = Write(@"old\a.txt");
            File.SetAttributes(file, attributes);
            var folder = new DirectoryInfo(Path.GetDirectoryName(file));
            FileSystemRights rights = FileSystemRights.WriteAttributes;
            if (noDelete) { rights |= FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles; }
            var denied = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User, rights,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None,
                AccessControlType.Deny);
            DirectorySecurity security = folder.GetAccessControl();
            security.AddAccessRule(denied);
            folder.SetAccessControl(security);
            bool isGone = FileStore.TryDeleteFolder(folder.FullName);
            bool isThere = File.Exists(file);
            if (Directory.Exists(folder.FullName))
            {
                security.RemoveAccessRule(denied);
                folder.SetAccessControl(security);
            }
            Assert.Equal(stays, !isGone);
            Assert.Equal(stays, isThere);
        }

        [Fact]
        public void Leaves_files_behind_a_link_alone_when_it_deletes_a_folder()
        {
            string outside = Write(@"outside\a.txt");
            File.SetAttributes(outside, FileAttributes.ReadOnly);
            Write(@"old\b.txt");
            string link = Path.Combine(Root, "old", "link");
            using (Process make = Process.Start(new ProcessStartInfo("cmd.exe",
                "/c mklink /J \"" + link + "\" \"" + Path.GetDirectoryName(outside) + "\"") { UseShellExecute = false }))
            {
                make.WaitForExit();
            }
            Assert.True((File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0, "The link was not made");

            FileStore.DeleteFolder(Path.Combine(Root, "old"));
            Assert.False(Directory.Exists(Path.Combine(Root, "old")));
            Assert.Equal(FileAttributes.ReadOnly, File.GetAttributes(outside) & FileAttributes.ReadOnly);
            File.SetAttributes(outside, FileAttributes.Normal);
        }

        [Fact]
        public void Puts_the_old_folder_back_when_the_new_one_cannot_be_finished()
        {
            Write(@"app\a.txt", "old");
            Write(@"app.new\a.txt", "new");
            string target = Path.Combine(Root, "app");
            void Replace(Action finish) => FileStore.ReplaceFolder(target + ".new", target, finish);
            Assert.Throws<IOException>(() => Replace(() => throw new IOException("Made to fail")));
            Assert.Equal("old", File.ReadAllText(Path.Combine(target, "a.txt")));
            Assert.Equal(new[] { "app", "app.new" }, FileStore.ListFolders(Root));

            Replace(null);
            Assert.Equal("new", File.ReadAllText(Path.Combine(target, "a.txt")));
            Assert.Equal(new[] { "app" }, FileStore.ListFolders(Root));
        }

        [Fact]
        public void Does_the_work_once_when_the_work_itself_fails()
        {
            int count = 0;
            Assert.Throws<PackageException>(() => PackageLock.Wait(Path.Combine(Root, "list.json"), () =>
            {
                count++;
                throw new PackageException("Made to fail", new IOException());
            }));
            Assert.Equal(1, count);
        }

        [Fact]
        public void Deletes_read_only_files_with_their_folder()
        {
            string file = Write(@"old\a.txt");
            File.SetAttributes(file, FileAttributes.ReadOnly);
            FileStore.DeleteFolder(Path.Combine(Root, "old"));
            Assert.False(FileStore.FolderExists(Path.Combine(Root, "old")));
        }
    }
}
