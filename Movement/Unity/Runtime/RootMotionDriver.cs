using UnityEngine;
using UnityKits.Movement.Inspector;

namespace UnityKits.Movement
{
    public sealed class RootMotionDriver : MonoBehaviour
    {
        [InspectorGroup("参照")]
        [SerializeField]
        private CharacterMotor _motor;

        [InspectorGroup("参照")]
        [SerializeField]
        private Animator _animator;

        public CharacterMotor Motor
        {
            get => _motor;
            set => _motor = value;
        }

        public Animator Animator
        {
            get => _animator;
            set => _animator = value;
        }

        private void OnAnimatorMove()
        {
            if (_animator == null)
            {
                return;
            }

            ForwardDelta(_animator.deltaPosition, ExtractYawDegrees(_animator.deltaRotation));
        }

        // 回転差分からはヨー成分だけを取り出す。回転全体の角を使うと、ピッチやロールが混ざった動きで向きが大きくずれてしまうため
        internal static float ExtractYawDegrees(Quaternion deltaRotation)
        {
            return Mathf.DeltaAngle(0f, deltaRotation.eulerAngles.y);
        }

        internal void ForwardDelta(Vector3 deltaPosition, float deltaYawDegrees)
        {
            if (_motor == null || _animator == null)
            {
                return;
            }

            _motor.ApplyRootMotion(deltaPosition, deltaYawDegrees);
        }

        [InspectorGroup("操作", Foldable = false)]
        [InspectorButton("同一オブジェクトから自動取得", Mode = InspectorButtonMode.EditModeOnly)]
        private void AutoBindComponents()
        {
            var host = gameObject;
            if (host == null)
            {
                return;
            }

#pragma warning disable UNT0039 // Motor と Animator は別オブジェクト参照も許容するため RequireComponent は付けない
            if (_motor == null)
            {
                _motor = host.GetComponent<CharacterMotor>();
            }

            if (_animator == null)
            {
                _animator = host.GetComponent<Animator>();
            }
#pragma warning restore UNT0039
        }
    }
}
