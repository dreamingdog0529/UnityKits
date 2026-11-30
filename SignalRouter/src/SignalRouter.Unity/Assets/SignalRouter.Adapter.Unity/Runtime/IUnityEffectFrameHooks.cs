using SignalRouter.AdapterSdk;

namespace SignalRouter.Adapter.Unity
{
    public interface IUnityEffectFrameHooks
    {
        void OnFrameBegin();

        void OnPhaseCompleted(FramePhase phase);
    }
}
