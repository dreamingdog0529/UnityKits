namespace UnityKits.Movement
{
    // 着地した瞬間の情報。CharacterMotor.Landed で流れる。
    public readonly struct LandingInfo
    {
        public LandingInfo(float fallSpeed, GroundInfo ground)
        {
            FallSpeed = fallSpeed;
            Ground = ground;
        }

        // 着地直前の落下速度（正の値）。
        public float FallSpeed { get; }

        // 着地した地面。
        public GroundInfo Ground { get; }
    }
}
