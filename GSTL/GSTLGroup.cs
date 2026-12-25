namespace TMLTool
{
    public struct GSTLGroup
    {
        public int Index;
        public uint Tag;
        public uint Size;
        public int Width;
        public int Height;
        public int Faces;
        public int MipCount;
        public int TileMode;
        public TextureLayout Layout;

        internal void Read(BinaryReader reader)
        {
            Tag = reader.ReadUInt32();
            Width = reader.ReadUInt16();
            Height = reader.ReadUInt16();
            Faces = reader.ReadByte();
            MipCount = reader.ReadByte() >> 4;
            TileMode = reader.ReadByte() & 31;
            reader.ReadByte();
            Size = reader.ReadUInt32();
        }
    }
}
