using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace UnityKits.SceneScope.Navigation.Unity
{
    public sealed class GameObjectScreenPresentation : IScreenPresentation
    {
        private readonly GameObject _root;
        private readonly GameObject? _blocker;

        public GameObjectScreenPresentation(GameObject root, GameObject? blocker = null)
        {
            if (root == null)
                throw new ArgumentNullException(nameof(root));

            _root = root;
            _blocker = blocker;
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

        public void SetInputBoundary(bool isBlocked)
        {
            if (_blocker != null)
                _blocker.SetActive(isBlocked);
        }
    }
}
