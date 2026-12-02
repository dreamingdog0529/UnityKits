namespace UnityKits.Movement
{
    public readonly struct LandingInfo
    {
        public LandingInfo(float fallSpeed, GroundInfo ground)
        {
            FallSpeed = fallSpeed;
            Ground = ground;
        }

        public float FallSpeed { get; }

        public GroundInfo Ground { get; }
    }
}
