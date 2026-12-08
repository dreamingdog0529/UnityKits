# UnityKits.Projectiles

DOTS（`com.unity.entities` + `com.unity.physics` + `com.unity.burst`）を前提に、銃弾・グレネード・追尾ミサイル・即着レーザー（ヒットスキャン）などの発射物全般を単一の高性能パイプラインで管理する Unity 専用パッケージです。

対象 Unity バージョン: `6000.6`（`com.dreamingdog0529.projectiles`）

## 主な機能

- **連続スイープ衝突判定（トンネリング防止）**: 発射物に `PhysicsCollider` / `PhysicsVelocity` を持たせず、`CollisionWorld.CastRay`（半径 0）または `CollisionWorld.SphereCastCustom`（半径 > 0）でフレーム間移動区間を連続スイープします。
- **統一運動モデル + 合成コンポーネント**: `ProjectileMotion`（直進・放物線・重力・ドラッグ・最大速度）に、任意の `ProjectileHoming`（追尾・旋回角速度・発動遅延・ロスト挙動）や `ProjectileDetonation`（起爆範囲 `OverlapSphereCustom` + 遮蔽物チェック）を合成できます。
- **反射・貫通・大きさの動的変更**: 1 ステップ内のサブステップループで複数回の反射・貫通（レイヤーマスク別応答、貫通履歴による二重ヒット防止）を解決します。判定半径の動的変更と `LocalTransform.Scale` 同期もゼロアロケーションで行います。
- **即着レーザー / ヒットスキャン**: `ProjectileBeamRequest` バッファ経由で Entity 生成なしに全射程の反射・貫通を解決し、`ProjectileHitEvent` と描画用 `ProjectileBeamSegment` を出力します。
- **ゼロアロケーションのカスタム積み荷（Payload）受け渡し**: 発射物 Entity に利用側独自の `struct : IComponentData` を直接付与でき、着弾・寿命切れ Entity は同ステップ内の `ProjectileEventConsumptionSystemGroup` 完了後（`ProjectileCleanupSystem`）まで生存するため、`ComponentLookup<T>` で安全に読み取れます。
- **任意アダプタ**:
  - `UnityKits.Projectiles.Time`: `UnityKits.Time` の `TimeChannel` を `ProjectileTimeScale` へ同期（`BindProjectilesTime`）。
  - `UnityKits.Projectiles.Debug`: `UnityKits.Debug` の `DebugHub` へアクティブ発射物数・スナップショット・タイムスケール制御・全消去ボタンを登録（`BindProjectilesDebug`）。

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

命中イベントは `[UpdateInGroup(typeof(ProjectileEventConsumptionSystemGroup))]` の `ISystem` から `SystemAPI.GetSingletonBuffer<ProjectileHitEvent>(true)` を購読して処理します。

## テストの実行

```bash
Unity -batchmode -nographics -projectPath UnityKits.Unity -runTests -testPlatform EditMode -testFilter "UnityKits.Projectiles" -testResults projectiles-editmode.xml
Unity -batchmode -nographics -projectPath UnityKits.Unity -runTests -testPlatform PlayMode -testFilter "UnityKits.Projectiles" -testResults projectiles-playmode.xml
```
