using System;
using System.IO;
using System.Numerics;
using System.Text;

namespace TMLTool
{
    public class TextureLayout
    {
        private static TextureFormat R8 = new("R8_UNORM", 61, 1, 1);
        private static TextureFormat RG16 = new("RG16_UNORM", 35, 4, 1);
        private static TextureFormat RGBA8 = new("RGBA8_UNORM", 28, 4, 1);
        private static TextureFormat BGRA8 = new("BGRA8_UNORM", 87, 4, 1);
        private static TextureFormat RGBA16F = new("RGBA16F", 10, 8, 1);
        private static TextureFormat BC1 = new("BC1_UNORM", 71, 8, 4);
        private static TextureFormat BC2 = new("BC2_UNORM", 74, 16, 4);
        private static TextureFormat BC3 = new("BC3_UNORM", 77, 16, 4);
        private static TextureFormat BC4 = new("BC4_UNORM", 80, 8, 4);
        private static TextureFormat BC5 = new("BC5_UNORM", 83, 16, 4);
        private static TextureFormat BC6 = new("BC6H_UF16", 95, 16, 4);
        private static TextureFormat BC7 = new("BC7_UNORM", 98, 16, 4);

        private static int[] XBits1 = [0, 1, 2, 3, 9, 11, 13, 15];
        private static int[] YBits1 = [4, 5, 6, 7, 8, 10, 12, 14];
        private static int[] XBits4 = [0, 1, 5, 7, 9, 11, 13];
        private static int[] YBits4 = [2, 3, 4, 6, 8, 10, 12];
        private static int[] XBits8 = [0, 3, 4, 6, 8, 10, 12];
        private static int[] YBits8 = [1, 2, 5, 7, 9, 11];
        private static int[] XBits16 = [2, 3, 5, 7, 9, 11];
        private static int[] YBits16 = [0, 1, 4, 6, 8, 10];


        private TextureFormat format;
        private int faceStride;
        private bool opaque;
        private TextureMip[] mips;
        public int MipFlags;
        public int Width;
        public int Height;
        public int Faces;
        public int MipCount;
        public uint StoredSize;
        public string Name;
        public int RowBytes;

        private TextureLayout(TextureFormat format, int width, int height, int faces, int faceStride, bool opaque, TextureMip[] mips, int mipFlags)
        {
            this.format = format;
            Width = width;
            Height = height;
            Faces = faces;
            this.faceStride = faceStride;
            this.opaque = opaque;
            this.mips = mips;
            MipFlags = mipFlags;
            MipCount = mips.Length;
            StoredSize = (uint)(faceStride * faces);
            Name = format.Name;
            RowBytes = mips[0].Columns.Length * format.UnitSize;
        }

