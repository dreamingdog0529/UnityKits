namespace UnityKits.EaseChain
{
    public static class TweenDriver
    {
        public static void Tick(float deltaTime, float unscaledDeltaTime)
        {
            TweenEngine.UpdateBoth(deltaTime, unscaledDeltaTime);
        }
    }
}
