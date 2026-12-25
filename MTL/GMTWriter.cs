using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TMLTool
{
    internal class GMTWriter
    {
        private static int HeaderSize = 0x80;
        private static int AnimationSize = 0x40;
        private static uint GmtVersion = 0x00020003;
        private static uint MotionFlags = 0x01010000;
        private static uint FaceFlags = 0x01042107;
        private static int CurveIndexBits = 26;

        private class Animation
        {
            public MTLAnimation Data;
            public long FirstGraph;
            public long GraphOffset;
            public long GraphSize;
            public long FirstBone;
            public long FirstCurve;
            public long ValueOffset;
            public long ValueSize;

            public Animation(MTLAnimation data, long firstGraph, long graphOffset, long graphSize, long firstBone, long firstCurve, long valueOffset, long valueSize)
            {
                Data = data;
                FirstGraph = firstGraph;
                GraphOffset = graphOffset;
                GraphSize = graphSize;
                FirstBone = firstBone;
                FirstCurve = firstCurve;
                ValueOffset = valueOffset;
                ValueSize = valueSize;
            }
        }

        public static void Convert(MTLArchive archive, MTLGroup group, string path)
        {
            var animations = new List<Animation>(group.Count);
            long graphs = 0, bones = 0, curves = 0, graphBytes = 0, valueBytes = 0;

            for (int i = 0; i < group.Count; i++)
            {
                MTLAnimation data = archive.ReadClip(group.FirstClip + i);
                long graphSize = data.Graphs.Sum(graph => (long)graph.Size);
                long valueSize = 0;

                foreach (MTLCurve track in data.Curves)
                {
                    valueSize = valueSize + Align(track.Size, 4);
                }

                animations.Add(new Animation(data, graphs, graphBytes, graphSize, bones, curves, valueBytes, valueSize));
                graphs += data.Graphs.Length;
                bones += data.Bones.Length;
                curves += data.Curves.Count;
                graphBytes = graphBytes + Align(graphSize, 64);
                valueBytes = valueBytes + Align(valueSize, 64);
            }

            if (!(group.Count + bones <= ushort.MaxValue && curves < (1 << CurveIndexBits) && animations.All(animation => animation.Data.Bones.All(bone => bone.CurveCount < (1 << (32 - CurveIndexBits))))))
            {
                throw new InvalidDataException("GMT map indexes exceed the v0x20003 field widths.");
            }

            long animationOffset = HeaderSize;
            long graphIndexOffset = animationOffset + (long)group.Count * AnimationSize;
            long graphDataOffset = Align(graphIndexOffset + graphs * 8, 64);
            long nameOffset = graphDataOffset + graphBytes;
            long nameCount = group.Count + bones;
            long animationMapOffset = nameOffset + nameCount * 32;
            long boneMapOffset = Align(animationMapOffset + (long)group.Count * 4, 32);
            long curveOffset = boneMapOffset + bones * 4;
            long valueDataOffset = curveOffset + curves * 16;
            long fileSize = valueDataOffset + valueBytes;

            if (fileSize > int.MaxValue)
            {
                throw new InvalidDataException("GMT file size exceeds the v0x20003 field width.");
            }

            string staged = Path.Combine(Path.GetDirectoryName(path), $".gmt-{Guid.NewGuid():N}.tmp");

            try
            {
                using (BinaryWriter writer = new BinaryWriter(new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None)))
                {
                    writer.Write(0x54475347u);
                    writer.Write(0x21u);
                    writer.Write(GmtVersion);
                    writer.Write((int)fileSize);
                    archive.WriteName(writer, group.NameIndex);
                    WriteInts(writer, group.Count, animationOffset, graphs, graphIndexOffset, graphBytes, graphDataOffset, nameCount, nameOffset, group.Count, animationMapOffset, bones, boneMapOffset, curves, curveOffset, valueBytes, valueDataOffset);
                    WriteInts(writer, 0, 0, 0);
                    string groupName = archive.GetName(group.NameIndex);
                    writer.Write(groupName is "f_com_man_test" or "f_com_woman_test" ? FaceFlags : MotionFlags);

                    for (int i = 0; i < animations.Count; i++)
                    {
                        Animation animation = animations[i];
                        WriteInts(writer, 0, animation.Data.Clip.FrameCount, i);
                        writer.Write(animation.Data.Clip.Fps);
                        WriteInts(writer, i, i, animation.FirstBone, animation.Data.Bones.Length, animation.Data.Curves.Count, animation.FirstGraph, animation.Data.Graphs.Length, animation.ValueSize, valueDataOffset + animation.ValueOffset, animation.GraphSize, graphDataOffset + animation.GraphOffset, 0);
                    }

                    foreach (Animation animation in animations)
                    {
                        long nextGraph = graphDataOffset + animation.GraphOffset;

                        foreach (MTLGraph graph in animation.Data.Graphs)
                        {
                            writer.Write((int)nextGraph);
                            nextGraph += graph.Size;
                        }
                    }

                    PadTo(writer, graphDataOffset);

                    foreach (Animation animation in animations)
                    {
                        foreach (MTLGraph graph in animation.Data.Graphs)
                        {
                            writer.Write(animation.Data.Raw, graph.Offset, graph.Size);
                        }

                        PadTo(writer, graphDataOffset + animation.GraphOffset + Align(animation.GraphSize, 64));
                    }

                    for (int i = 0; i < group.Count; i++)
                    {
                        archive.WriteName(writer, group.FirstName + i);
                    }

                    foreach (Animation animation in animations)
                    {
                        for (int i = 0; i < animation.Data.Bones.Length; i++)
                        {
                            archive.WriteBoneName(writer, animation.Data.Clip, i);
                        }
                    }

                    foreach (Animation animation in animations)
                    {
                        writer.Write((ushort)(group.Count + animation.FirstBone));
                        writer.Write((ushort)animation.Data.Bones.Length);
                    }

                    PadTo(writer, boneMapOffset);

                    foreach (Animation animation in animations)
                    {
                        foreach (MTLBone bone in animation.Data.Bones)
                        {
                            writer.Write((uint)(animation.FirstCurve + bone.FirstCurve) | ((uint)bone.CurveCount << CurveIndexBits));
                        }
                    }

                    PadTo(writer, curveOffset);

                    foreach (Animation animation in animations)
                    {
                        long value = valueDataOffset + animation.ValueOffset;

                        foreach (MTLCurve curve in animation.Data.Curves)
                        {
                            WriteInts(writer, animation.FirstGraph + curve.Graph, value);
                            writer.Write(curve.Property);
                            writer.Write(curve.Format);
                            value += Align(curve.Size, 4);
                        }
                    }

                    foreach (Animation animation in animations)
                    {
                        foreach (MTLCurve curve in animation.Data.Curves)
                        {
                            writer.Write(animation.Data.Raw, curve.Offset, curve.Size);
                            PadTo(writer, writer.BaseStream.Position + Align(curve.Size, 4) - curve.Size);
                        }

                        PadTo(writer, valueDataOffset + animation.ValueOffset + Align(animation.ValueSize, 64));
                    }

                    PadTo(writer, Align(fileSize, 64));
                }

                File.Move(staged, path);
            }
            finally
            {
                File.Delete(staged);
            }
        }

        static long Align(long size, int alignment) => (size + alignment - 1) & -alignment;

        static void WriteInts(BinaryWriter writer, params long[] values)
        {
            foreach (long value in values)
            {
                writer.Write((int)value);
            }
        }

        static byte[] Zeros = new byte[64];

        static void PadTo(BinaryWriter writer, long offset)
        {
            long count = offset - writer.BaseStream.Position;

            if (count < 0)
            {
                throw new InvalidDataException("GMT section overlaps the previous section.");
            }

            while (count != 0)
            {
                int step = (int)Math.Min(count, Zeros.Length);
                writer.Write(Zeros, 0, step);
                count -= step;
            }
        }
    }
}
