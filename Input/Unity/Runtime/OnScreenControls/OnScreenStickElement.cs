using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Input.OnScreenControls
{
    [UxmlElement]
    public sealed partial class OnScreenStickElement : VisualElement
    {
        public const string UssClassName = "uk-onscreen-stick";
        public const string BackgroundUssClassName = "uk-onscreen-stick__background";
        public const string HandleUssClassName = "uk-onscreen-stick__handle";
        public const string PressedUssClassName = "uk-onscreen-stick--pressed";
        public const string HiddenUssClassName = "uk-onscreen-stick--hidden";

        private const long EnabledWatchIntervalMs = 16;

        private readonly OnScreenStickSettings _settings;
        private readonly OnScreenStickState _state;
        private readonly IVisualElementScheduledItem _enabledWatchItem;

        private int _activePointerId = PointerId.invalidPointerId;
        private bool _showOnlyWhenPressed;
        private Vector2 _lastPointerLocal;
        private Vector2 _lastNotifiedValue;
        private bool _lastNotifiedPressed;
        private bool _hasVisualCache;
        private Vector2 _cachedOriginDelta;
        private Vector2 _cachedHandleOffset;
        private bool _cachedIsPressed;
        private bool _cachedIsHidden;

        public OnScreenStickElement()
        {
            _settings = new OnScreenStickSettings();
            _state = new OnScreenStickState(_settings);

            AddToClassList(UssClassName);
            pickingMode = PickingMode.Position;

            BackgroundElement = new VisualElement
            {
                name = "uk-onscreen-stick-background",
                pickingMode = PickingMode.Ignore,
            };
            BackgroundElement.AddToClassList(BackgroundUssClassName);

            HandleElement = new VisualElement { name = "uk-onscreen-stick-handle", pickingMode = PickingMode.Ignore };
            HandleElement.AddToClassList(HandleUssClassName);

            BackgroundElement.Add(HandleElement);
            Add(BackgroundElement);

            _enabledWatchItem = schedule.Execute(CheckEnabledState).Every(EnabledWatchIntervalMs);
            _enabledWatchItem.Pause();

            RegisterCallback<PointerDownEvent>(OnPointerDown);
            RegisterCallback<PointerMoveEvent>(OnPointerMove);
            RegisterCallback<PointerUpEvent>(OnPointerUp);
            RegisterCallback<PointerCancelEvent>(OnPointerCancel);
            RegisterCallback<PointerCaptureOutEvent>(OnPointerCaptureOut);
            RegisterCallback<DetachFromPanelEvent>(OnDetachFromPanel);
            RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);

            UpdateVisuals();
        }

        public Vector2 Value => _state.OutputValue;

        public bool IsPressed => _state.IsPressed;

        [UxmlAttribute]
        public OnScreenStickMode Mode
        {
            get => _settings.Mode;
            set
            {
                if (_settings.Mode == value)
                {
                    return;
                }

                _settings.Mode = value;
                OnSettingsChanged();
            }
        }

        [UxmlAttribute]
        public OnScreenStickAxis Axis
        {
            get => _settings.Axis;
            set
            {
                if (_settings.Axis == value)
                {
                    return;
                }

                _settings.Axis = value;
                OnSettingsChanged();
            }
        }

        [UxmlAttribute]
        public float MovementRange
        {
            get => _settings.MovementRange;
            set
            {
                var previous = _settings.MovementRange;
                _settings.MovementRange = value;
                if (_settings.MovementRange != previous)
                {
                    OnSettingsChanged();
                }
            }
        }

        [UxmlAttribute]
        public float DeadZone
        {
            get => _settings.DeadZone;
            set
            {
                var previous = _settings.DeadZone;
                _settings.DeadZone = value;
                if (_settings.DeadZone != previous)
                {
                    OnSettingsChanged();
                }
            }
        }

        [UxmlAttribute]
        public bool RemapDeadZone
        {
            get => _settings.RemapDeadZone;
            set
            {
                if (_settings.RemapDeadZone == value)
                {
                    return;
                }

                _settings.RemapDeadZone = value;
                OnSettingsChanged();
            }
        }

        [UxmlAttribute]
        public float Sensitivity
        {
            get => _settings.Sensitivity;
            set
            {
                var previous = _settings.Sensitivity;
                _settings.Sensitivity = value;
                if (_settings.Sensitivity != previous)
                {
                    OnSettingsChanged();
                }
            }
        }

        [UxmlAttribute]
        public float ResponseExponent
        {
            get => _settings.ResponseExponent;
            set
            {
                var previous = _settings.ResponseExponent;
                _settings.ResponseExponent = value;
                if (_settings.ResponseExponent != previous)
                {
                    OnSettingsChanged();
                }
            }
        }

        [UxmlAttribute]
        public bool ShowOnlyWhenPressed
        {
            get => _showOnlyWhenPressed;
            set
            {
                if (_showOnlyWhenPressed == value)
                {
                    return;
                }

                _showOnlyWhenPressed = value;
                UpdateVisibilityClass();
            }
        }

        [UxmlAttribute]
        public bool ClampOriginToBounds
        {
            get => _settings.ClampOriginToBounds;
            set
            {
                if (_settings.ClampOriginToBounds == value)
                {
                    return;
                }

                _settings.ClampOriginToBounds = value;
                OnSettingsChanged();
            }
        }

        public event Action<Vector2>? ValueChanged;

        public event Action<bool>? PressedChanged;

        public VisualElement BackgroundElement { get; }

        public VisualElement HandleElement { get; }

        public new void SetEnabled(bool value)
        {
            base.SetEnabled(value);
            if (!enabledInHierarchy)
            {
                ResetStick();
            }
        }

        public void ResetStick()
        {
            ResetInternal(releasePointer: true);
        }

        private void OnPointerDown(PointerDownEvent evt)
        {
            if (!IsInteractable() || _activePointerId != PointerId.invalidPointerId)
            {
                return;
            }

            _activePointerId = evt.pointerId;
            if (panel != null)
            {
                this.CapturePointer(evt.pointerId);
            }

            var bounds = GetLocalBounds();
            var fixedOrigin = GetFixedOrigin(bounds);
            var localPos = new Vector2(evt.localPosition.x, evt.localPosition.y);
            _lastPointerLocal = localPos;

            _state.Begin(localPos, bounds, fixedOrigin);
            _enabledWatchItem.Resume();
            UpdateVisuals(bounds);
            evt.StopPropagation();

            NotifyChanges();
        }

        private void OnPointerMove(PointerMoveEvent evt)
        {
            if (_activePointerId == PointerId.invalidPointerId || evt.pointerId != _activePointerId)
            {
                return;
            }

            if (!IsInteractable())
            {
                ResetInternal(releasePointer: true);
                return;
            }

            var bounds = GetLocalBounds();
            var localPos = new Vector2(evt.localPosition.x, evt.localPosition.y);
            _lastPointerLocal = localPos;

            _state.Move(localPos, bounds);
            UpdateVisuals(bounds);
            evt.StopPropagation();

            NotifyChanges();
        }

        private void OnPointerUp(PointerUpEvent evt)
        {
            if (_activePointerId == PointerId.invalidPointerId || evt.pointerId != _activePointerId)
            {
                return;
            }

            ResetInternal(releasePointer: true);
            evt.StopPropagation();
        }

        private void OnPointerCancel(PointerCancelEvent evt)
        {
            if (_activePointerId == PointerId.invalidPointerId || evt.pointerId != _activePointerId)
            {
                return;
            }

            ResetInternal(releasePointer: true);
        }

        private void OnPointerCaptureOut(PointerCaptureOutEvent evt)
        {
            if (_activePointerId == PointerId.invalidPointerId || evt.pointerId != _activePointerId)
            {
                return;
            }

            ResetInternal(releasePointer: false);
        }

        private void OnDetachFromPanel(DetachFromPanelEvent evt)
        {
            if (_activePointerId != PointerId.invalidPointerId || _state.IsPressed)
            {
                ResetInternal(releasePointer: false);
            }
        }

        private void OnGeometryChanged(GeometryChangedEvent evt)
        {
            var bounds = GetLocalBounds();
            if (!_state.IsPressed)
            {
                _state.SetOrigin(GetFixedOrigin(bounds));
                UpdateVisuals(bounds);
                return;
            }

            RefreshPressedState(bounds);
        }

        private void CheckEnabledState()
        {
            if (!_state.IsPressed && _activePointerId == PointerId.invalidPointerId)
            {
                _enabledWatchItem.Pause();
                return;
            }

            if (!IsInteractable())
            {
                ResetInternal(releasePointer: true);
            }
        }

        private bool IsInteractable()
        {
            return enabledInHierarchy && visible && resolvedStyle.display != DisplayStyle.None && panel != null;
        }

        private void OnSettingsChanged()
        {
            var bounds = GetLocalBounds();
            if (_state.IsPressed)
            {
                RefreshPressedState(bounds);
                return;
            }

            UpdateVisuals(bounds);
        }

        private void RefreshPressedState(Rect bounds)
        {
            if (_settings.Mode == OnScreenStickMode.Fixed)
            {
                _state.SetOrigin(GetFixedOrigin(bounds));
            }
            else if (_settings.ClampOriginToBounds && bounds.width > 0f && bounds.height > 0f)
            {
                var origin = _state.OriginLocal;
                _state.SetOrigin(
                    new Vector2(
                        Mathf.Clamp(origin.x, bounds.xMin, bounds.xMax),
                        Mathf.Clamp(origin.y, bounds.yMin, bounds.yMax)
                    )
                );
            }

            _state.Move(_lastPointerLocal, bounds);
            UpdateVisuals(bounds);
            NotifyChanges();
        }

        private void ResetInternal(bool releasePointer)
        {
            var pointerId = _activePointerId;
            _activePointerId = PointerId.invalidPointerId;
            _lastPointerLocal = Vector2.zero;
            _enabledWatchItem.Pause();

            if (
                releasePointer
                && pointerId != PointerId.invalidPointerId
                && panel != null
                && this.HasPointerCapture(pointerId)
            )
            {
                this.ReleasePointer(pointerId);
            }

            var bounds = GetLocalBounds();
            _state.End(GetFixedOrigin(bounds));
            UpdateVisuals(bounds);

            NotifyChanges();
        }

        private void NotifyChanges()
        {
            try
            {
                var currentPressed = _state.IsPressed;
                if (currentPressed != _lastNotifiedPressed)
                {
                    _lastNotifiedPressed = currentPressed;
                    PressedChanged?.Invoke(currentPressed);
                }
            }
            finally
            {
                var currentValue = _state.OutputValue;
                if (currentValue != _lastNotifiedValue)
                {
                    _lastNotifiedValue = currentValue;
                    ValueChanged?.Invoke(currentValue);
                }
            }
        }

        private void UpdateVisuals()
        {
            UpdateVisuals(GetLocalBounds());
        }

        private void UpdateVisuals(Rect bounds)
        {
            var fixedOrigin = GetFixedOrigin(bounds);
            var originDelta = _state.OriginLocal - fixedOrigin;
            var handleOffset = _state.HandleOffsetLocal;
            var isPressed = _state.IsPressed;
            var isHidden = _showOnlyWhenPressed && !isPressed;

            if (!_hasVisualCache || _cachedOriginDelta != originDelta)
            {
                _cachedOriginDelta = originDelta;
                BackgroundElement.style.translate = new Translate(
                    new Length(originDelta.x, LengthUnit.Pixel),
                    new Length(originDelta.y, LengthUnit.Pixel)
                );
            }

            if (!_hasVisualCache || _cachedHandleOffset != handleOffset)
            {
                _cachedHandleOffset = handleOffset;
                HandleElement.style.translate = new Translate(
                    new Length(handleOffset.x, LengthUnit.Pixel),
                    new Length(handleOffset.y, LengthUnit.Pixel)
                );
            }

            if (!_hasVisualCache || _cachedIsPressed != isPressed)
            {
                _cachedIsPressed = isPressed;
                EnableInClassList(PressedUssClassName, isPressed);
            }

            if (!_hasVisualCache || _cachedIsHidden != isHidden)
            {
                _cachedIsHidden = isHidden;
                EnableInClassList(HiddenUssClassName, isHidden);
            }

            _hasVisualCache = true;
        }

        private void UpdateVisibilityClass()
        {
            var isHidden = _showOnlyWhenPressed && !_state.IsPressed;
            if (!_hasVisualCache || _cachedIsHidden != isHidden)
            {
                _cachedIsHidden = isHidden;
                EnableInClassList(HiddenUssClassName, isHidden);
            }
        }

        private Rect GetLocalBounds()
        {
            var rect = contentRect;
            if (!IsFinite(rect.x) || !IsFinite(rect.y) || !IsFinite(rect.width) || !IsFinite(rect.height))
            {
                return Rect.zero;
            }

            return rect;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static Vector2 GetFixedOrigin(Rect bounds)
        {
            if (bounds.width <= 0f || bounds.height <= 0f)
            {
                return Vector2.zero;
            }

            return bounds.center;
        }
    }
}
