using System;
using System.Collections.Generic;
using System.IO;

namespace Packaging.Installers
{
    public enum EmbeddedKind { Msi, Cabinet, SevenZip, Zip }

    /// <summary>A file that is stored inside a program.</summary>
    public sealed class EmbeddedFile
    {
        public EmbeddedFile(long offset, long size, EmbeddedKind kind)
        {
            Offset = offset;
            Size = size;
            Kind = kind;
        }

        public long Offset { get; }
        public long Size { get; }
        public EmbeddedKind Kind { get; }
        /// <summary>Where the first file in a ZIP file is.</summary>
        internal long FirstEntry { get; set; }
    }

    /// <summary>
    /// Finds MSI files, Windows cabinets, 7z files and ZIP files that a program holds as they are. Anything the maker
    /// compressed or encrypted in another way stays hidden.
    /// </summary>
    public static class EmbeddedFiles
    {
        // A real installer holds a few. The limit keeps a strange file from filling the disk.
        private const int MostFiles = 64;
        private const int ChunkSize = 1024 * 1024;
        private const int StartLength = 8;
        private const uint FreeSector = 0xFFFFFFFF;
        private const int EntrySize = 4;

        private static readonly Dictionary<EmbeddedKind, byte[]> Starts = new Dictionary<EmbeddedKind, byte[]>
        {
            [EmbeddedKind.Msi] = InstallerReader.CompoundFile,
            [EmbeddedKind.Cabinet] = new byte[] { 0x4D, 0x53, 0x43, 0x46, 0, 0, 0, 0 },
            [EmbeddedKind.SevenZip] = new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0 },
            // A ZIP file is recognized by its last part, because that says where the rest is.
            [EmbeddedKind.Zip] = new byte[] { 0x50, 0x4B, 5, 6 }
        };

        public static IReadOnlyList<EmbeddedFile> Find(ProgramFile program)
        {
            var found = new List<EmbeddedFile>();
            var buffer = new byte[ChunkSize];
            long position = 0;
            while (found.Count < MostFiles)
            {
                int count = program.Read(position, buffer);
                if (count < StartLength) { break; }
                EmbeddedFile file = FindFirst(program, position, buffer, count);
                if (file != null)
                {
                    // What was found inside the ZIP file is unpacked with it, so it must not count twice.
                    if (file.Kind == EmbeddedKind.Zip) { found.RemoveAll(other => other.Offset >= file.FirstEntry); }
                    found.Add(file);
                }
                // The next chunk starts a little earlier, because a file can start on the border between two.
                position = file != null ? file.Offset + file.Size : position + count - StartLength + 1;
            }
            return found;
        }

        private static EmbeddedFile FindFirst(ProgramFile program, long position, byte[] buffer, int count)
        {
            for (int index = 0; index <= count - StartLength; index++)
            {
                byte first = buffer[index];
                // This runs for every byte, so the full comparison waits until the first byte fits.
                if (first != 0xD0 && first != 0x4D && first != 0x37 && first != 0x50) { continue; }
                foreach (KeyValuePair<EmbeddedKind, byte[]> start in Starts)
                {
                    if (!StartsWith(buffer, index, start.Value)) { continue; }
                    EmbeddedFile file = TryRead(program, position + index, start.Key);
                    if (file != null) { return file; }
                }
            }
            return null;
        }

        private static EmbeddedFile TryRead(ProgramFile program, long offset, EmbeddedKind kind)
        {
            try
            {
                if (kind == EmbeddedKind.Zip) { return ReadZip(program, offset); }
                long size = kind == EmbeddedKind.Msi ? GetCompoundSize(program, offset)
                    : kind == EmbeddedKind.Cabinet ? GetCabinetSize(program, offset) : GetSevenZipSize(program, offset);
                return size > 0 ? new EmbeddedFile(offset, size, kind) : null;
            }
            catch (EndOfStreamException)
            {
                // These bytes only looked like the start of a file.
                return null;
            }
        }

        private static bool StartsWith(byte[] buffer, int index, byte[] start)
        {
            for (int step = 0; step < start.Length; step++)
            {
                if (buffer[index + step] != start[step]) { return false; }
            }
            return true;
        }

        // Returns 0 when the header makes no sense.
        private static long GetCabinetSize(ProgramFile program, long offset)
        {
            const int headerSize = 36;
            byte[] header = program.ReadBytes(offset, headerSize);
            long size = BitConverter.ToUInt32(header, 8);
            long firstFile = BitConverter.ToUInt32(header, 16);
            bool isVersion13 = header[24] == 3 && header[25] == 1;
            bool hasFiles = BitConverter.ToUInt16(header, 26) > 0 && BitConverter.ToUInt16(header, 28) > 0;
            bool fits = firstFile >= headerSize && firstFile < size && offset + size <= program.Length;
            return isVersion13 && hasFiles && fits ? size : 0;
        }

