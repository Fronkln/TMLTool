using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TMLTool
{
    public class MTLArchive : IDisposable
    {
        FileStream m_input;
        byte[] m_metadata;
        int m_nameStart;
        int m_boneNameStart;
        
        public MTLGroup[] Groups;
        public MTLBoneSet[] BoneSets;
        public MTLClip[] Clips;

        public MTLArchive(string path)
        {
            m_input = File.OpenRead(path);

            try
            {
                using BinaryReader reader = new BinaryReader(m_input, Encoding.ASCII, true);
                uint signature = reader.ReadUInt32();
                uint headerVersion = reader.ReadUInt32();
                uint archiveVersion = reader.ReadUInt32();
                int metadataEnd = reader.ReadInt32();
                int groupCount = reader.ReadInt32();
                int dataStart = reader.ReadInt32();
                long dataSize = reader.ReadInt64();
                int nameCount = reader.ReadInt32();
                m_nameStart = reader.ReadInt32();
                int clipCount = reader.ReadInt32();
                int clipStart = reader.ReadInt32();
                int boneNameCount = reader.ReadInt32();
                m_boneNameStart = reader.ReadInt32();
                int setCount = reader.ReadInt32();
                int setStart = reader.ReadInt32();

                if (signature != 0x4C4D5347 || headerVersion != 0x30 || archiveVersion != 0x10000)
                {
                    throw new InvalidDataException("Expected a GSML v0x10000 archive.");
                }
                if (!(dataStart >= 64 && dataStart == metadataEnd && dataStart <= Array.MaxLength && dataStart <= m_input.Length && dataSize == m_input.Length - dataStart))
                {
                    throw new InvalidDataException("Invalid data offset or size.");
                }

                long groupStart = m_nameStart + (long)nameCount * 32;

                if (!(m_nameStart >= 64 && nameCount >= 0 && groupCount >= 0 && clipCount >= 0 && boneNameCount >= 0 && setCount >= 0 && groupStart + (long)groupCount * 16 <= clipStart && clipStart + (long)clipCount * 32 <= m_boneNameStart && m_boneNameStart + (long)boneNameCount * 32 <= setStart && setStart + (long)setCount * 8 <= dataStart))
                {
                    throw new InvalidDataException("Invalid metadata table order.");
                }


                m_metadata = new byte[dataStart];
                m_input.Position = 0;
                m_input.ReadExactly(m_metadata);
                Groups = new MTLGroup[groupCount];
                BoneSets = new MTLBoneSet[setCount];
                Clips = new MTLClip[clipCount];

                m_input.Position = groupStart;

                for (int i = 0; i < groupCount; i++)
                {
                    int count = reader.ReadInt32();
                    int firstName = reader.ReadInt32();
                    int firstClip = reader.ReadInt32();
                    int nameIndex = reader.ReadInt32();
                    MTLGroup group = new MTLGroup(i, count, firstName, firstClip, nameIndex);

                    if (!(group.Count > 0 && group.NameIndex >= 0 && group.NameIndex < nameCount && group.FirstName >= 0 && group.FirstClip >= 0 && group.Count <= nameCount - group.FirstName && group.Count <= clipCount - group.FirstClip))
                    {
                        throw new InvalidDataException($"Invalid group {i}.");
                    }
                    Groups[i] = group;
                }

                m_input.Position = setStart;

                for (int i = 0; i < setCount; i++)
                {
                    int count = reader.ReadUInt16();
                    reader.ReadUInt16();
                    int firstName = reader.ReadInt32();
                    MTLBoneSet set = new MTLBoneSet(count, firstName);

                    if (set.FirstName < 0 || set.Count > boneNameCount - set.FirstName)
                    {
                        throw new InvalidDataException("Invalid bone set.");
                    }

                    BoneSets[i] = set;
                }

                m_input.Position = clipStart;

                for (int i = 0; i < clipCount; i++)
                {
                    int graphCount = reader.ReadUInt16();
                    int count = reader.ReadUInt16();
                    int frameCount = reader.ReadUInt16();
                    int set = reader.ReadUInt16();
                    float fps = reader.ReadSingle();
                    reader.ReadUInt32();
                    long offset = reader.ReadInt64();
                    int size = reader.ReadInt32();
                    reader.ReadUInt32();

                    if (!(size > 0 && size <= Array.MaxLength && offset >= 0 && offset <= dataSize - size && set < BoneSets.Length && BoneSets[set].Count == count && float.IsFinite(fps) && fps > 0))
                    {
                        throw new InvalidDataException($"Invalid clip descriptor {i}.");
                    }

                    Clips[i] = new MTLClip(graphCount, count, frameCount, set, fps, dataStart + offset, size);
                }

            }
            catch
            {
                m_input.Dispose();
                throw;
            }
        }

        public void WriteName(BinaryWriter writer, int index)
        {
            writer.Write(m_metadata, m_nameStart + index * 32, 32);
        }

        public string GetName(int index)
        {
            int start = m_nameStart + index * 32 + 2;
            int end = Array.IndexOf(m_metadata, (byte)0, start, 30);

            return CodePagesEncodingProvider.Instance.GetEncoding(932).GetString(m_metadata, start, end < 0 ? 30 : end - start);
        }

        public void WriteBoneName(BinaryWriter writer, MTLClip clip, int index)
        {
            writer.Write(m_metadata, m_boneNameStart + (BoneSets[clip.BoneSet].FirstName + index) * 32, 32);
        }

        public IReadOnlyList<MTLGroup> SelectGroups(string selection)
        {
            if (selection is null)
            {
                return Groups;
            }

            if (int.TryParse(selection, out int index) && index >= 0 && index < Groups.Length)
            {
                return [Groups[index]];
            }

            MTLGroup[] found = Groups.Where(group => GetName(group.NameIndex).Equals(selection, StringComparison.OrdinalIgnoreCase)).ToArray();

            if (found.Length != 1)
            {
                throw new InvalidDataException(found.Length == 0 ? $"Group not found: {selection}" : $"Ambiguous group name. Use an index: {string.Join(", ", found.Select(group => group.Index))}");
            }

            return found;
        }

        public MTLAnimation ReadClip(int index)
        {
            MTLClip clip = Clips[index];
            byte[] raw = new byte[clip.Size];
            m_input.Position = clip.Offset;
            m_input.ReadExactly(raw);

            return new MTLAnimation(clip, raw);
        }

        public void Dispose() => m_input.Dispose();
    }
}
