using System;
using System.IO;
using System.Threading.Tasks;
using Packaging.Files;

namespace Packaging.Tests
{
    /// <summary>A folder of its own for each test, removed afterwards.</summary>
    public abstract class TemporaryFolder : IDisposable
    {
        protected string Root { get; } = Path.Combine(Path.GetTempPath(), "test-" + Guid.NewGuid().ToString("N"));

        protected TemporaryFolder() => FileStore.CreateFolder(Root);

        public void Dispose() => FileStore.DeleteFolder(Root);

        protected string Write(string name, string text = "text")
        {
            string path = FileStore.Combine(Root, name);
            FileStore.WriteText(path, text);
            return path;
        }

        protected string Write(string name, byte[] data)
        {
            string path = Path.Combine(Root, name);
            File.WriteAllBytes(path, data);
            return path;
        }

        /// <summary>Keeps a file open for half a second, as a virus scanner does with a new one.</summary>
        protected static void HoldForAMoment(string path)
        {
            FileStream open = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
            Task.Delay(500).ContinueWith(done => open.Dispose());
        }
    }
}
