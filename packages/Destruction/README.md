# UnityKits.Destruction

DOTS の `com.unity.entities`・`com.unity.physics`・`com.unity.burst` をベースにした、事前破砕・クラスタ分離型のメッシュ破壊パッケージ。

対象 Unity バージョン: `6000.6`（`com.dreamingdog0529.destruction`）

## 動作要件

- Unity `6000.6`
- `com.unity.burst` `2.0.0`
- `com.unity.collections` `6.6.0`
- `com.unity.entities` `6.6.0`
- `com.unity.mathematics` `1.4.0`
- `com.unity.physics` `6.6.0`

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.destruction": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Destruction/Unity"
```

## データ設計

- **`DestructibleGraphBlob`**: 破片ノード `ChunkNode` のローカル姿勢・`HalfExtents`・質量・ひずみ閾値・Anchor フラグと、隣接エッジ `ChunkEdge` の `ChunkA`・`ChunkB`・結合強度を不変 `BlobAsset` として保持する。`DestructibleGraphBuilder.Build` が OBB の軸投影 AABB 距離から近接エッジを構築する。コライダー生成ヘルパとして `CreateChunkBoxCollider` と `CreateChunkConvexCollider` を提供し、未確保配列・頂点数 4 未満・非有限値を含む頂点がある場合は `default` を返却する。
- **`DestructibleCluster`**: クラスタ親 Entity に付与される設定・状態コンポーネントとして、グラフ参照、初期／残存質量、衝突ダメージ係数、最小衝突インパルス、デブリ寿命・スリープ設定・静止時挙動、ダーティフラグ、静的／動的フラグ、アンカー無視フラグ `IgnoreAnchors` を保持する。ランタイム再構築した `CompoundCollider` の所有権は内部の `ICleanupComponentData` で安全に管理・遅延解放される。
- **`ClusterChunkElement` / `ActiveEdgeElement`**: 親クラスタの `DynamicBuffer` として各破片 Entity・個別コライダー参照・蓄積ひずみ・インパルス・状態 `Attached` / `PendingDetach` / `Detached`・分離連結グループ ID `DetachmentGroupId` および有効エッジフラグを管理する。
- **`ChunkTag`**: 各破片 Entity から親クラスタ Entity と自身のインデックスを逆引きする。
- **`DestructionFieldRequest`**: Sphere / Box 形状の破壊力場リクエスト。距離減衰付きでひずみとインパルスを加算し、処理後に自動破棄される。
- **`DebrisLifetime`**: 分離済み破片および動的サブクラスタの経過時間・低速継続時間を追跡し、静止時の挙動 `MakeStatic` / `Destroy` および最大寿命による破棄を制御する。
- **`FracturedMeshAsset` / `FracturedChunkData` / `FractureMethodKind`**: エディタで事前分割・ベイクした破片メッシュ群のサブアセット `Mesh`・ローカル重心位置・`HalfExtents`・質量・ひずみ閾値・Anchor フラグ・凸包コライダー頂点・凸性フラグと、ソース正規化情報を保持する `ScriptableObject`。

## 事前メッシュ分割とベイク（Editor）

`UnityKits.Destruction.Editor` アセンブリで `Voronoi` / `PlaneSlicing` / `Radial` / `BrickGrid` / `Splinter` / `NoiseCutter` の 6 種の事前メッシュ分割とベイク・アセット管理のエディタ拡張を提供する。

- **専用ウィンドウ**: `Window > UnityKits > Destruction > Mesh Fracture Baker`（`MeshFractureBakerWindow`）から既存 `FracturedMeshAsset` の編集・再ベイク、または対象モデルと保存先パスを指定した新規作成・ベイクおよび破片一覧の確認を実行できる。
- **アセット作成と Inspector**: Project ウィンドウの `Create > UnityKits > Destruction > Fractured Mesh Asset` でアセットを作成し、Inspector（`FracturedMeshAssetEditor`）から手法別パラメータの調整、`Bake Fragments` 実行、結果サマリ確認ができる。
- **コードからのベイク**: `MeshFractureBaker.CreateAndBakeAsset(assetPath, options)` または `MeshFractureBaker.BakeAsset(asset)` でバッチ処理やエディタツールから直接ベイク・保存できる。

## システムパイプライン

`AfterPhysicsSystemGroup` 配下の `DestructionSystemGroup` で以下の 5 システムが順次実行される。

1. **`DestructionFieldSystem`**: `DestructionFieldRequest`（Sphere / Box）を `IJobEntity`（`ScheduleParallel`）で並列評価し、範囲内の破片へ減衰付きひずみ・インパルスを蓄積してリクエスト Entity を破棄する。
2. **`CollisionDamageSystem`**: Unity Physics の衝突イベント（`CollisionResponsePolicy.CollideRaiseCollisionEvents`）からインパルスを算出し、最小閾値以上の衝突について該当破片へひずみを蓄積する。
3. **`ClusterEvaluationSystem`**: `IJobEntity`（`ScheduleParallel`）で並列評価する。ひずみ閾値以上に達した破片のエッジ、または両端破片の最大蓄積ひずみがエッジ結合強度（`ConnectionStrength`）以上に達したエッジを切断して連結性を評価し、Anchor ありクラスタ（`IgnoreAnchors == 0`）では Anchor 非連結成分を、Anchor なし／`IgnoreAnchors != 0` クラスタでは最大連結成分以外を `PendingDetach` へ遷移させる。さらに `PendingDetach` 破片群を生存エッジで連結成分分解し、各グループへ `DetachmentGroupId`（`1, 2, ...`）を割り当てる。
4. **`ChunkDetachmentSystem`**: `PendingDetach` 破片を `DetachmentGroupId` ごとに分離する。
   - **グループサイズ 1**: `Parent` を外してワールド姿勢と親の並進・角速度由来速度を継承させ、単体剛体デブリ・`DebrisLifetime` を付与する。
   - **グループサイズ 2 以上（部分クラスタ分離・階層破壊）**: 親と同一姿勢の動的サブクラスタ Entity（`IsStaticCluster = 0`, `IgnoreAnchors = 1`）を生成し、グラフ参照を共有しつつ所属破片・生存エッジを移管する。新規 `CompoundCollider` と質量・合成速度（重心基準の並進・角速度と蓄積インパルスの慣性空間変換）および `DebrisLifetime` を付与するため、分離後のサブクラスタもさらに 2 次破壊できる。
   - 残存破片に対して親の `CompoundCollider` と質量をバッチ再構築し、全破片分離時は親の `PhysicsCollider` を削除する（`IgnoreAnchors != 0` のサブクラスタではクラスタ Entity 自体も破棄し、通常の親クラスタ Entity は残存する。旧ランタイム `CompoundCollider` は安全に遅延解放される）。
5. **`DebrisCleanupSystem`**: `IJobEntity`（`ScheduleParallel`）で分離済みデブリ・サブクラスタの速度と経過時間を監視し、低速継続で `MakeStatic`（`PhysicsVelocity` / `PhysicsMass` 削除）または `Destroy`、`MaxLifetime` 以上で破棄する。サブクラスタを破棄する際は、所属する生存子破片 Entity も同時に破棄して孤立破片を防止する。

## 使用例

### オーサリング（Baker）

親 GameObject に `DestructibleAuthoring`、各破片の子 GameObject に `DestructibleChunkAuthoring` を付与すると、`DestructibleBaker` が `DestructibleGraphBlob` と初期 `CompoundCollider` を自動でベイクする。`DestructibleAuthoring.ColliderShape` に `ChunkColliderShape.ConvexMesh` を指定すると、各破片の `MeshFilter.sharedMesh`（頂点数 4 以上）からローカルスケールを反映した `ConvexCollider` を生成し、生成不可時は `BoxCollider` へフォールバックする。

### ランタイム生成と破壊力場の投入

`RuntimeClusterHandle` が所有するグラフ Blob と共有コライダーは、`World` の後続ステップで `DestructionFieldSystem` や `ChunkDetachmentSystem` が参照し続けます。ローカル変数の `using` で初期化関数終了時に破棄せず、所有 World と借用 World（`World.DefaultGameObjectInjectionWorld` 等）を明確に区別して管理してください。

- **所有 World（`ownsWorld: true`）**: 呼び出し側が生成した `World` の終了時に `CompleteAllTrackedJobs()`、`World.Dispose()`、`RuntimeClusterHandle.Dispose()` の順で解放します。途中例外で `World.Dispose()` が未完了のまま失敗した場合は、参照中 Blob を早期解放せず所有を保持したまま `Dispose()` を再試行できるようにします。
- **借用 World（`ownsWorld: false` / 既定 World など）**: 呼び出し側は **`World.Dispose()` を呼ばないでください**。クラスタを即時撤去する場合は `handle.DestroyEntitiesAndDispose()` を呼ぶか、関連 Entity を破棄した後に `handle.Dispose()` を呼びます。参照中 Entity が残存した状態で `handle.Dispose()` を呼んだ場合でも Blob は早期解放されず単一の保留回収レジストリへ引き継がれ、Entity 破棄または World 破棄を確認できた時点で `DestructionFactory.ReclaimPendingBlobs()`（および Unity ライフサイクルフック）により安全に回収されます。

```csharp
using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using UnityKits.Destruction;

