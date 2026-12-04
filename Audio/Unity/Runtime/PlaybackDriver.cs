using UnityEngine;

namespace UnityKits.Audio
{
    internal sealed class PlaybackDriver : MonoBehaviour
    {
        private AudioEngine? _engine;

        internal void Initialize(AudioEngine engine)
        {
            _engine = engine;
            enabled = false;
        }

        private void Update()
        {
            // Uses unscaledDeltaTime instead of deltaTime so fades do not stall while gameplay is paused via Time.timeScale = 0.
            _engine?.Tick(UnityEngine.Time.unscaledDeltaTime);
        }

        private void OnDestroy()
        {
            _engine?.OnHostDestroyed();
        }
    }
}
