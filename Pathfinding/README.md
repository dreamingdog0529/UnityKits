# UnityKits.Pathfinding

地面・壁面・空中の 3 移動種別を共通の疎ボクセルボリューム上で探索し、領域通行コスト/回避と大規模キャラクター向け局所衝突回避（ORCA）を提供する Pure C# コア＋DOTS（Burst / Jobs）ベースの 3D 経路探索パッケージ。バージョンは `0.3.0`。

## 概要

- **v2 + Fluent 標準形**: Pure C# コア（`UnityKits.Pathfinding`, `noEngineReferences: true`, 外部依存ゼロ）に数学値型・圧縮ボクセルフォーマット・契約インターフェース・C# イベント・`ValueTask<PathQueryResult>`・Fluent API を集約し、DOTS/Burst/Jobs エンジンと Unity アセット／コンポーネントを `UnityKits.Pathfinding.Unity` に分離。
- **共通ナビゲーションアセット**: 16x16x16 チャンク分割と均一チャンク圧縮を備えた疎ボクセルボリュームを `NavigationVolumeAsset` / `NavigationVolumeSnapshot` として保持し、`Ground`（地面歩行）・`Surface`（壁面および天井移動）・`Air`（3 次元自由空間移動）を単一アセット上で探索する。
- **高速探索とリアルタイム更新**: 短距離の直接 3D A*、中長距離の階層型探索（HPA*）、32 エリア通行コスト/回避（静的ベイク＆動的 `PathfindingAreaVolume`、Area-Only 高速局所更新、コスト保護平滑化）、Dijkstra ベース Flow Field、ソート済み 3D 空間ハッシュ＋ORCA による大規模局所衝突回避（`ILocalAvoidanceSimulation`）を提供する。
- **将来の拡張に強い継ぎ目**: `IPathfindingWorld`・`ILocalAvoidanceSimulation`・`IFlowField`・`IAreaCostModifier` を Pure C# コアの契約として独立させており、衝突回避ソルバや領域回避ロジックの差し替え・拡張でも既存呼び出し側が壊れない。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.pathfinding": "https://github.com/dreamingdog0529/UnityKits.git?path=/Pathfinding/Unity"
```

必須 UPM 依存は `com.unity.burst`・`com.unity.collections`・`com.unity.mathematics` のみ。任意アダプタは対応パッケージが導入された環境で `versionDefines` により自動的に有効になる。

### アセンブリ構成

- `UnityKits.Pathfinding` (`Unity/Runtime/`) — 外部依存ゼロの Pure C# コア（`autoReferenced: true`, `noEngineReferences: true`）
- `UnityKits.Pathfinding.Unity` (`Unity/Runtime/Unity/`) — DOTS / Burst / Jobs 実装と Unity アセット・コンポーネント（`autoReferenced: true`）
- `UnityKits.Pathfinding.Editor` (`Unity/Editor/`) — シーンベイクウィンドウと Scene ビューギズモ可視化
- `UnityKits.Pathfinding.R3` (`Unity/Runtime/R3/`) — `com.cysharp.r3` 導入時に有効になる任意アダプタ（`UNITYKITS_PATHFINDING_R3`）
- `UnityKits.Pathfinding.VContainer` (`Unity/Runtime/VContainer/`) — `jp.hadashikick.vcontainer` 導入時に有効になる任意アダプタ（`UNITYKITS_PATHFINDING_VCONTAINER`）
- `UnityKits.Pathfinding.Debug` (`Unity/Runtime/Debug/`) — `com.dreamingdog0529.debug` 導入時に有効になる任意アダプタ（`UNITYKITS_PATHFINDING_DEBUG`）
- `UnityKits.Pathfinding.Entities` (`Unity/Runtime/Entities/`) — `com.unity.entities` 導入時に有効になる任意アダプタ（`UNITYKITS_PATHFINDING_ENTITIES`）
- `UnityKits.Pathfinding.Movement` (`Unity/Runtime/Movement/`) — `com.dreamingdog0529.movement` 導入時に有効になる任意アダプタ（`UNITYKITS_PATHFINDING_MOVEMENT`）
- `UnityKits.Pathfinding.Movement.Entities` (`Unity/Runtime/MovementEntities/`) — DOTS 版 `UnityKits.Movement.Core` (`0.8.0+`) 向け任意アダプタ

## 使い方（Fluent API）

```csharp
// 1. ワールド構築（Fluent Builder）
using var world = PathfindingWorld
    .FromAsset(volumeAsset)
    .ConfigureSettings(s => s
        .WithMaxQueriesPerFrame(32)
        .WithHpaStar(true, chunkDistanceThreshold: 2)
        .WithAvoidance(a => a.WithCellSize(2.0f).WithInitialCapacity(512)))
    .Build();

// 2. プロファイル構築（地面・壁面・空中共通）
var profile = AgentProfile
    .Ground(radius: 0.4f, height: 1.8f)
    .WithAreaCost(areaId: 3, costMultiplier: 25f)
    .WithAreaAllowed(areaId: 4, allowed: false);

// 3. ValueTask による非同期経路探索（UniTask 非依存）
var result = await world
    .Query(start, goal)
    .WithProfile(profile)
    .FindAsync(cancellationToken);

// 4. R3 任意アダプタ（未購読コスト 0）
world.ObservePathCompleted().Subscribe(e => { ... }).AddTo(disposables);
world.ObserveWorldVersion(replayCurrent: true).Subscribe(v => { ... }).AddTo(disposables);

// 5. VContainer 任意アダプタ
builder.RegisterPathfinding(volumeAsset)
    .ConfigureSettings(s => s.WithMaxQueriesPerFrame(16));

// 6. Debug 任意アダプタ
world.BindDebug(debugHub).AddTo(disposables);
```
