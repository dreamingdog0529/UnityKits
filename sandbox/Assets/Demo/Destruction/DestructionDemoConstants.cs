using Unity.Mathematics;

namespace UnityKits.Sandbox.DestructionDemo
{
    internal static class DestructionDemoConstants
    {
        internal const float FloorThickness = 1f;
        internal const float FloorHalfExtent = 30f;
        internal const float RaycastDistance = 200f;
        internal const float GuiPanelMargin = 12f;
        internal const float GuiClickGuardPadding = 4f;
        internal const int DeferredDisposeFixedSteps = 2;
        internal const float CollisionDamageScale = 1.5f;
        internal const float MinimumCollisionImpulse = 0.25f;
        internal const float DefaultFieldFalloffExponent = 1f;

        internal static readonly float4 FloorColor = new float4(0.24f, 0.26f, 0.28f, 1f);
    }
}
