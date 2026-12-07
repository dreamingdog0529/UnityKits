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

        private readonly OnScreenStickSettings _settings;
        private readonly OnScreenStickState _state;
        private readonly IVisualElementScheduledItem _enabledWatchItem;

        private int _activePointerId = PointerId.invalidPointerId;
        private bool _showOnlyWhenPressed;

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

            _enabledWatchItem = schedule.Execute(CheckEnabledState).Every(16);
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
            set => _settings.Mode = value;
        }

        [UxmlAttribute]
        public OnScreenStickAxis Axis
        {
            get => _settings.Axis;
            set => _settings.Axis = value;
        }

        [UxmlAttribute]
        public float MovementRange
        {
            get => _settings.MovementRange;
            set => _settings.MovementRange = value;
        }

        [UxmlAttribute]
        public float DeadZone
        {
            get => _settings.DeadZone;
            set => _settings.DeadZone = value;
        }

        [UxmlAttribute]
        public bool RemapDeadZone
        {
            get => _settings.RemapDeadZone;
            set => _settings.RemapDeadZone = value;
        }

        [UxmlAttribute]
        public float Sensitivity
        {
            get => _settings.Sensitivity;
            set => _settings.Sensitivity = value;
        }

        [UxmlAttribute]
        public float ResponseExponent
        {
            get => _settings.ResponseExponent;
            set => _settings.ResponseExponent = value;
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
            set => _settings.ClampOriginToBounds = value;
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
            if (!enabledInHierarchy || _activePointerId != PointerId.invalidPointerId)
            {
                return;
            }

            var prevValue = _state.OutputValue;
            var prevPressed = _state.IsPressed;

            _activePointerId = evt.pointerId;
            if (panel != null)
            {
                this.CapturePointer(evt.pointerId);
            }

            var bounds = GetLocalBounds();
            var fixedOrigin = GetFixedOrigin(bounds);
            var localPos = new Vector2(evt.localPosition.x, evt.localPosition.y);

            _state.Begin(localPos, bounds, fixedOrigin);
            _enabledWatchItem.Resume();
            UpdateVisuals();
            evt.StopPropagation();

            NotifyChanges(prevValue, prevPressed);
        }

        private void OnPointerMove(PointerMoveEvent evt)
        {
            if (_activePointerId == PointerId.invalidPointerId || evt.pointerId != _activePointerId)
            {
                return;
            }

            if (!enabledInHierarchy)
            {
                ResetInternal(releasePointer: true);
                return;
            }

            var prevValue = _state.OutputValue;
            var prevPressed = _state.IsPressed;

            var bounds = GetLocalBounds();
            var localPos = new Vector2(evt.localPosition.x, evt.localPosition.y);

            _state.Move(localPos, bounds);
            UpdateVisuals();
            evt.StopPropagation();

            NotifyChanges(prevValue, prevPressed);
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
            if (!_state.IsPressed)
            {
                _state.SetOrigin(GetFixedOrigin(GetLocalBounds()));
                UpdateVisuals();
            }
        }

        private void CheckEnabledState()
        {
            if (!_state.IsPressed && _activePointerId == PointerId.invalidPointerId)
            {
                _enabledWatchItem.Pause();
                return;
            }

            if (!enabledInHierarchy)
            {
                ResetInternal(releasePointer: true);
            }
        }

        private void ResetInternal(bool releasePointer)
        {
            var prevValue = _state.OutputValue;
            var prevPressed = _state.IsPressed;

            var pointerId = _activePointerId;
            _activePointerId = PointerId.invalidPointerId;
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

            _state.End(GetFixedOrigin(GetLocalBounds()));
            UpdateVisuals();

            NotifyChanges(prevValue, prevPressed);
        }

        private void NotifyChanges(Vector2 prevValue, bool prevPressed)
        {
            var currentValue = _state.OutputValue;
            var currentPressed = _state.IsPressed;

            if (currentPressed != prevPressed)
            {
                PressedChanged?.Invoke(currentPressed);
            }

            if (currentValue != prevValue)
            {
                ValueChanged?.Invoke(currentValue);
            }
        }

        private void UpdateVisuals()
        {
            var fixedOrigin = GetFixedOrigin(GetLocalBounds());
            var originDelta = _state.OriginLocal - fixedOrigin;
            var handleOffset = _state.HandleOffsetLocal;

            BackgroundElement.style.translate = new Translate(
                new Length(originDelta.x, LengthUnit.Pixel),
                new Length(originDelta.y, LengthUnit.Pixel)
            );
            HandleElement.style.translate = new Translate(
                new Length(handleOffset.x, LengthUnit.Pixel),
                new Length(handleOffset.y, LengthUnit.Pixel)
            );

            EnableInClassList(PressedUssClassName, _state.IsPressed);
            UpdateVisibilityClass();
        }

        private void UpdateVisibilityClass()
        {
            EnableInClassList(HiddenUssClassName, _showOnlyWhenPressed && !_state.IsPressed);
        }

        private Rect GetLocalBounds()
        {
            var rect = contentRect;
            if (float.IsNaN(rect.width) || float.IsNaN(rect.height))
            {
                return Rect.zero;
            }

            return rect;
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
