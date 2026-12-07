using UnityEngine;

namespace UnityKits.Audio.Unity
{
    internal sealed class PlaybackDriver : MonoBehaviour
    {
        private UnityAudioBackend? _backend;

        internal void Initialize(UnityAudioBackend backend)
        {
            _backend = backend;
            enabled = false;
        }

        private void Update()
        {
            // Uses unscaledDeltaTime instead of deltaTime so fades do not stall while gameplay is paused via Time.timeScale = 0.
            _backend?.Tick(UnityEngine.Time.unscaledDeltaTime);
        }

        private void OnDestroy()
        {
            _backend?.OnHostDestroyed();
        }
    }
}
