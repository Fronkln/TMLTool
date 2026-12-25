using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TMLTool
{
    internal static class GSTLExtract
    {
        internal static int HeaderSize = 0x40;
        internal static int NameSize = 0x20;
        internal static int EntrySize = 0x10;
        internal static int GroupSize = 0x40;

        internal static List<GSTLEntry> ReadEntries(FileStream source)
        {
            using BinaryReader reader = new BinaryReader(source, Encoding.ASCII, true);
            string signature = Encoding.ASCII.GetString(reader.ReadBytes(6));
            byte sizeFlag = reader.ReadByte();
            byte reserved = reader.ReadByte();

            if (signature != "GSTL0\0" || sizeFlag > 1 || reserved != 0)
            {
                throw new InvalidDataException("Expected a GSTL0 texture library.");
            }

            reader.ReadUInt32();
            uint declaredSize = reader.ReadUInt32();
            uint textureCount = reader.ReadUInt32();
            uint groupCount = reader.ReadUInt32();
            reader.ReadUInt32();
            long dataOffset = reader.ReadUInt32();
            reader.ReadUInt32();
            reader.ReadUInt32();
            ulong dataSize = reader.ReadUInt64();
            long entryEnd = HeaderSize + (long)textureCount * (NameSize + EntrySize);
            long groupOffset = (entryEnd + GroupSize - 1) & ~(GroupSize - 1L);
            long tableEnd = groupOffset + (long)groupCount * GroupSize;

            if (tableEnd > dataOffset || dataOffset > source.Length || dataSize > (ulong)(source.Length - dataOffset))
            {
                throw new InvalidDataException("Header sizes and table offsets do not fit the file.");
            }

            long dataEnd = dataOffset + (long)dataSize;

            if ((uint)(dataEnd & uint.MaxValue) != declaredSize)
            {
                throw new InvalidDataException("The declared file and data sizes disagree.");
            }

            if ((long)textureCount * NameSize > Array.MaxLength || groupCount > Array.MaxLength)
            {
                throw new InvalidDataException("The texture metadata is too large to load.");
            }

            source.Position = HeaderSize;
            byte[] names = reader.ReadBytes((int)textureCount * NameSize);
            var groups = new GSTLGroup[groupCount];

            for (int i = 0; i < groups.Length; i++)
            {
                source.Position = groupOffset + (long)i * GroupSize;
                reader.ReadUInt32();

                GSTLGroup group = new GSTLGroup();
                group.Read(reader);
                group.Index = i;
                group.Layout = TextureLayout.Create(group.Tag, group.Width, group.Height, group.Faces, group.MipCount, group.TileMode, group.Size);
                groups[i] = group;
            }

            source.Position = HeaderSize + names.Length;
            var result = new List<GSTLEntry>((int)textureCount);

            for (int i = 0; i < textureCount; i++)
            {
                int nameStart = i * NameSize + 2;
                int terminator = Array.IndexOf(names, (byte)0, nameStart, NameSize - 2);
                int nameLength = terminator < 0 ? NameSize - 2 : terminator - nameStart;
                string name = nameLength == 0 ? $"texture_{i:D4}" : Encoding.ASCII.GetString(names, nameStart, nameLength);

                long offset = dataOffset + reader.ReadUInt32() + ((long)reader.ReadUInt16() << 32);
                reader.ReadUInt16();
                ushort groupIndex = reader.ReadUInt16();
                source.Position += EntrySize - 10;

                if (groupIndex >= groups.Length)
                {
                    throw new InvalidDataException($"GSTLEntry {i} refers to missing group {groupIndex}.");
                }

                GSTLGroup group = groups[groupIndex];

                if (group.Size == 0 || offset + group.Size > dataEnd)
                {
                    throw new InvalidDataException($"GSTLEntry {i} ({name}) has an invalid data range.");
                }

                result.Add(new GSTLEntry { Index = i, Name = name, Offset = offset, GSTLGroup = group });
            }

            return result;
        }

        internal static void Extract(FileStream source, List<GSTLEntry> entries, string directory, bool overwrite)
        {
            var unsupported = entries.Where(e => e.GSTLGroup.Layout is null).ToList();

            if (unsupported.Count > 0)
            {
                GSTLEntry first = unsupported[0];
                throw new InvalidDataException($"{first.Name} uses an unsupported 0x{first.GSTLGroup.Tag:X8} layout ({unsupported.Count} selected).");
            }

            string[] paths = DestinationPaths(entries, directory);

            if (!overwrite)
            {
                foreach (string path in paths)
                {
                    if (File.Exists(path) || Directory.Exists(path))
                    {
                        throw new IOException($"{path} already exists. Use --overwrite to replace an output file.");
                    }
                }
            }

            Directory.CreateDirectory(directory);
            byte[] data = new byte[entries.Max(e => e.GSTLGroup.Size)];
            byte[] row = new byte[entries.Max(e => e.GSTLGroup.Layout.RowBytes)];

            for (int i = 0; i < entries.Count; i++)
            {
                GSTLEntry entry = entries[i];
                source.Position = entry.Offset;

                TextureLayout layout = entry.GSTLGroup.Layout;
                Console.WriteLine($"Extracting {Path.GetFileName(paths[i])}");
                source.ReadExactly(data, 0, (int)entry.GSTLGroup.Size);
                WriteOutput(paths[i], overwrite, output => layout.WriteDDS(output, data, row));
            }

            Console.WriteLine($"Wrote {paths.Length} DDS texture(s) to {Path.GetFullPath(directory)}");
        }

        internal static string[] DestinationPaths(List<GSTLEntry> entries, string directory)
        {
            string[] names = entries.Select(e => Regex.Replace(e.Name, "[^A-Za-z0-9_-]", "_")).ToArray();
            var counts = names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var reserved = new HashSet<string>(["CON", "PRN", "AUX", "NUL"], StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < 10; i++)
            {
                reserved.Add($"COM{i}");
                reserved.Add($"LPT{i}");
            }

            var paths = new string[names.Length];

            for (int i = 0; i < paths.Length; i++)
            {
                string name = names[i];
                string suffix = $"_{entries[i].Index:D4}";

                if (counts[name] > 1 || reserved.Contains(name))
                {
                    name += suffix;
                }

                while (!used.Add(name))
                {
                    name += suffix;
                }

                paths[i] = Path.Combine(directory, name + ".dds");
            }

            return paths;
        }

        internal static void WriteOutput(string path, bool overwrite, Action<FileStream> write)
        {
            string temporary = Path.Combine(Path.GetDirectoryName(path), $".{Guid.NewGuid():N}.tmp");
            var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);

            try
            {
                using (output)
                {
                    write(output);
                }

                File.Move(temporary, path, overwrite);
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        internal static long Align(long value, int alignment)
        {
            return (value + alignment - 1) & ~(alignment - 1L);
        }
    }
}
