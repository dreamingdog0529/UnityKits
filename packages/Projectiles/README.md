# UnityKits.Projectiles

DOTS の `com.unity.entities`・`com.unity.physics`・`com.unity.burst` を前提に、銃弾・グレネード・追尾ミサイル・即着レーザー（ヒットスキャン）などの発射物全般を単一の高性能パイプラインで管理する Unity 専用パッケージ。

対象 Unity バージョン: `6000.6`（`com.dreamingdog0529.projectiles`）

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.projectiles": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Projectiles/Unity"
```

必須依存として `com.unity.burst`、`com.unity.collections`、`com.unity.entities`、`com.unity.mathematics`、`com.unity.physics`、`com.dreamingdog0529.core` を使用する。

## 主な機能

- **連続スイープ衝突判定（トンネリング防止）**: 発射物に `PhysicsCollider` / `PhysicsVelocity` を持たせず、`CollisionWorld.CastRay`（半径 0）または `CollisionWorld.SphereCastCustom`（半径 > 0）でフレーム間移動区間を連続スイープする。
- **統一運動モデル + 合成コンポーネント**: 直進・放物線・重力・ドラッグ・最大速度を扱う `ProjectileMotion` に、追尾・旋回角速度・発動遅延・ロスト挙動の `ProjectileHoming` や、起爆範囲 `OverlapSphereCustom` と遮蔽物チェックの `ProjectileDetonation` を合成できる。
- **反射・貫通・大きさの動的変更**: 1 ステップ内のサブステップループで、レイヤーマスク別応答と貫通履歴による二重ヒット防止を含む複数回の反射・貫通を解決する。判定半径の動的変更と `LocalTransform.Scale` 同期もゼロアロケーションで行う。
- **即着レーザー / ヒットスキャン**: `ProjectileBeamRequest` バッファ経由で Entity 生成なしに全射程の反射・貫通を解決し、`ProjectileHitEvent` と描画用 `ProjectileBeamSegment` を出力する。
- **ゼロアロケーションのカスタム積み荷（Payload）受け渡し**: 発射物 Entity に利用側独自の `struct : IComponentData` を直接付与でき、着弾・寿命切れ Entity は同ステップ内の `ProjectileEventConsumptionSystemGroup` 完了後（`ProjectileCleanupSystem`）まで生存するため、`ComponentLookup<T>` で安全に読み取れる。
- **`UnityKits.Core`（`com.dreamingdog0529.core`）統合**: `UnityKits.Time.TimeChannel` を `ProjectileTimeScale` へ同期する機能（`BindProjectilesTime`）は `UnityKits.Projectiles` 本体アセンブリに標準統合されている。
- **任意アダプタ**:
  - `UnityKits.Projectiles.Debug`: `UnityKits.Debug` の `SignalHost` へアクティブ発射物数・スナップショット・タイムスケール制御・全消去ボタンを登録（`BindProjectilesDebug`）。

## クイックスタート

```csharp
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using UnityKits.Projectiles;

// 利用側独自の積み荷
public struct WeaponDamagePayload : IComponentData
{
    public float BaseDamage;
}

// 発射
var desc = ProjectileDesc.Bullet(
    position: muzzlePos,
    velocity: muzzleForward * 80f,
    radius: 0.05f,
    maxLifetime: 3f,
    filter: CollisionFilter.Default
);
desc.Owner = shooterEntity;
desc.MaxPierces = 2;
desc.PierceLayerMask = enemyLayerMask;
desc.MaxBounces = 1;
desc.BounceLayerMask = wallLayerMask;

var bullet = ProjectileFactory.Create(ecb, in desc, visualPrefab);
ecb.AddComponent(bullet, new WeaponDamagePayload { BaseDamage = 25f });
```

命中イベントは `[UpdateInGroup(typeof(ProjectileEventConsumptionSystemGroup))]` の `ISystem` から `SystemAPI.GetSingletonBuffer<ProjectileHitEvent>(true)` を購読して処理する。

## テストの実行

```bash
tools/check-unity-tests.sh --filter "UnityKits.Projectiles"
Unity -batchmode -nographics -projectPath sandbox -runTests -testPlatform PlayMode -testFilter "UnityKits.Projectiles" -testResults projectiles-playmode.xml
```
