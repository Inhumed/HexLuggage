using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Packaging.Files;

namespace Packaging.Installers
{
    /// <summary>One part of a Windows program, such as .text or .rsrc.</summary>
    public sealed class ProgramSection
    {
        public string Name { get; set; }
        public long Offset { get; set; }
        public long Size { get; set; }
    }

    /// <summary>
    /// Reads the parts of a Windows program without running it. An EXE installer is a small program with its files
    /// added behind the last part.
    /// </summary>
    public sealed class ProgramFile : IDisposable
    {
        private const int HeaderSize = 24;
        private const int SectionSize = 40;
        // More than any real installer's program part, so a damaged file can't fill the memory.
        private const long LargestProgramPart = 64 * 1024 * 1024;

        private readonly Stream stream;
        private byte[] programPart;

        private ProgramFile(Stream stream)
        {
            this.stream = stream;
        }

        public ushort Machine { get; private set; }
        public IReadOnlyList<ProgramSection> Sections { get; private set; }
        /// <summary>Where the program ends and the added files start.</summary>
        public long ProgramEnd { get; private set; }

        /// <summary>Opens a program, or returns null when the file is not one.</summary>
        public static ProgramFile TryOpen(string path)
        {
            Stream stream = FileStore.OpenRead(path);
            var file = new ProgramFile(stream);
            try
            {
                if (file.ReadHeader()) { return file; }
            }
            catch (EndOfStreamException)
            {
                // Shorter than its own header says: not a program that Windows could start.
            }
            file.Dispose();
            return null;
        }

        public long Length => stream.Length;

        /// <summary>Fills the buffer from this place. Returns how many bytes there were.</summary>
        public int Read(long offset, byte[] buffer)
        {
            stream.Position = offset;
            int read = 0;
            int length;
            while (read < buffer.Length && (length = stream.Read(buffer, read, buffer.Length - read)) > 0)
            {
                read += length;
            }
            return read;
        }

        public byte[] ReadBytes(long offset, int count)
        {
            var buffer = new byte[count];
            if (Read(offset, buffer) < count) { throw new EndOfStreamException("The file ends too early."); }
            return buffer;
        }

        /// <summary>Copies a part of the file to a new file.</summary>
        public void Extract(long offset, long count, string target)
        {
            if (offset < 0 || count < 0 || offset + count > stream.Length)
            {
                throw new EndOfStreamException("The file ends too early.");
            }
            stream.Position = offset;
            var buffer = new byte[81920];
            using (var output = new FileStream(LongPath.Extend(target), FileMode.CreateNew))
            {
                while (count > 0)
                {
                    int length = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
                    if (length == 0) { throw new EndOfStreamException("The file ends too early."); }
                    output.Write(buffer, 0, length);
                    count -= length;
                }
            }
        }

        /// <summary>The program itself, without the files added behind it.</summary>
        public byte[] GetProgramPart()
        {
            if (programPart == null)
            {
                programPart = ReadBytes(0, (int)Math.Min(ProgramEnd, LargestProgramPart));
            }
            return programPart;
        }

        /// <summary>Says whether the program part holds a text, as plain or as Windows (UTF-16) text.</summary>
        public bool Contains(string text)
        {
            byte[] part = GetProgramPart();
            return IndexOf(part, Encoding.ASCII.GetBytes(text)) >= 0
                || IndexOf(part, Encoding.Unicode.GetBytes(text)) >= 0;
        }

        /// <summary>Says whether the added files start with this text, after a few bytes of the maker's own.</summary>
        public bool AddedPartStartsWith(string text)
        {
            int count = (int)Math.Min(64, stream.Length - ProgramEnd);
            return count > 0 && IndexOf(ReadBytes(ProgramEnd, count), Encoding.ASCII.GetBytes(text)) >= 0;
        }

        public ProgramSection FindSection(string name) => Sections.FirstOrDefault(section => section.Name == name);

        public void Dispose() => stream.Dispose();

        private bool ReadHeader()
        {
            if (stream.Length < 64) { return false; }
            byte[] start = ReadBytes(0, 64);
            if (start[0] != 'M' || start[1] != 'Z') { return false; }
            long headerOffset = BitConverter.ToUInt32(start, 60);
            if (headerOffset + HeaderSize > stream.Length) { return false; }
            byte[] header = ReadBytes(headerOffset, HeaderSize);
            if (header[0] != 'P' || header[1] != 'E' || header[2] != 0 || header[3] != 0) { return false; }

            Machine = BitConverter.ToUInt16(header, 4);
            int count = BitConverter.ToUInt16(header, 6);
            int optionalSize = BitConverter.ToUInt16(header, 20);
            byte[] table = ReadBytes(headerOffset + HeaderSize + optionalSize, count * SectionSize);
            var sections = new List<ProgramSection>();
            for (int position = 0; position < table.Length; position += SectionSize)
            {
                sections.Add(new ProgramSection
                {
                    Name = Encoding.ASCII.GetString(table, position, 8).TrimEnd('\0'),
                    Size = BitConverter.ToUInt32(table, position + 16),
                    Offset = BitConverter.ToUInt32(table, position + 20)
                });
            }
            Sections = sections;
            long end = sections.Count == 0 ? 0 : sections.Max(section => section.Offset + section.Size);
            ProgramEnd = Math.Min(end, stream.Length);
            return true;
        }

        private static int IndexOf(byte[] data, byte[] pattern)
        {
            int last = data.Length - pattern.Length;
            for (int start = Array.IndexOf(data, pattern[0]); start >= 0 && start <= last;
                start = Array.IndexOf(data, pattern[0], start + 1))
            {
                int length = 1;
                while (length < pattern.Length && data[start + length] == pattern[length]) { length++; }
                if (length == pattern.Length) { return start; }
            }
            return -1;
        }
    }
}
