#if REFINEDUGUI_SUPPORT_SCENESCOPE
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityKits.SceneScope;

namespace UnityKits.RefinedUGUI.SceneScope
{
    public sealed class RefinedGroupScreenPresentation : IScreenPresentation
    {
        private const float ShownAlpha = 1f;

        private const float HiddenAlpha = 0f;

        private readonly RefinedGroup _group;

        private readonly bool _deactivateOnHide;

        private bool _isInputBlocked;

        private bool _isHidden;

        public RefinedGroupScreenPresentation(RefinedGroup group, bool deactivateOnHide = true)
        {
            if (group == null)
                throw new ArgumentNullException(nameof(group));

            _group = group;
            _deactivateOnHide = deactivateOnHide;
        }

        public UniTask ShowAsync(CancellationToken cancellationToken)
        {
            _isHidden = false;
            _group.gameObject.SetActive(true);
            _group.Alpha = ShownAlpha;
            _group.Interactable = true;
            _group.BlocksRaycasts = !_isInputBlocked;
            return UniTask.CompletedTask;
        }

        public UniTask HideAsync(CancellationToken cancellationToken)
        {
            _isHidden = true;
            _group.BlocksRaycasts = false;
            _group.Interactable = false;
            _group.Alpha = HiddenAlpha;
            if (_deactivateOnHide)
            {
                _group.gameObject.SetActive(false);
            }

            return UniTask.CompletedTask;
        }

        public void SetInputBlocked(bool isBlocked)
        {
            _isInputBlocked = isBlocked;
            if (!_isHidden)
            {
                _group.BlocksRaycasts = !isBlocked;
            }
        }
    }
}
#endif