        public static TextureLayout Create(uint tag, int width, int height, int faces, int mipCount, int tileMode, uint? storedSize = null)
        {
            TextureFormat format = (tag & 0x1FF)
                switch
            {
                0x01 => R8,
                0x17 => RG16,
                0x38 => tag == 0x089E5C38 ? BGRA8 : RGBA8,
                0x47 => RGBA16F,
                0xA9 => BC1,
                0xAB => BC2,
                0xAD => BC3,
                0xAF => BC4,
                0xB1 => BC5,
                0xB3 => BC6,
                0xB5 => BC7,
                _ => new TextureFormat()
            };

            int tileLog = tileMode switch { 1 => 8, 5 => 12, 9 => 16, _ => 0 };

            if (tileLog == 0 || width == 0 || height == 0 || faces is not (1 or 6) || (faces == 6 && width != height) || mipCount == 0 || mipCount > BitOperations.Log2((uint)Math.Max(width, height)) + 1 || storedSize > Array.MaxLength)
            {
                return null;
            }

            int tileBytes = 1 << tileLog;
            int unitLog = BitOperations.Log2((uint)format.UnitSize);
            int addressBits = tileLog - unitLog;
            var (allXBits, allYBits) = format.UnitSize switch { 1 => (XBits1, YBits1), 4 => (XBits4, YBits4), 8 => (XBits8, YBits8), 16 => (XBits16, YBits16), _ => throw new InvalidOperationException() };
            int[] xBits = allXBits[..CountBits(allXBits, addressBits)];
            int[] yBits = allYBits[..CountBits(allYBits, addressBits)];
            int tileWidth = 1 << xBits.Length;
            int tileHeight = 1 << yBits.Length;
            int tailLimit = tileMode == 1 || mipCount == 1 ? 0 : tileLog - 4;
            var widths = new int[mipCount];
            var heights = new int[mipCount];
            int firstTail = mipCount;

            for (int level = 0; level < mipCount; level++)
            {
                widths[level] = DivideUp(Math.Max(1, width >> level), format.BlockSide);
                heights[level] = DivideUp(Math.Max(1, height >> level), format.BlockSide);

                if (firstTail == mipCount && mipCount - level <= tailLimit && widths[level] <= tileWidth / 2 && heights[level] <= tileHeight)
                {
                    firstTail = level;
                }
            }

            long slice = firstTail < mipCount ? tileBytes : 0;

            for (int level = firstTail - 1; level >= 0; level--)
            {
                slice += (long)DivideUp(widths[level], tileWidth) * DivideUp(heights[level], tileHeight) * tileBytes;
            }

            if (slice * faces > Array.MaxLength || (storedSize.HasValue && slice * faces != storedSize.Value))
            {
                return null;
            }

            var mips = new TextureMip[mipCount];
            int offset = firstTail < mipCount ? tileBytes : 0;

            for (int level = firstTail - 1; level >= 0; level--)
            {
                int tileColumns = DivideUp(widths[level], tileWidth);
                mips[level] = MakeMip(offset, widths[level], heights[level], 0, 0, tileColumns, tileWidth, tileHeight, tileBytes, format.UnitSize, xBits, yBits);
                offset += tileColumns * DivideUp(heights[level], tileHeight) * tileBytes;
            }

            for (int level = firstTail; level < mipCount; level++)
            {
                int slot = tailLimit - 1 - (level - firstTail);
                int tailOffset = slot > 6 ? 16 << slot : slot << 8;
                int x = Compact(tailOffset >> unitLog, xBits);
                int y = Compact(tailOffset >> unitLog, yBits);

                if (x + widths[level] > tileWidth || y + heights[level] > tileHeight)
                {
                    return null;
                }

                mips[level] = MakeMip(0, widths[level], heights[level], x, y, 1, tileWidth, tileHeight, tileBytes, format.UnitSize, xBits, yBits);
            }

            return new TextureLayout(format, width, height, faces, (int)slice, ((tag >> 18) & 7) == 1, mips, Math.Max(1, firstTail) * 2 + (tileMode == 9 ? 1 : 0));
        }

        private static TextureMip MakeMip(int offset, int width, int height, int originX, int originY, int tileColumns, int tileWidth, int tileHeight, int tileBytes, int unitSize, int[] xBits, int[] yBits)
        {
            var columns = new int[width];
            var rows = new int[height];

            for (int i = 0; i < width; i++)
            {
                int x = originX + i;
                columns[i] = x / tileWidth * tileBytes + Spread(x, xBits) * unitSize;
            }

            for (int i = 0; i < height; i++)
            {
                int y = originY + i;
                rows[i] = y / tileHeight * tileColumns * tileBytes + Spread(y, yBits) * unitSize;
            }

            TextureMip mip = new TextureMip();
            mip.Offset = offset;
            mip.Columns = columns;
            mip.Rows = rows;

            return mip;
        }

        private static int CountBits(int[] bits, int limit)
        {
            int count = 0;

            while (count < bits.Length && bits[count] < limit)
            {
                count++;
            }

            return count;
        }

        private static int DivideUp(int value, int divisor) => (value + divisor - 1) / divisor;

        private static int Spread(int coordinate, int[] bits)
        {
            int result = 0;

            for (int i = 0; i < bits.Length; i++)
            {
                result |= ((coordinate >> i) & 1) << bits[i];
            }

            return result;
        }

        private static int Compact(int address, int[] bits)
        {
            int result = 0;

            for (int i = 0; i < bits.Length; i++)
            {
                result |= ((address >> bits[i]) & 1) << i;
            }

            return result;
        }

