namespace TMLTool
{
    public struct MTLCurve
    {
        public int Graph;
        public int Offset;
        public int Size;
        public uint Property;
        public uint Format;

        public MTLCurve(int graph, int offset, int size, uint property, uint format)
        {
            Graph = graph;
            Offset = offset;
            Size = size;
            Property = property;
            Format = format;
        }
    }
}
