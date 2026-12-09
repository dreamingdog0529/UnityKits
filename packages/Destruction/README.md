# UnityKits.Destruction

DOTS（`com.unity.entities` + `com.unity.physics` + `com.unity.burst`）をベースにした、事前破砕・クラスタ分離型のメッシュ破壊パッケージです。

対象 Unity バージョン: `6000.6`（`com.dreamingdog0529.destruction`）

## 動作要件

- Unity `6000.6`
- `com.unity.burst` `2.0.0`
- `com.unity.collections` `6.6.0`
- `com.unity.entities` `6.6.0`
- `com.unity.mathematics` `1.4.0`
- `com.unity.physics` `6.6.0`

## 導入方法

Unity Package Manager から `packages/Destruction/Unity/package.json` を追加するか、`manifest.json` へローカルパス／Git URL を指定して導入します。

```json
{
  "dependencies": {
    "com.dreamingdog0529.destruction": "file:../../packages/Destruction/Unity"
  }
}
```

## データ設計

- **`DestructibleGraphBlob`**: 破片ノード（`ChunkNode`: ローカル姿勢・`HalfExtents`・質量・ひずみ閾値・Anchor フラグ）と隣接エッジ（`ChunkEdge`: `ChunkA` / `ChunkB` / 結合強度）を不変 `BlobAsset` として保持します。`DestructibleGraphBuilder.Build` が OBB の軸投影 AABB 距離から近接エッジを構築します。
- **`DestructibleCluster`**: クラスタ親 Entity に付与される設定・状態コンポーネント（グラフ参照、初期／残存質量、衝突ダメージ係数、デブリ寿命・スリープ設定、静的／動的フラグ、ランタイム生成コライダー所有フラグ）。
- **`ClusterChunkElement` / `ActiveEdgeElement`**: 親クラスタの `DynamicBuffer` として各破片 Entity・個別コライダー参照・蓄積ひずみ・インパルス・状態（`Attached` / `PendingDetach` / `Detached`）および有効エッジフラグを管理します。
- **`ChunkTag`**: 各破片 Entity から親クラスタ Entity と自身のインデックスを逆引きします。
- **`DestructionFieldRequest`**: Sphere / Box 形状の破壊力場リクエスト。距離減衰付きでひずみとインパルスを加算し、処理後に自動破棄されます。
- **`DebrisLifetime`**: 分離済み破片（デブリ）の経過時間・低速継続時間を追跡し、静止時の挙動（`MakeStatic` または `Destroy`）および最大寿命による破棄を制御します。

## システムパイプライン

`AfterPhysicsSystemGroup` 配下の `DestructionSystemGroup` で以下の 5 システムが順次実行されます。

1. **`DestructionFieldSystem`**: `DestructionFieldRequest`（Sphere / Box）を評価し、範囲内の破片へ減衰付きひずみ・インパルスを蓄積してリクエスト Entity を破棄します。
2. **`CollisionDamageSystem`**: Unity Physics の衝突イベント（`CollisionResponsePolicy.CollideRaiseCollisionEvents`）からインパルスを算出し、最小閾値を超える衝突について該当破片へひずみを蓄積します。
3. **`ClusterEvaluationSystem`**: ひずみ閾値を超えた破片を分離対象とし、グラフ連結性を評価します。Anchor ありクラスタでは Anchor 非連結成分を、Anchor なしクラスタでは最大連結成分以外を `PendingDetach` へ遷移させます。
4. **`ChunkDetachmentSystem`**: `PendingDetach` 破片の `Parent` を外してワールド姿勢と親の並進・角速度由来速度を継承させ、個別剛体・`DebrisLifetime` を付与します。残存破片に対して親の `CompoundCollider` と質量をバッチ再構築し、全破片分離時は親の `PhysicsCollider` を削除します（旧ランタイム `CompoundCollider` は安全に遅延解放されます）。
5. **`DebrisCleanupSystem`**: 分離済みデブリの速度・経過時間を監視し、低速継続で `MakeStatic`（`PhysicsVelocity` / `PhysicsMass` 削除）または `Destroy`、`MaxLifetime` 超過で破棄します。

## 使用例

### オーサリング（Baker）

親 GameObject に `DestructibleAuthoring`、各破片の子 GameObject に `DestructibleChunkAuthoring` を付与すると、`DestructibleBaker` が `DestructibleGraphBlob` と初期 `CompoundCollider` を自動でベイクします。

### ランタイム生成と破壊力場の投入

```csharp
using Unity.Entities;
using Unity.Mathematics;
using UnityKits.Destruction;

// 3x3x3 の静的クラスタ（最下段を Anchor 固定）をランタイム生成
var settings = ClusterCreationSettings.Default;
settings.WorldPosition = new float3(0f, 1.5f, 0f);
settings.DebrisRestBehavior = DebrisRestBehavior.MakeStatic;

using var handle = DestructionFactory.CreateGridCluster(
    entityManager,
    dimensions: new int3(3, 3, 3),
    chunkSize: new float3(1f, 1f, 1f),
    settings: settings,
    anchorBottomLayer: true
);

// 球状の破壊力場リクエストを発行（次ステップで自動消費・破棄される）
var fieldEntity = entityManager.CreateEntity();
entityManager.AddComponentData(
    fieldEntity,
    DestructionFieldRequest.CreateSphere(
        center: new float3(0f, 1.5f, 0f),
        radius: 1.8f,
        strainAmount: 25f,
        impulseStrength: 8f,
        falloffExponent: 1f
    )
);
```

`RuntimeClusterHandle` はグラフ Blob と初期コライダー Blob を所有するため、クラスタ破棄時（World 破棄後）に `Dispose()` を呼び出して解放してください。

## テストの実行

```bash
tools/check-unity-tests.sh --filter "UnityKits.Destruction"
```
