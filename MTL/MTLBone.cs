namespace TMLTool
{
    public struct MTLBone
    {
        public int FirstCurve;
        public int CurveCount;

        public MTLBone(int firstCurve, int curveCount)
        {
            FirstCurve = firstCurve;
            CurveCount = curveCount;
        }
    }
}
