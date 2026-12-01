using UnityEngine;

namespace UnityKits.Movement
{
    // モーター中核が物理へ触れる唯一の窓口。問い合わせの基本操作と、
    // モーター自身の物理的な存在（プレゼンス）の管理だけを持つ。
    // 移動の計算（探査の候補選びやスライド）は中核側に残り、
    // バックエンドは問い合わせの忠実度だけが違う。
    internal interface IMovementBackend
    {
        // どれも「自分自身と無効化中の相手は除く」フィルタ済みの結果だけを返す。
        // 戻り値は buffer へ書いた件数（buffer 長で頭打ち）。
        int CastCapsule(
            Vector3 top,
            Vector3 bottom,
            float radius,
            Vector3 direction,
            float distance,
            MotorSettings settings,
            MotorHit[] hits
        );
        int CastSphere(
            Vector3 center,
            float radius,
            Vector3 direction,
            float distance,
            MotorSettings settings,
            MotorHit[] hits
        );
        int CastRay(
            Vector3 origin,
            Vector3 direction,
            float distance,
            MotorSettings settings,
            MotorHit[] hits
        );
        int OverlapCapsule(
            Vector3 top,
            Vector3 bottom,
            float radius,
            MotorSettings settings,
            IMotorSurface[] surfaces
        );

        // モーター自身の物理的な存在。PhysX では自前の CapsuleCollider がそれであり、何もしない。
        void AttachPresence(Vector3 position, float radius, float capsuleHeight);
        void UpdatePresence(Vector3 position, float capsuleHeight);
        void DetachPresence();
    }

    // バックエンド中立なヒット。面の素性は Surface 経由でだけ触る。
    internal readonly struct MotorHit
    {
        public MotorHit(Vector3 point, Vector3 normal, float distance, IMotorSurface surface)
        {
            Point = point;
            Normal = normal;
            Distance = distance;
            Surface = surface;
        }

        public Vector3 Point { get; }
        public Vector3 Normal { get; }
        public float Distance { get; }
        public IMotorSurface Surface { get; }
    }

    // 問い合わせで触れた面の扱い。対応する Unity 側の素性と、
    // 台・押し・荷重に必要な剛体操作をまとめる。
    internal interface IMotorSurface
    {
        Collider Collider { get; } // 対応する Unity コライダー。無ければ null。
        CharacterMotor OtherMotor { get; } // 同じ GameObject のモーター。無ければ null。
        float GetSlopeLimitDegrees(MotorSettings settings); // SlopeLimitOverride 解決済み。
        IPlatformBody Platform { get; } // 台として追える剛体。無ければ null。
        bool HasDynamicBody { get; }
        float BodyMass { get; }
        Vector3 GetPointVelocity(Vector3 point);
        void ApplyImpulseAtPoint(Vector3 impulse, Vector3 point);
        void ApplyForce(Vector3 force); // 荷重用。継続力として1ステップぶん扱う。
    }

    // 台として追跡できる剛体の姿勢だけを見る窓口。
    internal interface IPlatformBody
    {
        Vector3 Position { get; }
        Quaternion Rotation { get; }
    }
}
