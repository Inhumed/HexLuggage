using System;
using System.IO;
using System.Linq;
using Packaging.Packages;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>The copies that a plugin makes for Intake. Nothing else may ever be deleted.</summary>
    public class PreparedTests : TemporaryFolder
    {
        private string Place => Path.Combine(Root, "Prepared");
        private PreparedFolders Prepared => new PreparedFolders(Place);

        private string CreateWithFile()
        {
            string folder = Prepared.Create();
            Directory.CreateDirectory(Path.Combine(folder, "Files"));
            File.WriteAllText(Path.Combine(folder, "Files", "app.msi"), "app");
            return folder;
        }

        [Fact]
        public void Deletes_the_whole_copy_that_a_path_is_in_and_no_other()
        {
            string folder = CreateWithFile();
            string other = CreateWithFile();
            Assert.Equal("", Prepared.Delete(Path.Combine(folder, "Files")));
            Assert.Equal(new[] { other, other + ".prepared" },
                Directory.GetFileSystemEntries(Place).OrderBy(path => path.Length));
        }

        [Fact]
        public void Leaves_everything_that_it_did_not_make()
        {
            string made = CreateWithFile();
            string own = Path.Combine(Place, "own");
            string beside = Path.Combine(Root, "Prepared too");
            foreach (string folder in new[] { own, beside })
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(folder + "\\a.txt", "a");
                Directory.SetLastWriteTime(folder, DateTime.Now.AddDays(-9));
            }
            foreach (string path in new[] { own, beside, Place, Root, made + "\\..\\own" })
            {
                Assert.Equal("", Prepared.Delete(path));
            }
            Assert.Empty(Prepared.DeleteOld());
            Assert.True(File.Exists(Path.Combine(own, "a.txt")) && File.Exists(Path.Combine(beside, "a.txt")));
            Assert.True(File.Exists(Path.Combine(made, "Files", "app.msi")));
        }

        [Fact]
        public void Deletes_only_copies_that_are_older_than_a_day()
        {
            Assert.Empty(Prepared.DeleteOld());
            string old = CreateWithFile();
            string recent = CreateWithFile();
            File.SetLastWriteTime(old + ".prepared", DateTime.Now.AddDays(-2));
            Assert.Empty(Prepared.DeleteOld());
            Assert.False(Directory.Exists(old) || File.Exists(old + ".prepared"));
            Assert.True(Directory.Exists(recent));
        }

        [Fact]
        public void Says_what_it_could_not_delete_and_can_try_again()
        {
            string folder = CreateWithFile();
            using (new FileStream(Path.Combine(folder, "Files", "app.msi"), FileMode.Open, FileAccess.Read,
                FileShare.None))
            {
                Assert.Contains(folder + " could not be deleted", Prepared.Delete(folder));
            }
            Assert.Equal("", Prepared.Delete(folder));
            Assert.Empty(Directory.GetFileSystemEntries(Place));
        }
    }
}
