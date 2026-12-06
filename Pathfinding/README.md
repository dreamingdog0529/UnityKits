# UnityKits.Pathfinding

地面・壁面・空中の 3 移動種別を共通の疎ボクセルボリューム上で探索する、Burst / Jobs ベースの 3D 経路探索パッケージ。バージョンは `0.1.0`。

## 概要

16x16x16 チャンク分割と均一チャンク圧縮を備えた疎ボクセルボリュームを共通アセットとして保持し、`Ground`（地面歩行）・`Surface`（壁面および天井移動）・`Air`（3 次元自由空間移動）を単一データ構造上で探索する。短距離の直接 3D A*、中長距離の階層型探索（HPA*）、動的障害物へのチャンク単位局所更新、選択的経路無効化、非同期並列ジョブ実行、群衆向け Flow Field を提供する。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.pathfinding": "https://github.com/dreamingdog0529/UnityKits.git?path=/Pathfinding/Unity"
```

必須 UPM 依存は `com.unity.burst`・`com.unity.collections`・`com.unity.mathematics` のみ（ロガー型として `Microsoft.Extensions.Logging.Abstractions.dll` を参照する）。任意アダプタは対応パッケージが導入された環境で自動的に有効になる。

### アセンブリ構成

- `UnityKits.Pathfinding` — コアランタイムアセンブリ（`autoReferenced: false`）。名前空間は `UnityKits.Pathfinding`
- `UnityKits.Pathfinding.Editor` — シーンベイクウィンドウと Scene ビューギズモ可視化
- `UnityKits.Pathfinding.Movement` — `com.dreamingdog0529.movement` 導入時に有効になる任意アダプタ（`PathfindingDriver`）
- `UnityKits.Pathfinding.Entities` — `com.unity.entities` 導入時に有効になる任意アダプタ（Unmanaged コンポーネント・`BlobAsset`・`ISystem`）
- `UnityKits.Pathfinding.R3` — `com.cysharp.r3` 導入時に有効になる任意アダプタ
- `UnityKits.Pathfinding.VContainer` — `jp.hadashikick.vcontainer` 導入時に有効になる任意アダプタ
- `UnityKits.Pathfinding.Debug` — `com.dreamingdog0529.debug` 導入時に有効になる任意アダプタ

## コア API

名前空間は `UnityKits.Pathfinding`。公開型は 19 型。

### 主な型

- `PathfindingWorld` — 経路探索・動的障害物・局所更新・Flow Field 生成を担う本体（`IDisposable`）。`RequestPath` / `CancelRequest` / `TryGetResult` / `FindPathImmediate` / `AddObstacle` / `UpdateObstacle` / `RemoveObstacle` / `MarkRegionDirty` / `CreateFlowField` / `Tick` とイベント（`PathCompleted`, `PathInvalidated`, `VolumeUpdated`）、ロガー注入口 `Construct(ILogger<PathfindingWorld>)` を公開する
- `PathfindingHost` — シーン上で `NavigationVolumeAsset` と `PathfindingWorld` のライフサイクルおよび `Update` 駆動を担うコンポーネント
- `NavigationVolumeAsset` — 静的ボクセルを圧縮保持する共通アセット（`ScriptableObject`）
- `AgentProfile` / `AgentProfileAsset` — `LocomotionMode`（`Ground` / `Surface` / `Air`）・平滑化モード・体格・段差・傾斜・壁面法線変化上限などを保持する Unmanaged 値型とプリセットアセット
- `PathWaypoint` — ワールド座標（`Position`）・接触面法線（`SurfaceNormal`）・エリア ID（`AreaId`）を保持する値型
- `PathfindingObstacle` / `ObstacleDescriptor` / `ObstacleHandle` — 動的障害物の登録・追従・解除を行うコンポーネントと記述子
- `FlowField` — 同一目的地へ向かう多数エージェント向けの $O(1)$ 方向サンプリング場

### 基本の使い方

```csharp
var ground = AgentProfile.CreateGround();
var handle = world.RequestPath(startPos, goalPos, in ground);

// フレーム進行（バッチ並列実行・結果回収・局所更新）
world.Tick();

if (world.TryGetResult(handle, out var result) && result.Status == PathStatus.Complete)
{
    for (var i = 0; i < result.Count; i++)
    {
        var wp = result.Waypoints[i];
        // wp.Position と wp.SurfaceNormal を参照
    }
}
```

## 任意アダプタ

- **Movement** (`UnityKits.Pathfinding.Movement`): `PathfindingDriver` で `SetDestination` / `Stop` を呼び、`CharacterMotor.MoveWorld` を駆動する。経路無効化時は自動で再探索する
- **R3** (`UnityKits.Pathfinding.R3`): `world.ObservePathCompleted()` / `ObservePathInvalidated()` / `ObserveVolumeUpdated()` を提供する
- **VContainer** (`UnityKits.Pathfinding.VContainer`): `builder.RegisterPathfindingHost(...)` / `RegisterPathfindingWorld(...)` で `ILogger<PathfindingWorld>` を自動注入する
- **Debug** (`UnityKits.Pathfinding.Debug`): `world.BindDebug(hub)` でワールドバージョン・アクティブチャンク数・Dirty チャンク数等をライブ観測する
- **Entities** (`UnityKits.Pathfinding.Entities`): `NavigationVolumeAuthoring` / `NavigationVolumeBaker`（`BlobAssetReference<NavigationVolumeBlob>`）と Unmanaged コンポーネント群を提供する
