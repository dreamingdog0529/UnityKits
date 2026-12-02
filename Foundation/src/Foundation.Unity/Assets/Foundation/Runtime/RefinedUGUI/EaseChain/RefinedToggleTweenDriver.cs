#if REFINEDUGUI_SUPPORT_EASECHAIN
using EaseChain;
using UnityEngine;
using UnityEngine.UI;

namespace RefinedUGUI
{
    public class RefinedToggleTweenDriver : MonoBehaviour
    {
        public const float DefaultDuration = 0.15f;

        [SerializeField]
        private RefinedToggle _toggle;

        [SerializeField]
        private Graphic _targetGraphic;

        [SerializeField]
        private RectTransform _targetTransform;

        [SerializeField]
        private Color _offColor = Color.white;

        [SerializeField]
        private Color _onColor = Color.white;

        [SerializeField]
        private Vector2 _offAnchoredPosition;

        [SerializeField]
        private Vector2 _onAnchoredPosition;

        [SerializeField]
        private float _duration = DefaultDuration;

        [SerializeField]
        private Ease _ease = Ease.OutQuad;

        private TweenHandle _colorHandle;

        private TweenHandle _positionHandle;

        public RefinedToggle Toggle
        {
            get => _toggle;
            set => _toggle = value;
        }

        public Graphic TargetGraphic
        {
            get => _targetGraphic;
            set => _targetGraphic = value;
        }

        public RectTransform TargetTransform
        {
            get => _targetTransform;
            set => _targetTransform = value;
        }

        public Color OffColor
        {
            get => _offColor;
            set => _offColor = value;
        }

        public Color OnColor
        {
            get => _onColor;
            set => _onColor = value;
        }

        public Vector2 OffAnchoredPosition
        {
            get => _offAnchoredPosition;
            set => _offAnchoredPosition = value;
        }

        public Vector2 OnAnchoredPosition
        {
            get => _onAnchoredPosition;
            set => _onAnchoredPosition = value;
        }

        public float Duration
        {
            get => _duration;
            set => _duration = value;
        }

        public Ease Ease
        {
            get => _ease;
            set => _ease = value;
        }

        protected virtual void Awake()
        {
#pragma warning disable UNT0039 // [SerializeField] の割り当てが優先で、同一オブジェクトからの取得は代替手段のため RequireComponent は使わない
            if (_toggle == null)
                _toggle = GetComponent<RefinedToggle>();
            if (_targetGraphic == null)
                _targetGraphic = GetComponent<Graphic>();
            if (_targetTransform == null)
                _targetTransform = GetComponent<RectTransform>();
#pragma warning restore UNT0039
        }

        protected virtual void OnEnable()
        {
            if (_toggle == null)
                return;

            _toggle.IsOnChanged += OnIsOnChanged;
            CancelTweens();
            ApplyPose(_toggle.IsOn, animate: false);
        }

        protected virtual void OnDisable()
        {
            if (_toggle != null)
            {
                _toggle.IsOnChanged -= OnIsOnChanged;
            }

            CancelTweens();
        }

        protected virtual void OnDestroy()
        {
            CancelTweens();
        }

        private void OnIsOnChanged(bool isOn)
        {
            ApplyPose(isOn, animate: true);
        }

        private void ApplyPose(bool isOn, bool animate)
        {
            if (_targetGraphic != null)
            {
                var color = isOn ? _onColor : _offColor;

                if (animate && _duration > 0f)
                {
                    _colorHandle = VisualTween.StartColor(_targetGraphic, color, _duration, _ease);
                }
                else
                {
                    _colorHandle.Cancel();
                    _targetGraphic.color = color;
                }
            }

            if (_targetTransform != null)
            {
                var position = isOn ? _onAnchoredPosition : _offAnchoredPosition;

                if (animate && _duration > 0f)
                {
                    _positionHandle = VisualTween.StartAnchoredPosition(_targetTransform, position, _duration, _ease);
                }
                else
                {
                    _positionHandle.Cancel();
                    _targetTransform.anchoredPosition = position;
                }
            }
        }

        private void CancelTweens()
        {
            _colorHandle.Cancel();
            _positionHandle.Cancel();
        }
    }
}
#endif