        public void WriteDDS(Stream output, byte[] data, byte[] row)
        {
            bool compressed = format.BlockSide > 1;
            bool cubemap = Faces == 6;
            bool hasMipmaps = mips.Length > 1;
            using BinaryWriter writer = new BinaryWriter(output, Encoding.ASCII, true);

            writer.Write(0x20534444u);
            writer.Write(124u);
            writer.Write(0x1007u | (compressed ? 0x80000u : 8u) | (hasMipmaps ? 0x20000u : 0u));
            writer.Write(Height);
            writer.Write(Width);
            writer.Write(compressed ? RowBytes * mips[0].Rows.Length : RowBytes);
            writer.Write(0u);
            writer.Write(mips.Length);
            writer.Write(new byte[44]);

            writer.Write(32u);
            writer.Write(4u);
            writer.Write(0x30315844u);
            writer.Write(new byte[20]);

            writer.Write(0x1000u | (cubemap || hasMipmaps ? 8u : 0u) | (hasMipmaps ? 0x400000u : 0u));
            writer.Write(cubemap ? 0xFE00u : 0u);
            writer.Write(new byte[12]);

            writer.Write(format.Dxgi);
            writer.Write(3u);
            writer.Write(cubemap ? 4u : 0u);
            writer.Write(1u);
            writer.Write(opaque ? 3u : 0u);

            for (int face = 0; face < Faces; face++)
            {
                int sliceOffset = face * faceStride;

                foreach (TextureMip mip in mips)
                {
                    foreach (int rowOffset in mip.Rows)
                    {
                        int sourceOffset = sliceOffset + mip.Offset + rowOffset;
                        int rowLength = 0;

                        foreach (int columnOffset in mip.Columns)
                        {
                            Array.Copy(data, sourceOffset + columnOffset, row, rowLength, format.UnitSize);
                            rowLength += format.UnitSize;
                        }

                        writer.Write(row, 0, rowLength);
                    }
                }
            }
        }

        public static TextureLayout CreateFromDDS(Stream input, out uint tag)
        {
            DDSInfo info = ReadDDS(input);
            tag = GetTag(info.DXGI);

            return CreateTiledDDS(input, info, tag);
        }

        internal TextureLayout CreateReplacement(Stream input, ref uint tag)
        {
            DDSInfo info = ReadDDS(input);

            if (info.DXGI == format.Dxgi && info.Width == Width && info.Height == Height && info.MipCount == MipCount && info.Faces == Faces)
            {
                ValidateDDS(input, info);

                return this;
            }

            if (info.DXGI != format.Dxgi)
            {
                tag = GetTag(info.DXGI);
            }

            return CreateTiledDDS(input, info, tag);
        }

        private static uint GetTag(uint dxgi)
        {
            return dxgi switch { 61 => 0x08264801, 35 => 0x08845817, 28 => 0x089F5838, 87 => 0x089E5C38, 10 => 0x091F5847, 71 => 0x051F58A9, 74 => 0x061F58AB, 77 => 0x061F58AD, 80 => 0x051248AF, 83 => 0x060458B1, 95 => 0x060758B3, 98 => 0x061F58B5, _ => 0 };
        }

        private static TextureLayout CreateTiledDDS(Stream input, DDSInfo info, uint tag)
        {
            if (tag == 0 || info.Width > ushort.MaxValue || info.Height > ushort.MaxValue || info.MipCount > 15)
            {
                throw new InvalidDataException("Unsupported DDS format, dimensions or mip count for a TXL texture.");
            }

            TextureLayout layout = Create(tag, (int)info.Width, (int)info.Height, info.Faces, (int)info.MipCount, 5);

            if (layout is null)
            {
                throw new InvalidDataException("Error creating layout for the DDS.");
            }

            layout.ValidateDDS(input, info);

            return layout;
        }

