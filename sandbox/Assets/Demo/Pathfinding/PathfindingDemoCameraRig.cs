using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Sandbox.PathfindingDemo
{
    public sealed class PathfindingDemoCameraRig
    {
        private const float WheelNormalizationThreshold = 10f;
        private const float WheelTickDivisor = 120f;
        private const float MinWheelDelta = 0.001f;

        private bool _isPrimaryActive;
        private bool _startedOnGui;
        private bool _hasDragged;
        private bool _suppressTap;
        private Vector2 _primaryStartPos;
        private Vector2 _primaryLastPos;
        private float _primaryPressTime;

        private bool _isMultiTouchActive;
        private bool _multiTouchStartedOnGui;
        private Vector2 _lastTwoFingerCenter;
        private float _lastTwoFingerDistance;

        private bool _isSecondaryPanActive;
        private Vector2 _lastSecondaryPos;

        private bool _poseDirty = true;

        public Vector3 Target { get; private set; }
        public float YawDegrees { get; private set; }
        public float PitchDegrees { get; private set; }
        public float Distance { get; private set; }

        public PathfindingDemoCameraRig()
        {
            ResetView();
        }

        public void ResetView()
        {
            Target = PathfindingDemoConstants.CameraDefaultTarget;
            YawDegrees = PathfindingDemoConstants.CameraDefaultYawDegrees;
            PitchDegrees = PathfindingDemoConstants.CameraDefaultPitchDegrees;
            Distance = PathfindingDemoConstants.CameraDefaultDistance;
            _poseDirty = true;
        }

        public void SetPose(Vector3 target, float yawDegrees, float pitchDegrees, float distance)
        {
            Target = ClampTarget(target);
            YawDegrees = yawDegrees;
            PitchDegrees = Mathf.Clamp(
                pitchDegrees,
                PathfindingDemoConstants.CameraMinPitchDegrees,
                PathfindingDemoConstants.CameraMaxPitchDegrees
            );
            Distance = Mathf.Clamp(
                distance,
                PathfindingDemoConstants.CameraMinDistance,
                PathfindingDemoConstants.CameraMaxDistance
            );
            _poseDirty = true;
        }

        public void ApplyToCamera(Camera cam)
        {
            if (cam == null)
            {
                return;
            }

            var rotation = Quaternion.Euler(PitchDegrees, YawDegrees, 0f);
            var position = Target + rotation * new Vector3(0f, 0f, -Distance);
            cam.transform.SetPositionAndRotation(position, rotation);
            cam.nearClipPlane = PathfindingDemoConstants.CameraNearClipPlane;
            cam.farClipPlane = PathfindingDemoConstants.CameraFarClipPlane;
            _poseDirty = false;
        }

        public void Orbit(Vector2 pixelDelta)
        {
            YawDegrees += pixelDelta.x * PathfindingDemoConstants.CameraOrbitSensitivityDegPerPixel;
            PitchDegrees = Mathf.Clamp(
                PitchDegrees - pixelDelta.y * PathfindingDemoConstants.CameraOrbitSensitivityDegPerPixel,
                PathfindingDemoConstants.CameraMinPitchDegrees,
                PathfindingDemoConstants.CameraMaxPitchDegrees
            );
            _poseDirty = true;
        }

        public void Pan(Vector2 pixelDelta)
        {
            var yawRotation = Quaternion.Euler(0f, YawDegrees, 0f);
            var horizontalRight = yawRotation * Vector3.right;
            var horizontalForward = yawRotation * Vector3.forward;
            var panScale = Distance * PathfindingDemoConstants.CameraPanSpeedFactor;
            var nextTarget =
                Target - horizontalRight * (pixelDelta.x * panScale) - horizontalForward * (pixelDelta.y * panScale);
            Target = ClampTarget(nextTarget);
            _poseDirty = true;
        }

        public void Zoom(float deltaDistance)
        {
            Distance = Mathf.Clamp(
                Distance + deltaDistance,
                PathfindingDemoConstants.CameraMinDistance,
                PathfindingDemoConstants.CameraMaxDistance
            );
            _poseDirty = true;
        }

        public static float ComputeTapThresholdPixels(float dpi)
        {
            var effectiveDpi = dpi > 0f ? dpi : PathfindingDemoConstants.DefaultScreenDpi;
            return Mathf.Clamp(
                PathfindingDemoConstants.TapMaxMoveInches * effectiveDpi,
                PathfindingDemoConstants.TapMinMovePixels,
                PathfindingDemoConstants.TapMaxMovePixels
            );
        }

        public void BeginPrimaryPointer(Vector2 screenPos, float timeSeconds, bool startedOnGui)
        {
            _isPrimaryActive = true;
            _startedOnGui = startedOnGui;
            _hasDragged = false;
            _suppressTap = false;
            _primaryStartPos = screenPos;
            _primaryLastPos = screenPos;
            _primaryPressTime = timeSeconds;
        }

        public void MovePrimaryPointer(Vector2 screenPos, float dpi)
        {
            if (!_isPrimaryActive || _startedOnGui || _suppressTap)
            {
                _primaryLastPos = screenPos;
                return;
            }

            if (!_hasDragged)
            {
                var threshold = ComputeTapThresholdPixels(dpi);
                if (Vector2.Distance(screenPos, _primaryStartPos) > threshold)
                {
                    _hasDragged = true;
                    Orbit(screenPos - _primaryLastPos);
                }
            }
            else
            {
                var delta = screenPos - _primaryLastPos;
                if (delta.sqrMagnitude > 0f)
                {
                    Orbit(delta);
                }
            }

            _primaryLastPos = screenPos;
        }

        public bool EndPrimaryPointer(
            Vector2 screenPos,
            float timeSeconds,
            bool endedOnGui,
            out Vector2 tapScreenPos,
            float dpi = 0f
        )
        {
            tapScreenPos = default;
            if (!_isPrimaryActive)
            {
                return false;
            }

            var effectiveDpi = dpi > 0f ? dpi : Screen.dpi;
            var threshold = ComputeTapThresholdPixels(effectiveDpi);
            if (
                !_startedOnGui
                && !_suppressTap
                && !_hasDragged
                && Vector2.Distance(screenPos, _primaryStartPos) > threshold
            )
            {
                _hasDragged = true;
                Orbit(screenPos - _primaryLastPos);
            }

            _isPrimaryActive = false;

            var duration = timeSeconds - _primaryPressTime;
            if (
                !_startedOnGui
                && !_hasDragged
                && !_suppressTap
                && !endedOnGui
                && duration <= PathfindingDemoConstants.TapMaxDurationSeconds
            )
            {
                tapScreenPos = screenPos;
                return true;
            }

            return false;
        }

        public void NotifyMultiTouchPan(Vector2 pixelDelta)
        {
            _suppressTap = true;
            Pan(pixelDelta);
        }

        public void NotifyPinchZoom(float pinchDeltaPixels)
        {
            _suppressTap = true;
            Zoom(-pinchDeltaPixels * PathfindingDemoConstants.CameraPinchZoomSensitivity);
        }

        public void NotifyWheelZoom(float wheelDelta)
        {
            _suppressTap = true;
            Zoom(-wheelDelta * PathfindingDemoConstants.CameraWheelZoomSpeed);
        }

        public void NotifySecondaryPan(Vector2 pixelDelta)
        {
            _suppressTap = true;
            Pan(pixelDelta);
        }

        public bool UpdateFromInputSystem(
            Camera cam,
            Func<Vector2, bool> isPointInsideGui,
            float timeSeconds,
            out Vector2 tappedScreenPos
        )
        {
            tappedScreenPos = default;
            var dpi = Screen.dpi;

            var tapped = TryHandleTouchInput(
                isPointInsideGui,
                timeSeconds,
                dpi,
                out var touchHandled,
                out tappedScreenPos
            );
            if (!tapped && !touchHandled)
            {
                tapped = TryHandleMouseInput(isPointInsideGui, timeSeconds, dpi, out tappedScreenPos);
            }

            if (_poseDirty)
            {
                ApplyToCamera(cam);
            }

            return tapped;
        }

        private bool TryHandleTouchInput(
            Func<Vector2, bool> isPointInsideGui,
            float timeSeconds,
            float dpi,
            out bool handled,
            out Vector2 tappedScreenPos
        )
        {
            handled = false;
            tappedScreenPos = default;

            var touchscreen = Touchscreen.current;
            if (touchscreen == null)
            {
                return false;
            }

            var touches = touchscreen.touches;
            var pressedCount = 0;
            var firstPressedIndex = -1;
            var secondPressedIndex = -1;
            var releasedIndex = -1;
            var sameFrameTapIndex = -1;

            for (var i = 0; i < touches.Count; i++)
            {
                var touch = touches[i];
                if (touch.press.isPressed)
                {
                    if (pressedCount == 0)
                    {
                        firstPressedIndex = i;
                    }
                    else if (pressedCount == 1)
                    {
                        secondPressedIndex = i;
                    }

                    pressedCount++;
                }
                else if (touch.press.wasReleasedThisFrame)
                {
                    if (sameFrameTapIndex < 0 && touch.press.wasPressedThisFrame)
                    {
                        sameFrameTapIndex = i;
                    }
                    else if (releasedIndex < 0)
                    {
                        releasedIndex = i;
                    }
                }
            }

            if (pressedCount >= 2)
            {
                handled = true;
                var p0 = touches[firstPressedIndex].position.ReadValue();
                var p1 = touches[secondPressedIndex].position.ReadValue();
                var center = (p0 + p1) * 0.5f;
                var distance = Vector2.Distance(p0, p1);

                if (!_isMultiTouchActive)
                {
                    _isMultiTouchActive = true;
                    _suppressTap = true;
                    _multiTouchStartedOnGui = IsInsideGui(isPointInsideGui, p0) || IsInsideGui(isPointInsideGui, p1);
                    _lastTwoFingerCenter = center;
                    _lastTwoFingerDistance = distance;
                }
                else if (!_multiTouchStartedOnGui)
                {
                    var panDelta = center - _lastTwoFingerCenter;
                    if (panDelta.sqrMagnitude > 0f)
                    {
                        NotifyMultiTouchPan(panDelta);
                    }

                    var pinchDelta = distance - _lastTwoFingerDistance;
                    if (Mathf.Abs(pinchDelta) > 0f)
                    {
                        NotifyPinchZoom(pinchDelta);
                    }

                    _lastTwoFingerCenter = center;
                    _lastTwoFingerDistance = distance;
                }

                return false;
            }

            if (pressedCount == 1)
            {
                handled = true;
                if (_isMultiTouchActive)
                {
                    _suppressTap = true;
                    return false;
                }

                var touch = touches[firstPressedIndex];
                var pos = touch.position.ReadValue();
                if (touch.press.wasPressedThisFrame || !_isPrimaryActive)
                {
                    BeginPrimaryPointer(pos, timeSeconds, IsInsideGui(isPointInsideGui, pos));
                }
                else
                {
                    MovePrimaryPointer(pos, dpi);
                }

                return false;
            }

            if (_isMultiTouchActive)
            {
                handled = true;
                _isMultiTouchActive = false;
                _multiTouchStartedOnGui = false;
                _isPrimaryActive = false;
                return false;
            }

            if (sameFrameTapIndex >= 0)
            {
                handled = true;
                var tapPos = touches[sameFrameTapIndex].position.ReadValue();
                var insideGui = IsInsideGui(isPointInsideGui, tapPos);
                BeginPrimaryPointer(tapPos, timeSeconds, insideGui);
                return EndPrimaryPointer(tapPos, timeSeconds, insideGui, out tappedScreenPos, dpi);
            }

            if (releasedIndex >= 0 && _isPrimaryActive)
            {
                handled = true;
                var releasePos = touches[releasedIndex].position.ReadValue();
                return EndPrimaryPointer(
                    releasePos,
                    timeSeconds,
                    IsInsideGui(isPointInsideGui, releasePos),
                    out tappedScreenPos,
                    dpi
                );
            }

            return false;
        }

        private bool TryHandleMouseInput(
            Func<Vector2, bool> isPointInsideGui,
            float timeSeconds,
            float dpi,
            out Vector2 tappedScreenPos
        )
        {
            tappedScreenPos = default;

            var mouse = Mouse.current;
            if (mouse == null)
            {
                return false;
            }

            var mousePos = mouse.position.ReadValue();

            var scrollY = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scrollY) > MinWheelDelta && !IsInsideGui(isPointInsideGui, mousePos))
            {
                var normalizedWheel =
                    Mathf.Abs(scrollY) > WheelNormalizationThreshold ? scrollY / WheelTickDivisor : scrollY;
                NotifyWheelZoom(normalizedWheel);
            }

            var secondaryPressed = mouse.rightButton.isPressed || mouse.middleButton.isPressed;
            if (secondaryPressed)
            {
                if (!_isSecondaryPanActive)
                {
                    _isSecondaryPanActive = !IsInsideGui(isPointInsideGui, mousePos);
                    _lastSecondaryPos = mousePos;
                    if (_isSecondaryPanActive)
                    {
                        _suppressTap = true;
                    }
                }
                else
                {
                    var panDelta = mousePos - _lastSecondaryPos;
                    if (panDelta.sqrMagnitude > 0f)
                    {
                        NotifySecondaryPan(panDelta);
                    }

                    _lastSecondaryPos = mousePos;
                }
            }
            else
            {
                _isSecondaryPanActive = false;
            }

            if (mouse.leftButton.wasPressedThisFrame)
            {
                BeginPrimaryPointer(mousePos, timeSeconds, IsInsideGui(isPointInsideGui, mousePos));
            }

            if (mouse.leftButton.wasReleasedThisFrame && _isPrimaryActive)
            {
                return EndPrimaryPointer(
                    mousePos,
                    timeSeconds,
                    IsInsideGui(isPointInsideGui, mousePos),
                    out tappedScreenPos,
                    dpi
                );
            }

            if (mouse.leftButton.isPressed && _isPrimaryActive)
            {
                MovePrimaryPointer(mousePos, dpi);
            }

            return false;
        }

        private static bool IsInsideGui(Func<Vector2, bool> isPointInsideGui, Vector2 screenPos)
        {
            return isPointInsideGui != null && isPointInsideGui(screenPos);
        }

        private static Vector3 ClampTarget(Vector3 target)
        {
            return new Vector3(
                Mathf.Clamp(
                    target.x,
                    PathfindingDemoConstants.CameraTargetMinX,
                    PathfindingDemoConstants.CameraTargetMaxX
                ),
                target.y,
                Mathf.Clamp(
                    target.z,
                    PathfindingDemoConstants.CameraTargetMinZ,
                    PathfindingDemoConstants.CameraTargetMaxZ
                )
            );
        }
    }
}
