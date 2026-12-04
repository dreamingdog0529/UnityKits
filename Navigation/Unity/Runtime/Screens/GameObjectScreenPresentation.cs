using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace UnityKits.Navigation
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

        public UniTask ShowAsync(CancellationToken cancellationToken)
        {
            _root.SetActive(true);
            return UniTask.CompletedTask;
        }

        public UniTask HideAsync(CancellationToken cancellationToken)
        {
            _root.SetActive(false);
            return UniTask.CompletedTask;
        }

        public void SetInputBlocked(bool isBlocked)
        {
            if (_inputBlocker != null)
                _inputBlocker.SetActive(isBlocked);
        }
    }
}
