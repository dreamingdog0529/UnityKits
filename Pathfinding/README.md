# UnityKits.Pathfinding

地面・壁面・空中の 3 移動種別を共通の疎ボクセルボリューム上で探索し、領域通行コスト/回避と大規模キャラクター向け局所衝突回避（ORCA）を提供する Burst / Jobs ベースの 3D 経路探索パッケージ。バージョンは `0.2.0`。

## 概要

16x16x16 チャンク分割と均一チャンク圧縮を備えた疎ボクセルボリュームを共通アセットとして保持し、`Ground`（地面歩行）・`Surface`（壁面および天井移動）・`Air`（3 次元自由空間移動）を単一データ構造上で探索する。短距離の直接 3D A*、中長距離の階層型探索（HPA*）、32 エリア通行コスト/回避（静的ベイク＆動的 `PathfindingAreaVolume`、Area-Only 高速局所更新、コスト保護平滑化）、ソート済み 3D 空間ハッシュ＋ORCA による大規模局所衝突回避（10,000 体規模・定常 GC 0 bytes）、Dijkstra ベース Flow Field を提供する。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.pathfinding": "https://github.com/dreamingdog0529/UnityKits.git?path=/Pathfinding/Unity"
```

必須 UPM 依存は `com.unity.burst`・`com.unity.collections`・`com.unity.mathematics` のみ（ロガー型として `Microsoft.Extensions.Logging.Abstractions.dll` を参照する）。任意アダプタは対応パッケージが導入された環境で自動的に有効になる。

### アセンブリ構成

- `UnityKits.Pathfinding` — コアランタイムアセンブリ（`autoReferenced: false`）。名前空間は `UnityKits.Pathfinding`
- `UnityKits.Pathfinding.Editor` — シーンベイクウィンドウと Scene ビューギズモ可視化
- `UnityKits.Pathfinding.Movement` — `com.dreamingdog0529.movement` 導入時に有効になる任意アダプタ（`PathfindingDriver`: 衝突回避統合・`FixedUpdate` 駆動・`CharacterMotor` 接続）
- `UnityKits.Pathfinding.Movement.Entities` — `com.dreamingdog0529.movement` `0.8.0+`（DOTS 版 `UnityKits.Movement.Core`）・`com.unity.entities`・`com.unity.physics` 導入時に有効になる任意アダプタ（`BeforePhysicsSystemGroup` で経路追従→ORCA 衝突回避→`MotorInput` 書き込みを Burst 並列・0 GC 接続）
- `UnityKits.Pathfinding.Entities` — `com.unity.entities` 導入時に有効になる任意アダプタ（Unmanaged コンポーネント・`BlobAsset`・`ISystem`）
- `UnityKits.Pathfinding.R3` — `com.cysharp.r3` 導入時に有効になる任意アダプタ
- `UnityKits.Pathfinding.VContainer` — `jp.hadashikick.vcontainer` 導入時に有効になる任意アダプタ
- `UnityKits.Pathfinding.Debug` — `com.dreamingdog0529.debug` 導入時に有効になる任意アダプタ

## コア API

名前空間は `UnityKits.Pathfinding`。公開型は 32 型。

### 主な型

- `PathfindingWorld` — 経路探索・動的障害物・動的領域ボリューム・局所更新・局所衝突回避（`Avoidance`）・Flow Field 生成を担う本体（`IDisposable`）
- `PathfindingHost` — シーン上で `NavigationVolumeAsset` と `PathfindingWorld` のライフサイクル、`Update`（探索・局所更新）および `FixedUpdate`（衝突回避）駆動を担うコンポーネント
- `NavigationVolumeAsset` — 静的ボクセル（`AreaId` 含む）を圧縮保持する共通アセット（`ScriptableObject`）
- `AgentProfile` / `AgentProfileAsset` / `AreaCostTable` / `NavigationAreaTableAsset` — `LocomotionMode`（`Ground` / `Surface` / `Air`）・32 エリア通行許可マスク＆コスト倍率（`0.05x .. 655.35x`）・体格・段差・傾斜などを保持する Unmanaged 値型とプリセットアセット
- `PathfindingAreaVolume` / `AreaVolumeDescriptor` / `AreaVolumeHandle` — 静的ベイクおよび動的ランタイムの領域コスト/回避ボリューム（`Priority` による重なり解決・Area-Only 高速更新）
- `LocalAvoidanceSimulation` / `AvoidanceAgentDescriptor` / `AvoidanceAgentHandle` / `AvoidanceSettings` — ソート済み 3D 空間ハッシュ＋ORCA（Ground 2D / Surface 接平面 / Air 3D）・静的境界制約・3 ティア距離 LOD を提供する衝突回避シミュレーション
- `PathWaypoint` — ワールド座標（`Position`）・接触面法線（`SurfaceNormal`）・エリア ID（`AreaId`）を保持する値型
- `PathfindingObstacle` / `ObstacleDescriptor` / `ObstacleHandle` — 動的障害物の登録・追従・解除を行うコンポーネントと記述子
- `FlowField` — 同一目的地へ向かう多数エージェント向けの Dijkstra ベース $O(1)$ 方向サンプリング場

## 任意アダプタ

- **Movement** (`UnityKits.Pathfinding.Movement`): `PathfindingDriver` で経路追従＋`PathfindingWorld.Avoidance` 衝突回避を行い、`CharacterMotor.MoveWorld` を `FixedUpdate` で駆動する
- **Movement Entities** (`UnityKits.Pathfinding.Movement.Entities`): DOTS 版 `UnityKits.Movement.Core` (`0.8.0+`) 向けに、`BeforePhysicsSystemGroup` 配下で `PathFollowPreferredVelocitySystem` → `PathLocalAvoidanceDotsSystem` → `ApplyAvoidanceToMotorInputSystem`（`MotorInput.DesiredDirection` 書き込み）を Burst 並列実行する
- **R3** (`UnityKits.Pathfinding.R3`): `world.ObservePathCompleted()` / `ObservePathInvalidated()` / `ObserveVolumeUpdated()` を提供する
- **VContainer** (`UnityKits.Pathfinding.VContainer`): `builder.RegisterPathfindingHost(...)` / `RegisterPathfindingWorld(...)` で `ILogger<PathfindingWorld>` を自動注入する
- **Debug** (`UnityKits.Pathfinding.Debug`): `world.BindDebug(hub)` でワールドバージョン・チャンク数・衝突回避エージェント数等をライブ観測する
- **Entities** (`UnityKits.Pathfinding.Entities`): `NavigationVolumeAuthoring` / `NavigationVolumeBaker`（`BlobAssetReference<NavigationVolumeBlob>`）と Unmanaged コンポーネント群を提供する
