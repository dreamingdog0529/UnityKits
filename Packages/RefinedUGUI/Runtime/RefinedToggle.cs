using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI
{
    public class RefinedToggle : RefinedSelectable, IPointerClickHandler, ISubmitHandler
    {
        [SerializeField]
        private bool _isOn;

        [SerializeField]
        private RefinedToggleGroup? _group;

        private readonly ReactiveProperty<bool> _isOnState = new(false);

        public ReadOnlyReactiveProperty<bool> IsOn => _isOnState;

        public RefinedToggleGroup? Group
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

        public void SetIsOn(bool value)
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
            else if (_group.SelectedToggle.CurrentValue == this)
            {
                _group.ClearSelection();
            }
            else
            {
                ApplyIsOn(false);
            }
        }

        internal void ApplyIsOn(bool isOn)
        {
            if (_isOn == isOn)
                return;

            _isOn = isOn;
            _isOnState.Value = _isOn;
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

        void IPointerClickHandler.OnPointerClick(PointerEventData eventData)
        {
            if (eventData != null && eventData.button != PointerEventData.InputButton.Left)
                return;

            Activate();
        }

        void ISubmitHandler.OnSubmit(BaseEventData eventData)
        {
            Activate();
        }

        private void Activate()
        {
            if (!AcceptsInput)
                return;

            if (_group == null)
            {
                SetIsOn(!_isOn);
                return;
            }

            if (_group.SelectedToggle.CurrentValue == this)
            {
                _group.ClearSelection();
            }
            else
            {
                _group.Select(this);
            }
        }
    }
}