public sealed class DestructibleSceneOwner : IDisposable
{
    private readonly World _world;
    private readonly bool _ownsWorld;
    private readonly List<RuntimeClusterHandle> _handles = new List<RuntimeClusterHandle>();
    private bool _disposed;

    public DestructibleSceneOwner(World world, bool ownsWorld)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _ownsWorld = ownsWorld;
    }

    public void SpawnWallAndBlast()
    {
        var entityManager = _world.EntityManager;

        var settings = ClusterCreationSettings.Default;
        settings.WorldPosition = new float3(0f, 1.5f, 0f);
        settings.DebrisRestBehavior = DebrisRestBehavior.MakeStatic;

        var handle = DestructionFactory.CreateGridCluster(
            entityManager,
            dimensions: new int3(3, 3, 3),
            chunkSize: new float3(1f, 1f, 1f),
            settings: settings,
            anchorBottomLayer: true
        );
        _handles.Add(handle);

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
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (_ownsWorld && _world.IsCreated)
        {
            _world.EntityManager.CompleteAllTrackedJobs();
            _world.Dispose();
        }

        if (_ownsWorld && _world.IsCreated)
        {
            // Do not dispose cluster blobs until owned World teardown is confirmed.
            return;
        }

        List<Exception> errors = null;

        for (var i = _handles.Count - 1; i >= 0; i--)
        {
            var handle = _handles[i];
            if (handle == null || handle.IsDisposed)
            {
                _handles.RemoveAt(i);
                continue;
            }

            try
            {
                if (_ownsWorld)
                {
                    handle.Dispose();
                }
                else
                {
                    handle.DestroyEntitiesAndDispose();
                }

                if (handle.IsDisposed)
                {
                    _handles.RemoveAt(i);
                }
            }
            catch (Exception ex)
            {
                if (handle.IsDisposed)
                {
                    _handles.RemoveAt(i);
                }

                errors ??= new List<Exception>();
                errors.Add(ex);
            }
        }

        if (_handles.Count == 0 && (!_ownsWorld || !_world.IsCreated))
        {
            _disposed = true;
        }

        if (errors != null && errors.Count > 0)
        {
            throw errors.Count == 1
                ? errors[0]
                : new AggregateException("One or more cluster handles failed to dispose.", errors);
        }
    }
}
```

`DestructionFactory.CreateCluster` では `ChunkBuildInput.CustomCollider` に外部所有の `ConvexCollider` 等を指定できます。外部所有とみなされるため `RuntimeClusterHandle.Dispose()` では破棄されません。`DestructionFactory.CreateGridCluster` は同一形状の `BoxCollider` 1 つを全破片で共有し、`RuntimeClusterHandle` が共有 `BoxCollider` と初期 `CompoundCollider` の計 2 個およびグラフ Blob を所有します。所有 World の解放は `CompleteAllTrackedJobs` と `World.Dispose()` の後に、借用 World（既定 World 等）の解放は `World.Dispose()` を呼ばず `DestroyEntitiesAndDispose()` または Entity 破棄後の `Dispose()` / `DestructionFactory.ReclaimPendingBlobs()` で行ってください。

## テストの実行

EditMode テスト（`UnityKits.Destruction.Tests.EditMode`）と PlayMode テスト（`UnityKits.Destruction.Tests.PlayMode`、パフォーマンステストを含む）を実行できる。

```bash
# EditMode テスト
tools/check-unity-tests.sh --assembly UnityKits.Destruction.Tests.EditMode

# PlayMode テスト（Unity Editor 実行ファイルは環境に合わせて指定）
~/Unity/Hub/Editor/6000.6.11f1/Editor/Unity -batchmode -nographics -projectPath sandbox -runTests -testPlatform PlayMode -assemblyNames "UnityKits.Destruction.Tests.PlayMode" -testResults /tmp/destruction-playmode.xml
```
