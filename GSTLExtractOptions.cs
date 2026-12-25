using System.Collections.Generic;

namespace TMLTool
{
    internal class GSTLExtractOptions
    {
        public List<string> Inputs = [];
        public string Output;
        public string RepackDirectory;
        public bool Overwrite;
    }
}
