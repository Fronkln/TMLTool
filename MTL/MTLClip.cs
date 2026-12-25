namespace TMLTool
{
    public struct MTLClip
    {
        public int GraphCount;
        public int BoneCount;
        public int FrameCount;
        public int BoneSet;
        public float Fps;
        public long Offset;
        public int Size;

        public MTLClip(int graphCount, int boneCount, int frameCount, int boneSet, float fps, long offset, int size)
        {
            GraphCount = graphCount;
            BoneCount = boneCount;
            FrameCount = frameCount;
            BoneSet = boneSet;
            Fps = fps;
            Offset = offset;
            Size = size;
        }
    }
}
