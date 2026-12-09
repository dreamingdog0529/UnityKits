namespace UnityKits.Destruction
{
    public static class DestructionConstants
    {
        public const float MinColliderExtent = 0.001f;
        public const float ChunkColliderInset = 0.002f;
        public const float MaxChunkColliderInsetRatio = 0.05f;
        public const float MinMass = 0.01f;
        public const float MinStrainThreshold = 0.001f;
        public const float MinRadius = 0.001f;
        public const float DirectionEpsilonSq = 1e-6f;
        public const float DefaultChunkHalfExtent = 0.5f;
        public const int MinConvexHullVertexCount = 4;
        public const int UnassignedDetachmentGroupId = 0;
        public const int FirstDetachmentGroupId = 1;
        public const int MinSubClusterChunkCount = 2;

        public const float DefaultProximityTolerance = 0.05f;
        public const float DefaultChunkMass = 1f;
        public const float DefaultStrainThreshold = 10f;
        public const float DefaultConnectionStrength = 10f;
        public const float DefaultCollisionDamageScale = 1f;
        public const float DefaultMinimumCollisionImpulse = 0.5f;

        public const float DefaultDebrisMaxLifetime = 15f;
        public const float DefaultDebrisSleepSpeedThreshold = 0.15f;
        public const float DefaultDebrisSleepAngularSpeedThreshold = 0.25f;
        public const float DefaultDebrisSleepDuration = 1.5f;
    }
}
