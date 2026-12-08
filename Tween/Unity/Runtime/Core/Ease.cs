namespace UnityKits.Tween
{
    public enum Ease : byte
    {
        Linear = 0,
        InQuad,
        OutQuad,
        InOutQuad,
        InCubic,
        OutCubic,
        InOutCubic,
        InQuart,
        OutQuart,
        InOutQuart,
        InQuint,
        OutQuint,
        InOutQuint,
        InSine,
        OutSine,
        InOutSine,
        InExpo,
        OutExpo,
        InOutExpo,
        InCirc,
        OutCirc,
        InOutCirc,
        InBack,
        OutBack,
        InOutBack,
        InElastic,
        OutElastic,
        InOutElastic,
        InBounce,
        OutBounce,
        InOutBounce,
    }

    public enum LoopType : byte
    {
        Restart = 0,
        Yoyo = 1,
        Incremental = 2,
    }

    public enum TweenTimeMode : byte
    {
        Scaled = 0,
        Unscaled = 1,
        Fixed = 2,
    }

    public enum TweenUpdateTiming : byte
    {
        Update = 0,
        LateUpdate = 1,
        FixedUpdate = 2,
    }

    public enum ReplaceBehavior : byte
    {
        Cancel = 0,
        Complete = 1,
    }
}
