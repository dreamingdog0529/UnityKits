namespace UnityKits.EaseChain
{
    public delegate void TweenUpdateCallback<TValue, TState>(TValue value, TState state);

    public delegate void TweenCallback<TState>(TState state);
}
