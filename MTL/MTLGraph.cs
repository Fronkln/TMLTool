namespace TMLTool
{
    public struct MTLGraph
    {
        public int Offset;
        public int Size;
        public int Keys;

        public MTLGraph(int offset, int size, int keys)
        {
            Offset = offset;
            Size = size;
            Keys = keys;
        }
    }
}
