using UnityEngine;

namespace UnityKits.Movement
{
    // Animator のルートモーションをモーターへ渡すだけの橋渡し。
    // 差分はモーター側に溜まり、次の物理ステップで変位として消費される。
    public sealed class RootMotionDriver : MonoBehaviour
    {
        [SerializeField]
        private CharacterMotor _motor;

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

        // 回転差分からヨー成分だけを取り出す。回転全体の角を使うと、
        // ピッチやロールが混ざった動きで向きが大きくずれてしまうため、
        // エンジンのオイラー分解（ZXY）の Y 成分を使う。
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
    }
}
