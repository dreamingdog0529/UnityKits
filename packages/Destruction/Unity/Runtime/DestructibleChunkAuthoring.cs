using UnityEngine;

namespace UnityKits.Destruction
{
    public sealed class DestructibleChunkAuthoring : MonoBehaviour
    {
        public float Mass = DestructionConstants.DefaultChunkMass;
        public float StrainThreshold = DestructionConstants.DefaultStrainThreshold;
        public bool IsAnchor;
        public Vector3 OverrideHalfExtents;
    }
}
