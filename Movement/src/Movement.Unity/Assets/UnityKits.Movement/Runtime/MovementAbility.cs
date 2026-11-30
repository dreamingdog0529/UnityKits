using UnityEngine;

namespace UnityKits.Movement
{
    // 1ステップぶんの判断材料。フックの呼び出し地点ごとに、その時点の速度で組み直される。
    public readonly struct AbilityStep
    {
        public AbilityStep(
            float deltaTime,
            Vector2 input,
            Vector3 desiredDirection,
            Vector3 currentVelocity,
            Vector3 currentPosition,
            bool isGrounded,
            bool wasGrounded,
            GroundInfo ground,
            MotorSettings settings,
            bool velocityOverrideActive,
            bool locomotionOwnedVelocity)
        {
            DeltaTime = deltaTime;
            Input = input;
            DesiredDirection = desiredDirection;
            CurrentVelocity = currentVelocity;
            CurrentPosition = currentPosition;
            IsGrounded = isGrounded;
            WasGrounded = wasGrounded;
            Ground = ground;
            Settings = settings;
            VelocityOverrideActive = velocityOverrideActive;
            LocomotionOwnedVelocity = locomotionOwnedVelocity;
        }

        public float DeltaTime { get; }

        // Move で保持された生の入力。大きさは最大1。
        public Vector2 Input { get; }

        // 基準フレームで回した入力方向。大きさは最大1で、最高速度は掛かっていない。
        public Vector3 DesiredDirection { get; }

        // このフック地点での速度。ComputeVelocity では速度の差し替えが反映済み。
        public Vector3 CurrentVelocity { get; }

        public Vector3 CurrentPosition { get; }

        // このステップに入った時点での接地状態。
        public bool IsGrounded { get; }

        public bool WasGrounded { get; }

        public GroundInfo Ground { get; }

        public MotorSettings Settings { get; }

        // このステップで速度の差し替え（Launch / SetVelocity）が消費されたか。
        public bool VelocityOverrideActive { get; }

        // このステップの速度を通常移動のアビリティが担っているか。
        public bool LocomotionOwnedVelocity { get; }
    }

    // ComputeVelocity の結果。FromGroundStick は接地の張り付き由来の速度であることを示し、
    // 張り付きの鉛直成分は変位と速度の投影から外れる。
    public readonly struct AbilityVelocity
    {
        public AbilityVelocity(Vector3 value, bool fromGroundStick)
        {
            Value = value;
            FromGroundStick = fromGroundStick;
        }

        public Vector3 Value { get; }

        public bool FromGroundStick { get; }
    }

    // 移動の振る舞いをモーターへ付け外しするための基底。通常のクラスであり、
    // MonoBehaviour ではない。登録は CharacterMotor.AddAbility で行う。
    public abstract class MovementAbility
    {
        private bool _isEnabled = true;

        // 取り付けられているモーター。未登録の間は null。
        public CharacterMotor Motor { get; internal set; }

        // 速度の所有権を決める優先度。大きい方が勝ち、同点なら先に登録した方が勝つ。
        public virtual int Priority => 0;

        // 無効の間は所有権の決定・フック・操作の振り分けから外れる。
        // 例外は OnTeleported で、位置の飛びで無効になる予約を消すため、
        // 無効の間にも届く。登録自体は残り、OnAttach / OnDetach は呼ばれない。
        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (_isEnabled == value)
                {
                    return;
                }

                _isEnabled = value;
                if (Motor == null)
                {
                    return;
                }

                if (value)
                {
                    OnEnabled();
                }
                else
                {
                    OnDisabled();
                }
            }
        }

        public virtual void OnAttach()
        {
        }

        public virtual void OnDetach()
        {
        }

        protected virtual void OnEnabled()
        {
        }

        protected virtual void OnDisabled()
        {
        }

        // このステップの速度を自分が決めたいかどうか。
        public virtual bool WantsVelocityOwnership => false;

        public virtual AbilityVelocity ComputeVelocity(in AbilityStep step)
        {
            return new AbilityVelocity(step.CurrentVelocity, false);
        }

        public virtual void OnStepStart(in AbilityStep step)
        {
        }

        // 速度とは別枠の変位を足すための口。ルートモーションと同じ列に並ぶ。
        public virtual void AccumulateDisplacement(in AbilityStep step, ref Vector3 displacement)
        {
        }

        public virtual void OnGroundedChanged(bool grounded)
        {
        }

        // テレポートで位置が飛んだときに呼ばれる。位置の連続を前提にした
        // 予約などは、ここで捨てる。有効かどうかに関わらず届く知らせで、
        // 無効の間に残った予約が再有効化のときに発火しないようにするためのもの。
        public virtual void OnTeleported()
        {
        }

        // Launch や上向きの外力で、自分の意思とは別に地面から引き離された
        // ときに呼ばれる。有効なアビリティにだけ届く。
        public virtual void OnImpulseDeparture()
        {
        }

        public virtual void OnStepEnd(in AbilityStep step)
        {
        }
    }
}
