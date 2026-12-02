#if REFINEDUGUI_SUPPORT_EASECHAIN
using System;
using EaseChain;
using UnityEngine;

namespace RefinedUGUI
{
    public enum PressableVisualStateKind
    {
        Normal,
        Highlighted,
        Pressed,
        Disabled,
    }

    [Serializable]
    public struct PressableVisualStateSettings
    {
        public Color Color;

        public float Scale;

        public Vector2 AnchoredPositionOffset;

        public float Duration;

        public Ease Ease;

        public static PressableVisualStateSettings CreateDefault(Color color)
        {
            return new PressableVisualStateSettings
            {
                Color = color,
                Scale = 1f,
                AnchoredPositionOffset = Vector2.zero,
                Duration = PressableTweenDriver.DefaultDuration,
                Ease = Ease.OutQuad,
            };
        }
    }
}
#endif
