using UnityKits.SignalRouter.Adapters;

namespace UnityKits.SignalRouter.Unity
{
    public interface IUnityEffectFrameHooks
    {
        void OnFrameBegin();

        void OnPhaseCompleted(FramePhase phase);
    }
}
