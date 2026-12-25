using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TMLTool
{
    internal static class GSTLRepack
    {
        private static int PageSize = 0x10000;

        private struct ToRepackTexture
        {
            public int EntryIndex;
            public string Name;
            public string Path;
            public uint Tag;
            public TextureLayout Layout;
        }

        private class RepackInsertion
        {
            public byte[] Header;
            public List<(ushort NameKey, byte[] Name, byte[] Entry)> Entries;
            public List<byte[]> Groups;
            public List<ToRepackTexture> Additions;
            public long OldDataOffset;
            public long DataOffset;
            public long SourceOffset;
            public long Padding;
        }

        internal static void Repack(FileStream source, List<GSTLEntry> entries, GSTLExtractOptions options, string outputPath)
        {
            string directory = Path.GetFullPath(options.RepackDirectory);
            bool overwrite = options.Overwrite;

            if (!Directory.Exists(directory))
            {
                throw new DirectoryNotFoundException($"Replacement directory {directory} does not exist.");
            }

            outputPath = Path.GetFullPath(outputPath);

            if (string.Equals(outputPath, Path.GetFullPath(source.Name), StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("The repacked TXL must have a different path from the original.");
            }

            if (!overwrite && (File.Exists(outputPath) || Directory.Exists(outputPath)))
            {
                throw new IOException($"{outputPath} already exists. Use --overwrite to replace an output file.");
            }

            string[] paths = GSTLExtract.DestinationPaths(entries, directory);
            var replacements = new List<(GSTLEntry Entry, string Path)>();
            List<ToRepackTexture> relocated = new List<ToRepackTexture>();

            for (int i = 0; i < entries.Count; i++)
            {
                if (!File.Exists(paths[i]))
                {
                    continue;
                }

                GSTLEntry entry = entries[i];

                using FileStream input = File.OpenRead(paths[i]);

                try
                {
                    uint tag = entry.GSTLGroup.Tag;
                    TextureLayout original = entry.GSTLGroup.Layout;
                    TextureLayout layout = original is null ? TextureLayout.CreateFromDDS(input, out tag) : original.CreateReplacement(input, ref tag);

                    if (layout == original)
                    {
                        replacements.Add((entry, paths[i]));
                    }
                    else
                    {
                        relocated.Add(new ToRepackTexture { EntryIndex = entry.Index, Path = paths[i], Tag = tag, Layout = layout });
                    }
                }
                catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
                {
                    throw new InvalidDataException($"{paths[i]}: {error.Message}", error);
                }
            }

            List<ToRepackTexture> additions = ReadAdditions(entries, paths, directory);

            if (replacements.Count == 0 && additions.Count == 0 && relocated.Count == 0)
            {
                throw new InvalidDataException($"No matching .dds replacement files were found in {directory}.");
            }

            int replacementCount = replacements.Count + relocated.Count;
            relocated.AddRange(additions);

            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            byte[] copyBuffer = new byte[0x10000];
            byte[] buffer = new byte[replacements.Select(r => r.Entry.GSTLGroup.Size).Concat(relocated.Select(a => a.Layout.StoredSize)).DefaultIfEmpty().Max()];
            byte[] row = new byte[replacements.Select(r => r.Entry.GSTLGroup.Layout.RowBytes).Concat(relocated.Select(a => a.Layout.RowBytes)).DefaultIfEmpty().Max()];
            
            RepackInsertion insertion = BuildInsertion(source, relocated);

            GSTLExtract.WriteOutput(outputPath, overwrite, WriteRepackedFile);
            Console.WriteLine($"Repacked {replacementCount + additions.Count} texture(s) ({replacementCount} replaced, {additions.Count} added) into {outputPath}");

            void WriteRepackedFile(FileStream output)
            {
                using BinaryWriter writer = new BinaryWriter(output, Encoding.ASCII, true);
                source.Position = 0;

                if (insertion is not null)
                {
                    WriteMetadata(writer, insertion);
                    source.Position = insertion.OldDataOffset;
                }

                bool inserted = insertion is null;

                foreach (var replacement in replacements.OrderBy(r => r.Entry.Offset))
                {
                    GSTLEntry entry = replacement.Entry;

                    if (!inserted && entry.Offset >= insertion.SourceOffset)
                    {
                        WriteAdditions(source, writer, insertion, copyBuffer, buffer, row);
                        inserted = true;
                    }

                    CopyData(source, writer, copyBuffer, entry.Offset - source.Position);

                    Console.WriteLine($"Replacing {Path.GetFileName(replacement.Path)}");
                    using FileStream input = File.OpenRead(replacement.Path);

                    int dataSize = (int)entry.GSTLGroup.Size;
                    source.ReadExactly(buffer, 0, dataSize);

                    try
                    {
                        entry.GSTLGroup.Layout.ReadDDS(input, buffer, row);
                    }
                    catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
                    {
                        throw new InvalidDataException($"{replacement.Path}: {error.Message}", error);
                    }

                    writer.Write(buffer, 0, dataSize);
                }

                if (!inserted)
                {
                    WriteAdditions(source, writer, insertion, copyBuffer, buffer, row);
                }

                CopyData(source, writer, copyBuffer, source.Length - source.Position);
            }
        }

        private static List<ToRepackTexture> ReadAdditions(List<GSTLEntry> entries, string[] replacementPaths, string directory)
        {
            var knownPaths = new HashSet<string>(replacementPaths, StringComparer.OrdinalIgnoreCase);
            var knownNames = new HashSet<string>(entries.Select(e => e.Name), StringComparer.OrdinalIgnoreCase);
            var result = new List<ToRepackTexture>();

            foreach (string path in Directory.EnumerateFiles(directory).OrderBy(p => p, StringComparer.Ordinal))
            {
                if (!string.Equals(Path.GetExtension(path), ".dds", StringComparison.OrdinalIgnoreCase) || knownPaths.Contains(path))
                {
                    continue;
                }

                string name = Path.GetFileNameWithoutExtension(path);

                if (name.Length == 0 || name.Length > GSTLExtract.NameSize - 2 || name.Any(c => c < 32 || c > 126))
                {
                    throw new InvalidDataException($"{name} is not a valid TXL texture name (1–30 ASCII characters required).");
                }

                if (!knownNames.Add(name))
                {
                    throw new InvalidDataException($"The texture name {name} already exists. Use its extracted filename for replacement.");
                }

                using FileStream input = File.OpenRead(path);

                try
                {
                    TextureLayout layout = TextureLayout.CreateFromDDS(input, out uint tag);
                    result.Add(new ToRepackTexture { EntryIndex = -1, Name = name, Path = path, Tag = tag, Layout = layout });
                }
                catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
                {
                    throw new InvalidDataException($"{path}: {error.Message}", error);
                }
            }

            return result;
        }

        private static RepackInsertion BuildInsertion(FileStream source, List<ToRepackTexture> additions)
        {
            source.Position = 0;
            var header = new byte[GSTLExtract.HeaderSize];
            source.ReadExactly(header);
            using BinaryReader reader = new BinaryReader(source, Encoding.ASCII, true);
            source.Position = 0x10;
            int textureCount = (int)reader.ReadUInt32();
            int groupCount = (int)reader.ReadUInt32();
            long originalPages = reader.ReadUInt32();
            long oldDataOffset = reader.ReadUInt32();
            long pageBoundary = reader.ReadUInt32();
            long finalPages = reader.ReadUInt32();
            long oldDataSize = (long)reader.ReadUInt64();
            source.Position = GSTLExtract.HeaderSize;
            long groupOffset = GSTLExtract.Align(GSTLExtract.HeaderSize + (long)textureCount * (GSTLExtract.NameSize + GSTLExtract.EntrySize), GSTLExtract.GroupSize);
            var entries = new List<(ushort NameKey, byte[] Name, byte[] Entry)>(textureCount + additions.Count);

            for (int i = 0; i < textureCount; i++)
            {
                var name = new byte[GSTLExtract.NameSize];
                ushort nameKey = reader.ReadUInt16();
                source.Position -= sizeof(ushort);
                source.ReadExactly(name);
                entries.Add((nameKey, name, new byte[GSTLExtract.EntrySize]));
            }

            foreach (var entry in entries)
            {
                source.ReadExactly(entry.Entry);
            }

            source.Position = groupOffset;
            var groups = new List<byte[]>(groupCount);
            var groupIndices = new Dictionary<string, int>();
            uint[] groupSizes = new uint[groupCount];

            for (int i = 0; i < groupCount; i++)
            {
                var group = new byte[GSTLExtract.GroupSize];
                source.Position += 0x10;
                groupSizes[i] = reader.ReadUInt32();
                source.Position -= 0x14;
                source.ReadExactly(group);
                groups.Add(group);
                groupIndices.TryAdd(Convert.ToHexString(group), i);
            }

            long insertOffset = GSTLExtract.Align(oldDataSize, PageSize);

            foreach (var entry in entries)
            {
                using BinaryReader entryReader = new BinaryReader(new MemoryStream(entry.Entry, false));
                long offset = entryReader.ReadUInt32() + ((long)entryReader.ReadUInt16() << 32);
                ushort category = entryReader.ReadUInt16();

                if (category is 3 or 4)
                {
                    insertOffset = Math.Min(insertOffset, offset);
                }
                else if (category is not (1 or 2))
                {
                    throw new InvalidDataException($"Unsupported TXL entry category {category}.");
                }
            }

            long prefixLength = Math.Min(insertOffset, oldDataSize);
            long insertPage = insertOffset / PageSize;
            long logicalPage = originalPages - finalPages - (pageBoundary - insertPage);
            long addedSize = additions.Sum(a => GSTLExtract.Align(a.Layout.StoredSize, PageSize));
            long addedPages = addedSize / PageSize;

            if (insertOffset % PageSize != 0 || insertPage > pageBoundary || logicalPage < 0 || originalPages + addedPages > ushort.MaxValue + 1L)
            {
                throw new InvalidDataException("TXL page metadata cannot add the new textures.");
            }

            foreach (var entry in entries)
            {
                using BinaryReader entryReader = new BinaryReader(new MemoryStream(entry.Entry, false));
                long offset = entryReader.ReadUInt32() + ((long)entryReader.ReadUInt16() << 32);
                ushort category = entryReader.ReadUInt16();
                ushort groupIndex = entryReader.ReadUInt16();
                long end = offset + groupSizes[groupIndex];

                if (category is 1 or 2)
                {
                    if (end > insertOffset)
                    {
                        throw new InvalidDataException("A TXL texture crosses the insertion boundary.");
                    }

                    continue;
                }

                long shiftedPage = entryReader.ReadUInt16() + addedPages;

                //why the fuck are we using ushorts in 2026
                if (shiftedPage > ushort.MaxValue)
                {
                    throw new InvalidDataException("A shifted texture page index exceeds the TXL entry limit.");
                }

                using BinaryWriter entryWriter = new BinaryWriter(new MemoryStream(entry.Entry));
                WriteDataOffset(entryWriter, offset + addedSize);
                entryWriter.BaseStream.Position = 0x0A;
                entryWriter.Write((ushort)shiftedPage);
            }

            long offsetForNewTexture = insertOffset;

            foreach (ToRepackTexture addition in additions)
            {
                byte[] group = CreateGroup(addition);
                string key = Convert.ToHexString(group);

                if (!groupIndices.TryGetValue(key, out int groupIndex))
                {
                    groupIndex = groups.Count;
                    groups.Add(group);
                    groupIndices.Add(key, groupIndex);
                }

                if (groupIndex > ushort.MaxValue)
                {
                    throw new InvalidDataException("Too many TXL texture groups.");
                }

                if (logicalPage > ushort.MaxValue)
                {
                    throw new InvalidDataException("The texture page index exceeds the TXL entry limit.");
                }

                byte[] entry;

                if (addition.EntryIndex >= 0)
                {
                    entry = entries[addition.EntryIndex].Entry;
                }
                else
                {
                    byte[] name = new byte[GSTLExtract.NameSize];
                    byte[] nameBytes = Encoding.ASCII.GetBytes(addition.Name);
                    using BinaryWriter nameWriter = new BinaryWriter(new MemoryStream(name));
                    ushort nameKey = (ushort)nameBytes.Sum(b => b);
                    nameWriter.Write(nameKey);
                    nameWriter.Write(nameBytes);
                    entry = new byte[GSTLExtract.EntrySize];
                    entries.Add((nameKey, name, entry));
                }

                using BinaryWriter entryWriter = new BinaryWriter(new MemoryStream(entry));
                WriteDataOffset(entryWriter, offsetForNewTexture);
                entryWriter.Write((ushort)2);
                entryWriter.Write((ushort)groupIndex);
                entryWriter.Write((ushort)logicalPage);

                long paddedSize = GSTLExtract.Align(addition.Layout.StoredSize, PageSize);
                offsetForNewTexture += paddedSize;
                logicalPage += paddedSize / PageSize;
            }

            entries = entries.OrderBy(e => e.NameKey).ToList();
            long tableEnd = GSTLExtract.Align(GSTLExtract.HeaderSize + (long)entries.Count * (GSTLExtract.NameSize + GSTLExtract.EntrySize), GSTLExtract.GroupSize) + (long)groups.Count * GSTLExtract.GroupSize;
            long dataOffset = Math.Max(oldDataOffset, GSTLExtract.Align(tableEnd, PageSize));
            long padding = insertOffset - prefixLength;
            long dataSize = oldDataSize + padding + addedSize;
            long dataEnd = dataOffset + dataSize;

            if (dataOffset > uint.MaxValue || dataSize >= (1L << 48) || logicalPage > ushort.MaxValue + 1L)
            {
                throw new InvalidDataException("The expanded TXL exceeds the supported size.");
            }

            using BinaryWriter headerWriter = new BinaryWriter(new MemoryStream(header));
            headerWriter.BaseStream.Position = 6;
            headerWriter.Write(dataEnd > uint.MaxValue ? (byte)1 : (byte)0);
            headerWriter.BaseStream.Position = 0x0C;
            headerWriter.Write((uint)(dataEnd & uint.MaxValue));
            headerWriter.Write((uint)entries.Count);
            headerWriter.Write((uint)groups.Count);
            headerWriter.Write((uint)(originalPages + addedPages));
            headerWriter.Write((uint)dataOffset);
            headerWriter.Write((uint)(pageBoundary + addedPages));
            headerWriter.BaseStream.Position = 0x28;
            headerWriter.Write((ulong)dataSize);

            return new RepackInsertion { Header = header, Entries = entries, Groups = groups, Additions = additions, OldDataOffset = oldDataOffset, DataOffset = dataOffset, SourceOffset = oldDataOffset + prefixLength, Padding = padding };
        }

        private static byte[] CreateGroup(ToRepackTexture addition)
        {
            TextureLayout layout = addition.Layout;
            byte[] group = new byte[GSTLExtract.GroupSize];
            using BinaryWriter writer = new BinaryWriter(new MemoryStream(group));

            writer.Write(layout.Faces == 6 ? 20u : 4u);
            writer.Write(addition.Tag);
            writer.Write((ushort)layout.Width);
            writer.Write((ushort)layout.Height);
            writer.Write((byte)layout.Faces);
            writer.Write((byte)(layout.MipCount << 4));
            writer.Write((byte)0x85);
            writer.Write((byte)layout.MipFlags);
            writer.Write(layout.StoredSize);

            return group;
        }

        private static void WriteMetadata(BinaryWriter writer, RepackInsertion insertion)
        {
            writer.Write(insertion.Header);

            foreach (var entry in insertion.Entries)
            {
                writer.Write(entry.Name);
            }

            foreach (var entry in insertion.Entries)
            {
                writer.Write(entry.Entry);
            }

            WritePadding(writer, GSTLExtract.Align(writer.BaseStream.Position, GSTLExtract.GroupSize) - writer.BaseStream.Position);

            foreach (byte[] group in insertion.Groups)
            {
                writer.Write(group);
            }

            WritePadding(writer, insertion.DataOffset - writer.BaseStream.Position);
        }

        private static void WriteAdditions(FileStream source, BinaryWriter writer, RepackInsertion insertion, byte[] copyBuffer, byte[] buffer, byte[] row)
        {
            CopyData(source, writer, copyBuffer, insertion.SourceOffset - source.Position);
            WritePadding(writer, insertion.Padding);

            foreach (ToRepackTexture addition in insertion.Additions)
            {
                string action = addition.EntryIndex < 0 ? "Adding" : "Replacing";
                
                Console.WriteLine($"{action} {Path.GetFileName(addition.Path)}");
                
                using FileStream input = File.OpenRead(addition.Path);
                int dataSize = (int)addition.Layout.StoredSize;
                
                Array.Clear(buffer, 0, dataSize);

                try
                {
                    addition.Layout.ReadDDS(input, buffer, row);
                }
                catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
                {
                    throw new InvalidDataException($"{addition.Path}: {error.Message}", error);
                }

                writer.Write(buffer, 0, dataSize);
                WritePadding(writer, GSTLExtract.Align(dataSize, PageSize) - dataSize);
            }
        }

        private static void WriteDataOffset(BinaryWriter writer, long offset)
        {
            if (offset < 0 || offset >= (1L << 48))
            {
                throw new InvalidDataException("Texture data offset exceeds the TXL field width.");
            }

            writer.Write((uint)(offset & uint.MaxValue));
            writer.Write((ushort)(offset >> 32));
        }

        private static void CopyData(Stream source, BinaryWriter writer, byte[] buffer, long size)
        {
            while (size > 0)
            {
                int count = (int)Math.Min(size, buffer.Length);
                source.ReadExactly(buffer, 0, count);
                writer.Write(buffer, 0, count);
                size -= count;
            }
        }

        private static void WritePadding(BinaryWriter writer, long size)
        {
            if (size > 0)
            {
                long end = writer.BaseStream.Position + size;
                writer.BaseStream.SetLength(end);
                writer.BaseStream.Position = end;
            }
        }
    }
}
