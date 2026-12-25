namespace TMLTool
{
    public struct MTLGroup
    {
        public int Index;
        public int Count;
        public int FirstName;
        public int FirstClip;
        public int NameIndex;

        public MTLGroup(int index, int count, int firstName, int firstClip, int nameIndex)
        {
            Index = index;
            Count = count;
            FirstName = firstName;
            FirstClip = firstClip;
            NameIndex = nameIndex;
        }
    }
}
