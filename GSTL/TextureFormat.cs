using System;
using System.Collections.Generic;
using System.Text;

namespace TMLTool
{
    internal struct TextureFormat
    {
        public string Name;
        public uint Dxgi;
        public int UnitSize;
        public int BlockSide;

        public TextureFormat(string name, uint dxgi, int unitSize, int blockSide)
        {
            Name = name;
            Dxgi = dxgi;
            UnitSize = unitSize;
            BlockSide = blockSide;
        }
    }
}
