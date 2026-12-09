using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace UnityKits.Navigation.Unity
{
    public sealed class GameObjectScreenPresentation : IScreenPresentation
    {
        private readonly GameObject _root;
        private readonly GameObject? _inputBlocker;

        public GameObjectScreenPresentation(GameObject root, GameObject? inputBlocker = null)
        {
            if (root == null)
                throw new ArgumentNullException(nameof(root));

            _root = root;
            _inputBlocker = inputBlocker;
        }

        public ValueTask ShowAsync(CancellationToken cancellationToken = default)
        {
            if (_root != null)
                _root.SetActive(true);
            return default;
        }

        public ValueTask HideAsync(CancellationToken cancellationToken = default)
        {
            if (_root != null)
                _root.SetActive(false);
            return default;
        }

        public void SetInputBlocked(bool isBlocked)
        {
            if (_inputBlocker != null)
                _inputBlocker.SetActive(isBlocked);
        }
    }
}
