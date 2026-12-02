namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class SampleButtonState
    {
        public string Label { get; internal set; } = "initial";

        public int InvokeCount { get; internal set; }

        public bool Closed { get; internal set; }
    }
}