        private static long GetSevenZipSize(ProgramFile program, long offset)
        {
            const int headerSize = 32;
            byte[] header = program.ReadBytes(offset, headerSize);
            ulong listOffset = BitConverter.ToUInt64(header, 12);
            ulong listSize = BitConverter.ToUInt64(header, 20);
            var rest = (ulong)(program.Length - offset - headerSize);
            bool fits = listSize > 0 && listOffset <= rest && listSize <= rest - listOffset;
            return fits ? headerSize + (long)(listOffset + listSize) : 0;
        }

        // Returns null when the parts of the ZIP file are not where its last part says.
        private static EmbeddedFile ReadZip(ProgramFile program, long end)
        {
            const int endSize = 22;
            byte[] last = program.ReadBytes(end, endSize);
            long list = end - BitConverter.ToUInt32(last, 12);
            if (list < 0 || list == end) { return null; }
            byte[] first = program.ReadBytes(list, 46);
            if (BitConverter.ToUInt32(first, 0) != 0x02014B50) { return null; }
            // Some makers count from the start of the EXE. Then this gives 0, and the EXE itself is a good ZIP file.
            long start = list - BitConverter.ToUInt32(last, 16);
            if (start < 0) { return null; }
            long size = end + endSize + BitConverter.ToUInt16(last, 20) - start;
            if (start + size > program.Length) { return null; }
            return new EmbeddedFile(start, size, EmbeddedKind.Zip)
            {
                FirstEntry = start + BitConverter.ToUInt32(first, 42)
            };
        }

        // An MSI does not state its own size. It holds a table with an entry for each of its sectors, so the last one
        // in use says where the file ends. Returns 0 when the header makes no sense.
        private static long GetCompoundSize(ProgramFile program, long offset)
        {
            const int headerSize = 512;
            byte[] header = program.ReadBytes(offset, headerSize);
            int shift = BitConverter.ToUInt16(header, 30);
            if (BitConverter.ToUInt16(header, 28) != 0xFFFE || (shift != 9 && shift != 12)) { return 0; }
            int sectorSize = 1 << shift;
            IReadOnlyList<uint> tables = ReadTableSectors(program, offset, header, sectorSize);
            int entries = sectorSize / EntrySize;
            for (int table = tables.Count - 1; table >= 0; table--)
            {
                byte[] sector = ReadSector(program, offset, tables[table], sectorSize);
                for (int entry = entries - 1; entry >= 0; entry--)
                {
                    if (BitConverter.ToUInt32(sector, entry * EntrySize) == FreeSector) { continue; }
                    // The header takes the place of one sector.
                    long size = ((long)table * entries + entry + 2) * sectorSize;
                    // Some makers leave out the unused end of the last sector.
                    long rest = Math.Min(size, program.Length - offset);
                    return size - rest < sectorSize ? rest : 0;
                }
            }
            return 0;
        }

        // The first 109 places are in the header. The others are in a chain of sectors, each ending with the next one.
        private static IReadOnlyList<uint> ReadTableSectors(ProgramFile program, long offset, byte[] header,
            int sectorSize)
        {
            const int inHeader = 109;
            const int listStart = 76;
            long count = BitConverter.ToUInt32(header, 44);
            if (count * sectorSize > program.Length - offset) { return Array.Empty<uint>(); }
            var sectors = new List<uint>();
            for (int index = 0; index < inHeader && sectors.Count < count; index++)
            {
                sectors.Add(BitConverter.ToUInt32(header, listStart + index * EntrySize));
            }
            uint next = BitConverter.ToUInt32(header, 68);
            while (sectors.Count < count)
            {
                byte[] list = ReadSector(program, offset, next, sectorSize);
                int last = sectorSize - EntrySize;
                for (int place = 0; place < last && sectors.Count < count; place += EntrySize)
                {
                    sectors.Add(BitConverter.ToUInt32(list, place));
                }
                next = BitConverter.ToUInt32(list, last);
            }
            return sectors;
        }

        private static byte[] ReadSector(ProgramFile program, long offset, uint sector, int sectorSize)
        {
            return program.ReadBytes(offset + (sector + 1L) * sectorSize, sectorSize);
        }
    }
}
