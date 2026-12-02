using UnityKits.SignalRouter.AdapterSdk;

namespace UnityKits.SignalRouter.Adapter.Unity
{
    public interface IUnityEffectFrameHooks
    {
        void OnFrameBegin();

        void OnPhaseCompleted(FramePhase phase);
    }
}
