using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TMLTool
{
    public class MTLAnimation
    {
        public MTLClip Clip;
        public byte[] Raw;
        public MTLGraph[] Graphs;
        public MTLBone[] Bones;
        public List<MTLCurve> Curves = new List<MTLCurve>();

        public MTLAnimation(MTLClip clip, byte[] raw)
        {
            Clip = clip;
            Raw = raw;
            Graphs = new MTLGraph[clip.GraphCount];
            Bones = new MTLBone[clip.BoneCount];

            int pointerCount = clip.GraphCount + 1 + clip.BoneCount;
            int pointerTableSize = pointerCount * 8;

            if (pointerTableSize > raw.Length)
            {
                throw new InvalidDataException("Truncated clip pointer table.");
            }

            using BinaryReader reader = new BinaryReader(new MemoryStream(raw, false));
            int[] pointers = new int[pointerCount];

            for (int i = 0; i < pointers.Length; i++)
            {
                ulong pointer = reader.ReadUInt64();

                if (pointer > (ulong)raw.Length)
                {
                    throw new InvalidDataException("Invalid clip pointer.");
                }

                pointers[i] = (int)pointer;
            }

            int graphStart = pointers[0];
            int graphEnd = pointers[clip.GraphCount];

            if (!(pointerTableSize <= graphStart && graphStart <= graphEnd && graphEnd <= raw.Length))
            {
                throw new InvalidDataException("Invalid graph interval.");
            }

            for (int i = 0; i < Graphs.Length; i++)
            {
                int start = pointers[i];
                int stop = pointers[i + 1];

                if (start < graphStart || stop > graphEnd || stop - start < 4)
                {
                    throw new InvalidDataException("Truncated graph.");
                }

                reader.BaseStream.Position = start;
                int keys = reader.ReadUInt16();

                if (stop - start != keys * 2 + 4)
                {
                    throw new InvalidDataException("Graph size does not match its key count.");
                }
                Graphs[i] = new MTLGraph(start, stop - start, keys);
            }

            List<int> patternCurves = new List<int>();
            int bonePointer = clip.GraphCount + 1;

            for (int i = 0; i < Bones.Length; i++)
            {
                int start = pointers[bonePointer + i];
                int stop = i + 1 < Bones.Length ? pointers[bonePointer + i + 1] : graphStart;

                if (start < pointerTableSize || stop > graphStart || start > stop - 8)
                {
                    throw new InvalidDataException("Invalid bone pointer.");
                }

                reader.BaseStream.Position = start + 4;
                int trackCount = reader.ReadInt32();

                if (trackCount < 0 || trackCount > (stop - start - 8) / 8)
                {
                    throw new InvalidDataException("Truncated track descriptors.");
                }

                Bones[i] = new MTLBone(Curves.Count, trackCount);

                for (int j = 0; j < trackCount; j++)
                {
                    int at = start + 8 + j * 8;
                    byte channel = reader.ReadByte();
                    byte encoding = reader.ReadByte();
                    int graph = reader.ReadUInt16();
                    int sampleOffset = reader.ReadInt32();

                    if (graph >= Graphs.Length)
                    {
                        throw new InvalidDataException("Invalid curve graph index.");
                    }

                    int keys = Graphs[graph].Keys;
                    long sample = at + 4L + sampleOffset;
                    var (property, format, width, prefix) = Translate(channel, encoding);
                    long block = sample - prefix;
                    int size = prefix + (width == 0 ? 4 : keys * width);

                    if (sampleOffset < 0 || block < graphEnd || block > raw.Length - size)
                    {
                        throw new InvalidDataException("Invalid track sample offset.");
                    }

                    if (encoding == 0xDD)
                    {
                        patternCurves.Add(Curves.Count);
                    }

                    Curves.Add(new MTLCurve(graph, (int)block, size, property, format));
                }
            }

            if (patternCurves.Count > 0)
            {
                int[] blocks = Curves.Select(curve => curve.Offset).Distinct().Order().ToArray();

                foreach (int index in patternCurves)
                {
                    MTLCurve curve = Curves[index];
                    int next = Array.BinarySearch(blocks, curve.Offset) + 1;
                    int end = next < blocks.Length ? blocks[next] : raw.Length;

                    if (end - curve.Offset < curve.Size)
                    {
                        throw new InvalidDataException("Truncated pattern curve.");
                    }
                    curve.Size = end - curve.Offset;
                    Curves[index] = curve;
                }
            }
        }

        static (uint Property, uint Fmt, int Width, int Prefix) Translate(byte channel, byte encoding) => (channel, encoding) switch { (0x04, 0x26) => (6, 1, 12, 0), (>= 0x04 and <= 0x06, 0x24) => (4, (1u << (channel - 4) << 16) | 1u, 4, 0), (0x08, 0x01) => (1, 0, 12, 0), (0x08, 0x02) => (2, 0, 8, 0), (0x08, >= 0x10 and <= 0x12) => (encoding, (uint)(encoding - 0x0F) << 16, 8, 0), (0x08, >= 0x13 and <= 0x15) => (encoding, (uint)(encoding - 0x12) << 16, 4, 0), (0x08, 0x1E) => (0x1E, 0, 4, 16), (0x10 or 0x12 or 0x14 or 0x16, 0x9C) => (0x1C, ((uint)(channel - 0x10) / 2 << 16) | 4u, 4, 0), (>= 0x18 and <= 0x1F, 0xBD) => (0x1D, ((uint)(channel - 0x18) << 16) | 5u, 0, 0), (>= 0x20 and <= 0x5F, 0xDD) => (0x1D, ((uint)(channel - 0x20) << 16) | 6u, 1, 0), _ => throw new InvalidDataException($"Unrecognized track channel/encoding {channel:X2} {encoding:X2}."), };
    }
}
