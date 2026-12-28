using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Microsoft.ReportingServices.Rendering.Utilities
{
    // Writes version 3 compound files (MS-CFB) without the OLE structured storage API, so the BIFF8
    // Excel and Word 97 renderers also work on platforms that do not ship Ole32.
    internal static class CompoundFileWriter
    {
        internal sealed class StreamEntry
        {
            internal string Name;

            internal byte[] Data;
        }

        private const int SectorSize = 512;

        private const int MiniSectorSize = 64;

        private const int MiniStreamCutoff = 4096;

        private const int DirectoryEntrySize = 128;

        private const uint FreeSector = 0xFFFFFFFFu;

        private const uint EndOfChain = 0xFFFFFFFEu;

        private const uint FatSector = 0xFFFFFFFDu;

        private const uint DifatSector = 0xFFFFFFFCu;

        // ENDOFCHAIN marks header/directory sector fields that have no sector (MS-CFB 2.2); FREESECT is only for FAT entries.
        private const int NoSector = unchecked((int)EndOfChain);

        internal static byte[] ReadAll(Stream source)
        {
            if (source == null)
            {
                return Array.Empty<byte>();
            }
            source.Seek(0L, SeekOrigin.Begin);
            using MemoryStream memoryStream = new MemoryStream();
            source.CopyTo(memoryStream);
            return memoryStream.ToArray();
        }

        internal static void Write(Stream output, Guid rootClsid, IList<StreamEntry> streams)
        {
            int streamCount = streams.Count;
            byte[][] data = new byte[streamCount][];
            for (int i = 0; i < streamCount; i++)
            {
                data[i] = streams[i].Data ?? Array.Empty<byte>();
            }
            // Directory entry 0 is the root storage; entries 1..n hold the streams in CFB name order.
            int[] order = new int[streamCount];
            for (int j = 0; j < streamCount; j++)
            {
                order[j] = j;
            }
            Array.Sort(order, (left, right) => CompareNames(streams[left].Name, streams[right].Name));
            int[] directoryIndex = new int[streamCount];
            for (int position = 0; position < streamCount; position++)
            {
                directoryIndex[order[position]] = position + 1;
            }
            int[] leftSibling = new int[streamCount + 1];
            int[] rightSibling = new int[streamCount + 1];
            Array.Fill(leftSibling, -1);
            Array.Fill(rightSibling, -1);
            int treeRoot = BuildTree(order, directoryIndex, 0, streamCount - 1, leftSibling, rightSibling);
            // Streams below the cutoff are kept in the mini stream, which is the root entry's stream.
            List<uint> miniFat = new List<uint>();
            MemoryStream miniStream = new MemoryStream();
            int[] startSector = new int[streamCount];
            int[] miniStartSector = new int[streamCount];
            for (int stream = 0; stream < streamCount; stream++)
            {
                startSector[stream] = -1;
                miniStartSector[stream] = -1;
                int length = data[stream].Length;
                if (length == 0 || length >= MiniStreamCutoff)
                {
                    continue;
                }
                int miniSectorCount = (length + MiniSectorSize - 1) / MiniSectorSize;
                miniStartSector[stream] = miniFat.Count;
                for (int mini = 0; mini < miniSectorCount; mini++)
                {
                    miniFat.Add(mini + 1 == miniSectorCount ? EndOfChain : (uint)(miniFat.Count + 1));
                }
                miniStream.Write(data[stream], 0, length);
                int padding = miniSectorCount * MiniSectorSize - length;
                miniStream.Write(new byte[padding], 0, padding);
            }
            byte[] miniStreamData = miniStream.ToArray();
            // Sector layout: stream data, mini stream, mini FAT, directory, FAT, DIFAT.
            int nextSector = 0;
            for (int stream = 0; stream < streamCount; stream++)
            {
                if (data[stream].Length < MiniStreamCutoff)
                {
                    continue;
                }
                startSector[stream] = nextSector;
                nextSector += (data[stream].Length + SectorSize - 1) / SectorSize;
            }
            int miniStreamFirstSector = -1;
            int miniStreamSectorCount = (miniStreamData.Length + SectorSize - 1) / SectorSize;
            if (miniStreamSectorCount > 0)
            {
                miniStreamFirstSector = nextSector;
                nextSector += miniStreamSectorCount;
            }
            int miniFatFirstSector = -1;
            int miniFatSectorCount = (miniFat.Count * 4 + SectorSize - 1) / SectorSize;
            if (miniFatSectorCount > 0)
            {
                miniFatFirstSector = nextSector;
                nextSector += miniFatSectorCount;
            }
            int directorySectorCount = (streamCount + 1 + 3) / 4;
            int directoryFirstSector = nextSector;
            nextSector += directorySectorCount;
            int dataSectorCount = nextSector;
            int fatSectorCount = 1;
            int difatSectorCount = 0;
            while (true)
            {
                int totalSectors = dataSectorCount + fatSectorCount + difatSectorCount;
                int neededFatSectors = (totalSectors + 127) / 128;
                int neededDifatSectors = neededFatSectors <= 109 ? 0 : (neededFatSectors - 109 + 126) / 127;
                if (neededFatSectors == fatSectorCount && neededDifatSectors == difatSectorCount)
                {
                    break;
                }
                fatSectorCount = neededFatSectors;
                difatSectorCount = neededDifatSectors;
            }
            int fatFirstSector = nextSector;
            nextSector += fatSectorCount;
            int difatFirstSector = difatSectorCount > 0 ? nextSector : -1;
            nextSector += difatSectorCount;
            int totalSectorCount = nextSector;
            uint[] fat = new uint[fatSectorCount * 128];
            Array.Fill(fat, FreeSector);
            foreach (int stream in order)
            {
                Chain(fat, startSector[stream], startSector[stream] + (data[stream].Length + SectorSize - 1) / SectorSize);
            }
            Chain(fat, miniStreamFirstSector, miniStreamFirstSector + miniStreamSectorCount);
            Chain(fat, miniFatFirstSector, miniFatFirstSector + miniFatSectorCount);
            Chain(fat, directoryFirstSector, directoryFirstSector + directorySectorCount);
            for (int sector = fatFirstSector; sector < fatFirstSector + fatSectorCount; sector++)
            {
                fat[sector] = FatSector;
            }
            for (int sector = difatFirstSector; sector >= 0 && sector < difatFirstSector + difatSectorCount; sector++)
            {
                fat[sector] = DifatSector;
            }
            byte[] directory = new byte[directorySectorCount * SectorSize];
            WriteDirectoryEntry(directory, 0, "Root Entry", 5, -1, -1, treeRoot, rootClsid, miniStreamFirstSector, miniStreamData.Length);
            for (int position = 0; position < streamCount; position++)
            {
                int stream = order[position];
                int entry = position + 1;
                bool inMiniStream = data[stream].Length > 0 && data[stream].Length < MiniStreamCutoff;
                WriteDirectoryEntry(directory, entry * DirectoryEntrySize, streams[stream].Name, 2, leftSibling[entry], rightSibling[entry], -1, Guid.Empty,
                    inMiniStream ? miniStartSector[stream] : startSector[stream], data[stream].Length);
            }
            byte[] miniFatBytes = new byte[miniFatSectorCount * SectorSize];
            for (int mini = 0; mini < miniFat.Count; mini++)
            {
                LittleEndian.PutInt(miniFatBytes, mini * 4, unchecked((int)miniFat[mini]));
            }
            byte[] fatBytes = new byte[fatSectorCount * SectorSize];
            for (int entryIndex = 0; entryIndex < fat.Length; entryIndex++)
            {
                LittleEndian.PutInt(fatBytes, entryIndex * 4, unchecked((int)fat[entryIndex]));
            }
            List<int> fatSectorIds = new List<int>();
            for (int sector = 0; sector < fatSectorCount; sector++)
            {
                fatSectorIds.Add(fatFirstSector + sector);
            }
            byte[] header = new byte[SectorSize];
            byte[] signature = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };
            Buffer.BlockCopy(signature, 0, header, 0, signature.Length);
            LittleEndian.PutShort(header, 24, 0x3E);
            LittleEndian.PutShort(header, 26, 3);
            LittleEndian.PutShort(header, 28, unchecked((short)0xFFFE));
            LittleEndian.PutShort(header, 30, 9);
            LittleEndian.PutShort(header, 32, 6);
            LittleEndian.PutInt(header, 40, 0);
            LittleEndian.PutInt(header, 44, fatSectorCount);
            LittleEndian.PutInt(header, 48, directoryFirstSector);
            LittleEndian.PutInt(header, 52, 0);
            LittleEndian.PutInt(header, 56, MiniStreamCutoff);
            LittleEndian.PutInt(header, 60, miniFatSectorCount > 0 ? miniFatFirstSector : NoSector);
            LittleEndian.PutInt(header, 64, miniFatSectorCount);
            LittleEndian.PutInt(header, 68, difatSectorCount > 0 ? difatFirstSector : NoSector);
            LittleEndian.PutInt(header, 72, difatSectorCount);
            for (int slot = 0; slot < 109; slot++)
            {
                uint value = slot < fatSectorIds.Count ? (uint)fatSectorIds[slot] : FreeSector;
                LittleEndian.PutInt(header, 76 + slot * 4, unchecked((int)value));
            }
            byte[] difatBytes = new byte[difatSectorCount * SectorSize];
            for (int difat = 0; difat < difatSectorCount; difat++)
            {
                int baseIndex = 109 + difat * 127;
                for (int slot = 0; slot < 127; slot++)
                {
                    int fatIndex = baseIndex + slot;
                    uint value = fatIndex < fatSectorIds.Count ? (uint)fatSectorIds[fatIndex] : FreeSector;
                    LittleEndian.PutInt(difatBytes, difat * SectorSize + slot * 4, unchecked((int)value));
                }
                uint next = (difat + 1 == difatSectorCount) ? EndOfChain : (uint)(difatFirstSector + difat + 1);
                LittleEndian.PutInt(difatBytes, difat * SectorSize + 127 * 4, unchecked((int)next));
            }
            using MemoryStream file = new MemoryStream();
            file.Write(header, 0, header.Length);
            for (int stream = 0; stream < streamCount; stream++)
            {
                if (data[stream].Length < MiniStreamCutoff)
                {
                    continue;
                }
                WritePadded(file, data[stream], SectorSize);
            }
            WritePadded(file, miniStreamData, SectorSize);
            WritePadded(file, miniFatBytes, SectorSize);
            WritePadded(file, directory, SectorSize);
            WritePadded(file, fatBytes, SectorSize);
            WritePadded(file, difatBytes, SectorSize);
            if (file.Length != (long)(totalSectorCount + 1) * SectorSize)
            {
                throw new InvalidOperationException("Compound file layout is inconsistent.");
            }
            file.Position = 0L;
            file.CopyTo(output);
        }

        private static void Chain(uint[] fat, int first, int end)
        {
            if (first < 0)
            {
                return;
            }
            for (int sector = first; sector < end; sector++)
            {
                fat[sector] = (sector + 1 == end) ? EndOfChain : (uint)(sector + 1);
            }
        }

        private static int BuildTree(int[] order, int[] directoryIndex, int first, int last, int[] leftSibling, int[] rightSibling)
        {
            if (first > last)
            {
                return -1;
            }
            int middle = (first + last) / 2;
            int entry = directoryIndex[order[middle]];
            leftSibling[entry] = BuildTree(order, directoryIndex, first, middle - 1, leftSibling, rightSibling);
            rightSibling[entry] = BuildTree(order, directoryIndex, middle + 1, last, leftSibling, rightSibling);
            return entry;
        }

        private static int CompareNames(string left, string right)
        {
            if (left.Length != right.Length)
            {
                return left.Length.CompareTo(right.Length);
            }
            return string.CompareOrdinal(left.ToUpperInvariant(), right.ToUpperInvariant());
        }

        private static void WriteDirectoryEntry(byte[] directory, int offset, string name, byte objectType, int left, int right, int child, Guid clsid, int startSector, int size)
        {
            byte[] nameBytes = Encoding.Unicode.GetBytes(name);
            Buffer.BlockCopy(nameBytes, 0, directory, offset, nameBytes.Length);
            LittleEndian.PutUShort(directory, offset + 64, (ushort)(nameBytes.Length + 2));
            directory[offset + 66] = objectType;
            directory[offset + 67] = 1;
            LittleEndian.PutInt(directory, offset + 68, left);
            LittleEndian.PutInt(directory, offset + 72, right);
            LittleEndian.PutInt(directory, offset + 76, child);
            byte[] clsidBytes = clsid.ToByteArray();
            Buffer.BlockCopy(clsidBytes, 0, directory, offset + 80, clsidBytes.Length);
            LittleEndian.PutInt(directory, offset + 116, startSector < 0 ? NoSector : startSector);
            LittleEndian.PutInt(directory, offset + 120, size);
            LittleEndian.PutInt(directory, offset + 124, 0);
        }

        private static void WritePadded(Stream output, byte[] data, int sectorSize)
        {
            if (data.Length == 0)
            {
                return;
            }
            output.Write(data, 0, data.Length);
            int remainder = data.Length % sectorSize;
            if (remainder != 0)
            {
                output.Write(new byte[sectorSize - remainder], 0, sectorSize - remainder);
            }
        }
    }
}
