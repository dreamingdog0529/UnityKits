using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.RefinedUGUI
{
    [RequireComponent(typeof(CanvasGroup))]
    public class RefinedGroup : MonoBehaviour
    {
        private const float NeutralAlpha = 1f;

        private static readonly Stack<List<IGroupStateReceiver>> _receiverListPool = new();

        [SerializeField]
        private float _alpha = NeutralAlpha;

        [SerializeField]
        private bool _interactable = true;

        [SerializeField]
        private bool _blocksRaycasts = true;

        [SerializeField]
        private bool _ignoreParentGroups;

        private CanvasGroup? _canvasGroup;

        public float Alpha
        {
            get => Mathf.Clamp01(_alpha);
            set
            {
                var clamped = Mathf.Clamp01(value);
                if (Mathf.Approximately(Alpha, clamped))
                    return;

                _alpha = clamped;
                SyncAlphaToCanvasGroup();
            }
        }

        public bool Interactable
        {
            get => _interactable;
            set
            {
                if (_interactable == value)
                    return;

                _interactable = value;
                SyncCanvasGroup();
                NotifyReceiversInSubtree();
            }
        }

        public bool BlocksRaycasts
        {
            get => _blocksRaycasts;
            set
            {
                if (_blocksRaycasts == value)
                    return;

                _blocksRaycasts = value;
                SyncCanvasGroup();
                NotifyReceiversInSubtree();
            }
        }

        public bool IgnoreParentGroups
        {
            get => _ignoreParentGroups;
            set
            {
                if (_ignoreParentGroups == value)
                    return;

                _ignoreParentGroups = value;
                SyncCanvasGroup();
                NotifyReceiversInSubtree();
            }
        }

        protected virtual void Awake()
        {
            SyncCanvasGroup();
        }

        protected virtual void OnEnable()
        {
            SyncCanvasGroup();
            NotifyReceiversInSubtree();
        }

        protected virtual void OnDisable()
        {
            SyncCanvasGroup();
            NotifyReceiversInSubtree();
        }

        protected virtual void OnTransformParentChanged()
        {
            NotifyReceiversInSubtree();
        }

        protected virtual void OnTransformChildrenChanged()
        {
            NotifyReceiversInSubtree();
        }

        protected virtual void OnValidate()
        {
            _alpha = Mathf.Clamp01(_alpha);
            SyncCanvasGroup();
            NotifyReceiversInSubtree();
        }

        private CanvasGroup? ResolveCanvasGroup()
        {
            if (_canvasGroup == null)
            {
                _canvasGroup = GetComponent<CanvasGroup>();
            }

            return _canvasGroup;
        }

        private void SyncAlphaToCanvasGroup()
        {
            var canvasGroup = ResolveCanvasGroup();
            if (canvasGroup == null)
                return;

            canvasGroup.alpha = enabled ? Mathf.Clamp01(_alpha) : NeutralAlpha;
        }

        private void SyncCanvasGroup()
        {
            var canvasGroup = ResolveCanvasGroup();
            if (canvasGroup == null)
                return;

            if (enabled)
            {
                canvasGroup.alpha = Mathf.Clamp01(_alpha);
                canvasGroup.interactable = _interactable;
                canvasGroup.blocksRaycasts = _blocksRaycasts;
                canvasGroup.ignoreParentGroups = _ignoreParentGroups;
            }
            else
            {
                // Keep the paired CanvasGroup neutral while disabled so ancestor groups flow through unchanged.
                canvasGroup.alpha = NeutralAlpha;
                canvasGroup.interactable = true;
                canvasGroup.blocksRaycasts = true;
                canvasGroup.ignoreParentGroups = false;
            }
        }

        private void NotifyReceiversInSubtree()
        {
            var receivers = RentReceiverList();
            try
            {
                GetComponentsInChildren(true, receivers);
                for (var i = 0; i < receivers.Count; i++)
                {
                    receivers[i].RefreshHierarchyState();
                }
            }
            finally
            {
                ReturnReceiverList(receivers);
            }
        }

        private static List<IGroupStateReceiver> RentReceiverList()
        {
            return _receiverListPool.Count > 0 ? _receiverListPool.Pop() : new List<IGroupStateReceiver>();
        }

        private static void ReturnReceiverList(List<IGroupStateReceiver> list)
        {
            list.Clear();
            _receiverListPool.Push(list);
        }
    }
}
