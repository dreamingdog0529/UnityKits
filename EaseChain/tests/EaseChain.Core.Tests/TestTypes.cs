namespace UnityKits.EaseChain.Tests
{
    public struct Vec
    {
        public float X { get; set; }
        public float Y { get; set; }

        public Vec(float x, float y)
        {
            X = x;
            Y = y;
        }
    }

    public struct VecInterpolator : ITweenInterpolator<Vec>
    {
        public Vec Zero => new Vec(0f, 0f);

        public Vec Lerp(Vec from, Vec to, float t)
        {
            return new Vec(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t);
        }

        public Vec Add(Vec current, Vec delta)
        {
            return new Vec(current.X + delta.X, current.Y + delta.Y);
        }
    }
}