        private static DDSInfo ReadDDS(Stream input)
        {
            using BinaryReader reader = new BinaryReader(input, Encoding.ASCII, true);
            DDSInfo info = new DDSInfo();

            uint magic = reader.ReadUInt32();
            uint headerSize = reader.ReadUInt32();
            uint flags = reader.ReadUInt32();
            info.Height = reader.ReadUInt32();
            info.Width = reader.ReadUInt32();
            uint pitch = reader.ReadUInt32();
            uint depth = reader.ReadUInt32();
            info.MipCount = Math.Max(1u, reader.ReadUInt32());
            input.ReadExactly(new byte[44]);

            uint pixelFormatSize = reader.ReadUInt32();
            uint pixelFormatFlags = reader.ReadUInt32();
            uint fourCC = reader.ReadUInt32();
            uint bitCount = reader.ReadUInt32();
            uint redMask = reader.ReadUInt32();
            uint greenMask = reader.ReadUInt32();
            uint blueMask = reader.ReadUInt32();
            uint alphaMask = reader.ReadUInt32();

            reader.ReadUInt32();
            uint caps2 = reader.ReadUInt32();
            input.ReadExactly(new byte[12]);

            if (magic != 0x20534444 || headerSize != 124 || pixelFormatSize != 32)
            {
                throw new InvalidDataException("Invalid DDS header.");
            }

            if ((caps2 & 0x200000) != 0 || depth > 1)
            {
                throw new InvalidDataException("Volume textures are unsupported.");
            }

            bool cubemap;

            if ((pixelFormatFlags & 4) != 0 && fourCC == 0x30315844)
            {
                info.DXGI = reader.ReadUInt32();
                uint resourceDimension = reader.ReadUInt32();
                uint miscFlags = reader.ReadUInt32();
                uint arraySize = reader.ReadUInt32();
                reader.ReadUInt32();
                cubemap = (miscFlags & 4) != 0;

                if (resourceDimension != 3 || arraySize != 1)
                {
                    throw new InvalidDataException("Expected a single 2D texture or cubemap.");
                }
            }
            else
            {
                info.DXGI = LegacyDxgi(pixelFormatFlags, fourCC, bitCount, redMask, greenMask, blueMask, alphaMask);
                cubemap = (caps2 & 0x200) != 0;

                if ((caps2 & 0xFE00) != (cubemap ? 0xFE00u : 0u))
                {
                    throw new InvalidDataException("A DDS cubemap must contain all six faces.");
                }
            }

            info.Faces = cubemap ? 6 : 1;
            info.Pitch = (flags & 8) != 0 ? pitch : null;

            return info;
        }

        private void ValidateDDS(Stream input, DDSInfo info)
        {
            if (info.Width != Width || info.Height != Height || info.MipCount != mips.Length)
            {
                throw new InvalidDataException($"Expected {Width}x{Height} and {mips.Length} mip level(s).");
            }

            if (info.DXGI != format.Dxgi || info.Faces != Faces)
            {
                throw new InvalidDataException($"Expected {format.Name} with {(Faces == 6 ? "six cubemap faces" : "one 2D face")}.");
            }

            if (format.BlockSide == 1 && info.Pitch.HasValue && info.Pitch.Value != RowBytes)
            {
                throw new InvalidDataException($"Expected a tightly packed DDS row pitch of {RowBytes} bytes.");
            }

            long dataSize = 0;

            foreach (TextureMip mip in mips)
            {
                dataSize += (long)mip.Rows.Length * mip.Columns.Length * format.UnitSize;
            }

            dataSize *= Faces;

            if (input.Length - input.Position != dataSize)
            {
                throw new InvalidDataException($"Expected {dataSize} bytes of DDS texture data.");
            }
        }

        public void ReadDDS(Stream input, byte[] data, byte[] row)
        {
            ValidateDDS(input, ReadDDS(input));

            for (int face = 0; face < Faces; face++)
            {
                int sliceOffset = face * faceStride;

                foreach (TextureMip mip in mips)
                {
                    int rowLength = mip.Columns.Length * format.UnitSize;

                    foreach (int rowOffset in mip.Rows)
                    {
                        input.ReadExactly(row, 0, rowLength);
                        int destinationOffset = sliceOffset + mip.Offset + rowOffset;
                        int rowPosition = 0;

                        foreach (int columnOffset in mip.Columns)
                        {
                            Array.Copy(row, rowPosition, data, destinationOffset + columnOffset, format.UnitSize);
                            rowPosition += format.UnitSize;
                        }
                    }
                }
            }
        }

        private static uint LegacyDxgi(uint flags, uint fourCC, uint bitCount, uint redMask, uint greenMask, uint blueMask, uint alphaMask)
        {
            if ((flags & 4) != 0)
            {
                return fourCC switch { 0x31545844 => BC1.Dxgi, 0x33545844 => BC2.Dxgi, 0x35545844 => BC3.Dxgi, 0x31495441 or 0x55344342 => BC4.Dxgi, 0x32495441 or 0x55354342 => BC5.Dxgi, 34 => RG16.Dxgi, 113 => RGBA16F.Dxgi, _ => 0 };
            }

            if ((flags & 0x20040) == 0)
            {
                return 0;
            }

            return (bitCount, redMask, greenMask, blueMask, alphaMask) switch { (8, 0xFF, 0, 0, 0) => R8.Dxgi, (32, 0xFFFF, 0xFFFF0000, 0, 0) => RG16.Dxgi, (32, 0xFF, 0xFF00, 0xFF0000, 0xFF000000) => RGBA8.Dxgi, (32, 0xFF0000, 0xFF00, 0xFF, 0xFF000000) => BGRA8.Dxgi, _ => 0 };
        }
    }
}
