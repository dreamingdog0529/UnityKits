#if REFINEDUGUI_SUPPORT_EASECHAIN
using EaseChain;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RefinedUGUI
{
    public class PressableTweenDriver : MonoBehaviour
    {
        public const float DefaultDuration = 0.1f;

        [SerializeField]
        private Pressable _pressable;

        [SerializeField]
        private Graphic _targetGraphic;

        [SerializeField]
        private RectTransform _targetTransform;

        [SerializeField]
        private PressableVisualStateSettings _normal = PressableVisualStateSettings.CreateDefault(Color.white);

        [SerializeField]
        private PressableVisualStateSettings _highlighted = PressableVisualStateSettings.CreateDefault(new Color(0.96f, 0.96f, 0.96f, 1f));

        [SerializeField]
        private PressableVisualStateSettings _pressed = PressableVisualStateSettings.CreateDefault(new Color(0.78f, 0.78f, 0.78f, 1f));

        [SerializeField]
        private PressableVisualStateSettings _disabled = PressableVisualStateSettings.CreateDefault(new Color(0.78f, 0.78f, 0.78f, 0.5f));

        private TweenHandle _colorHandle;

        private TweenHandle _scaleHandle;

        private TweenHandle _positionHandle;

        private Vector3 _baseScale = Vector3.one;

        private Vector2 _baseAnchoredPosition;

        private bool _hasBasePose;

        public Pressable Pressable
        {
            get => _pressable;
            set => _pressable = value;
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

        public PressableVisualStateSettings Normal
        {
            get => _normal;
            set => _normal = value;
        }

        public PressableVisualStateSettings Highlighted
        {
            get => _highlighted;
            set => _highlighted = value;
        }

        public PressableVisualStateSettings Pressed
        {
            get => _pressed;
            set => _pressed = value;
        }

        public PressableVisualStateSettings Disabled
        {
            get => _disabled;
            set => _disabled = value;
        }

        public PressableVisualStateKind CurrentState { get; private set; }

        protected virtual void Awake()
        {
#pragma warning disable UNT0039 // [SerializeField] の割り当てが優先で、同一オブジェクトからの取得は代替手段のため RequireComponent は使わない
            if (_pressable == null)
                _pressable = GetComponent<Pressable>();
            if (_targetGraphic == null)
                _targetGraphic = GetComponent<Graphic>();
            if (_targetTransform == null)
                _targetTransform = GetComponent<RectTransform>();
#pragma warning restore UNT0039
        }

        protected virtual void OnEnable()
        {
            if (_pressable == null)
                return;

            _pressable.Pressed += OnStateEvent;
            _pressable.Released += OnStateEvent;
            _pressable.Entered += OnStateEvent;
            _pressable.Exited += OnStateEvent;
            _pressable.FocusChanged += OnFocusChanged;
            _pressable.InteractableStateChanged += OnInteractableStateChanged;

            CaptureBasePose();
            CancelTweens();
            CurrentState = DeriveState();
            ApplySettings(GetSettings(CurrentState), animate: false);
        }

        protected virtual void OnDisable()
        {
            if (_pressable != null)
            {
                _pressable.Pressed -= OnStateEvent;
                _pressable.Released -= OnStateEvent;
                _pressable.Entered -= OnStateEvent;
                _pressable.Exited -= OnStateEvent;
                _pressable.FocusChanged -= OnFocusChanged;
                _pressable.InteractableStateChanged -= OnInteractableStateChanged;
            }

            CancelTweens();
        }

        protected virtual void OnDestroy()
        {
            CancelTweens();
        }

        private void OnStateEvent(PointerEventData eventData)
        {
            RefreshState();
        }

        private void OnFocusChanged(bool isFocused)
        {
            RefreshState();
        }

        private void OnInteractableStateChanged(bool isInteractable)
        {
            RefreshState();
        }

        private void RefreshState()
        {
            var next = DeriveState();
            if (next == CurrentState)
                return;

            CurrentState = next;
            ApplySettings(GetSettings(next), animate: true);
        }

        private PressableVisualStateKind DeriveState()
        {
            if (_pressable == null || !_pressable.IsInteractableInHierarchy)
                return PressableVisualStateKind.Disabled;
            if (_pressable.IsPressing)
                return PressableVisualStateKind.Pressed;
            if (_pressable.IsEntering || _pressable.IsFocused)
                return PressableVisualStateKind.Highlighted;
            return PressableVisualStateKind.Normal;
        }

        private PressableVisualStateSettings GetSettings(PressableVisualStateKind state)
        {
            return state switch
            {
                PressableVisualStateKind.Highlighted => _highlighted,
                PressableVisualStateKind.Pressed => _pressed,
                PressableVisualStateKind.Disabled => _disabled,
                _ => _normal,
            };
        }

        private void CaptureBasePose()
        {
            if (_targetTransform == null)
            {
                _hasBasePose = false;
                return;
            }

            _baseScale = _targetTransform.localScale;
            _baseAnchoredPosition = _targetTransform.anchoredPosition;
            _hasBasePose = true;
        }

        private void ApplySettings(PressableVisualStateSettings settings, bool animate)
        {
            if (_targetGraphic != null)
            {
                if (animate && settings.Duration > 0f)
                {
                    _colorHandle = VisualTween.StartColor(_targetGraphic, settings.Color, settings.Duration, settings.Ease);
                }
                else
                {
                    _colorHandle.Cancel();
                    _targetGraphic.color = settings.Color;
                }
            }

            if (_targetTransform != null && _hasBasePose)
            {
                var scale = _baseScale * settings.Scale;
                var position = _baseAnchoredPosition + settings.AnchoredPositionOffset;

                if (animate && settings.Duration > 0f)
                {
                    _scaleHandle = VisualTween.StartScale(_targetTransform, scale, settings.Duration, settings.Ease);
                    _positionHandle = VisualTween.StartAnchoredPosition(_targetTransform, position, settings.Duration, settings.Ease);
                }
                else
                {
                    _scaleHandle.Cancel();
                    _positionHandle.Cancel();
                    _targetTransform.localScale = scale;
                    _targetTransform.anchoredPosition = position;
                }
            }
        }

        private void CancelTweens()
        {
            _colorHandle.Cancel();
            _scaleHandle.Cancel();
            _positionHandle.Cancel();
        }
    }
}
#endif
