using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI
{
    public class RefinedToggle : Pressable
    {
        [SerializeField]
        private bool _isOn;

        [SerializeField]
        private RefinedToggleGroup _group;

        private readonly ReactiveProperty<bool> _isOnState = new(false);

        public ReadOnlyReactiveProperty<bool> IsOnState => _isOnState;

        public bool IsOn
        {
            get => _isOn;
            set
            {
                if (_isOn == value)
                    return;

                if (_group == null)
                {
                    ApplyIsOn(value);
                    return;
                }

                if (value)
                {
                    _group.Select(this);
                }
                else if (_group.SelectedToggle == this)
                {
                    _group.ClearSelection();
                }
                else
                {
                    ApplyIsOn(false);
                }
            }
        }

        public RefinedToggleGroup Group
        {
            get => _group;
            set
            {
                if (_group == value)
                    return;

                if (_group != null)
                {
                    _group.Unregister(this);
                }

                _group = value;

                if (_group != null)
                {
                    _group.Register(this);
                }
            }
        }

        protected virtual void OnIsOnChanged(bool isOn)
        {
            _isOnState.Value = isOn;
        }

        internal void ApplyIsOn(bool isOn)
        {
            if (_isOn == isOn)
                return;

            _isOn = isOn;
            OnIsOnChanged(_isOn);
        }

        protected override void OnClicked(PointerEventData eventData)
        {
            base.OnClicked(eventData);

            if (_group == null)
            {
                IsOn = !_isOn;
                return;
            }

            if (_group.SelectedToggle == this)
            {
                _group.ClearSelection();
            }
            else
            {
                _group.Select(this);
            }
        }

        protected override void Awake()
        {
            base.Awake();
            _isOnState.Value = _isOn;

            if (_group != null)
            {
                _group.Register(this);
            }
        }

        protected override void OnDestroy()
        {
            if (_group != null)
            {
                _group.Unregister(this);
            }

            _isOnState.Dispose();
            base.OnDestroy();
        }
    }
}
