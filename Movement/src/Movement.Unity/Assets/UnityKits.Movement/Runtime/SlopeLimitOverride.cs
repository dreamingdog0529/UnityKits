using UnityEngine;

namespace UnityKits.Movement
{
    // 面ごとに坂の制限を上書きするためのマーカー。
    // このコンポーネントが付いたコライダーでは、設定値ではなくこちらの値で歩行可否を判定する。
    public sealed class SlopeLimitOverride : MonoBehaviour
    {
        public float SlopeLimitDegrees = 50f;
    }
}
