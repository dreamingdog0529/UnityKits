using UnityEngine;
using UnityEngine.InputSystem;
using UnityKits.Movement.Camera;

namespace UnityKits.Movement.Input
{
    // Input System のアクションを追尾カメラの角度と距離へつなぐ橋渡し。
    public sealed class FollowCameraInput : MonoBehaviour
    {
        [SerializeField]
        private FollowCamera _followCamera;

        [SerializeField]
        private InputActionReference _lookAction;

        [SerializeField]
        private InputActionReference _zoomAction;

        public float LookSpeed = 0.15f;
        public float ZoomSpeed = 1f;
        public bool InvertPitch = false;

        public FollowCamera FollowCamera
        {
            get => _followCamera;
            set => _followCamera = value;
        }

        public InputActionReference LookAction
        {
            get => _lookAction;
            set => _lookAction = value;
        }

        public InputActionReference ZoomAction
        {
            get => _zoomAction;
            set => _zoomAction = value;
        }

        private void OnEnable()
        {
            if (_lookAction != null)
            {
                _lookAction.action.Enable();
            }

            if (_zoomAction != null)
            {
                _zoomAction.action.Enable();
            }
        }

        private void OnDisable()
        {
            if (_lookAction != null)
            {
                _lookAction.action.Disable();
            }

            if (_zoomAction != null)
            {
                _zoomAction.action.Disable();
            }
        }

        private void Update()
        {
            if (_followCamera == null)
            {
                return;
            }

            if (_lookAction != null)
            {
                ApplyLook(_lookAction.action.ReadValue<Vector2>());
            }

            if (_zoomAction != null)
            {
                ApplyZoom(_zoomAction.action.ReadValue<Vector2>().y);
            }
        }

        internal void ApplyLook(Vector2 delta)
        {
            if (_followCamera == null)
            {
                return;
            }

            _followCamera.YawDegrees += delta.x * LookSpeed;
            var pitchDelta = (InvertPitch ? -delta.y : delta.y) * LookSpeed;
            _followCamera.PitchDegrees = FollowCameraMath.ClampPitch(
                _followCamera.PitchDegrees + pitchDelta
            );
        }

        internal void ApplyZoom(float value)
        {
            if (_followCamera == null)
            {
                return;
            }

            _followCamera.Distance = FollowCameraMath.ClampDistance(
                _followCamera.Distance - value * ZoomSpeed
            );
        }
    }
}
