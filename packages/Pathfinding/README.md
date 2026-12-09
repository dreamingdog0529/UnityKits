# UnityKits.Pathfinding

地面（`Ground`）・サーフェス（`Surface`: 壁面・天井）・飛行（`Air`: 3D 自由空間）の 3 移動種別を共通の疎ボクセルボリューム上で扱う、Unity 6000.6 / DOTS（Entities・Burst・Jobs・Collections・Mathematics）最適化済みの 3D 経路探索パッケージ。バージョンは `0.4.0`。

## 概要

- **アルゴリズム別構成と単一コアアセンブリ**: 共通基盤（`UnityKits.Pathfinding`）の上に、個別経路探索向けの **`UnityKits.Pathfinding.AStar`** と大規模群衆向けの **`UnityKits.Pathfinding.FlowField`** を並列に配置。過剰なアセンブリ分割を排し、Unity 公式パッケージ（`com.unity.burst`・`com.unity.collections`・`com.unity.entities`・`com.unity.mathematics`）を標準前提として最適化した単一コアアセンブリ `UnityKits.Pathfinding` へ統合。
- **Flow Field パスファインディング (`UnityKits.Pathfinding.FlowField`)**:
  - **3 段階 Burst + Jobs パイプライン**: Cost Field（`IJobParallelFor`、傾斜コスト算出・動的障害物・エリアコスト対応）→ Integration Field（円形バケットキューによるゼロアロケーション Dial's Algorithm、複数目標シード対応）→ Flow Field（`IJobParallelFor`、双線形／三線形補間＋サーフェス接平面射影）。
  - **キャッシング戦略**: 地形（Cost）・目標（Integration）・方向（Flow）のダーティ状態を独立管理し、変更のない段階を自動スキップ。
  - **大規模群衆最適化 (`FlowFieldCrowdSimulation`)**: SoA（Structure of Arrays）レイアウト、ワーカースレッドでの Burst `SortJob`、3×3 / 3×3×3 空間ハッシングによる $O(N)$ 分離ステアリング、目標周囲のスタンドオフ／包囲ステアリングを搭載。
  - **Entities 6.6 連携 (`FlowFieldCrowdSystem`)**: 非推奨のマネージドコンポーネントを使わないアンマネージド `FlowFieldWorldRef` + `FlowFieldAgent` + `FlowFieldVelocity` + `FlowFieldGoal` により、ECS ワールドとそのまま連携。
- **A\* / HPA\* パスファインディング (`UnityKits.Pathfinding.AStar`)**:
  - 短距離の直接 3D A\*、中長距離の階層型探索（HPA\*）、32 エリア通行コスト／回避、Area-Only 高速局所更新、ソート済み 3D 空間ハッシュ＋ORCA 局所衝突回避（`LocalAvoidanceSimulation`）を提供。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.pathfinding": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Pathfinding/Unity"
```

必須 UPM 依存は `com.unity.burst`・`com.unity.collections`・`com.unity.entities`・`com.unity.mathematics`。任意アダプタは対応パッケージ導入時に `versionDefines` で自動有効化される。

### アセンブリ構成

- `UnityKits.Pathfinding` (`Unity/Runtime/`) — 共通基盤 + `AStar` + `FlowField` + Entities 連携を統合したコアアセンブリ
- `UnityKits.Pathfinding.Editor` (`Unity/Editor/`) — シーンベイクウィンドウと Scene ビューギズモ可視化
- `UnityKits.Pathfinding.R3` (`Unity/Runtime/R3/`) — `com.cysharp.r3` 向け任意アダプタ
- `UnityKits.Pathfinding.VContainer` (`Unity/Runtime/VContainer/`) — `jp.hadashikick.vcontainer` 向け任意アダプタ
- `UnityKits.Pathfinding.Debug` (`Unity/Runtime/Debug/`) — `com.dreamingdog0529.debug` 向け任意アダプタ
- `UnityKits.Pathfinding.Movement` (`Unity/Runtime/Movement/`) — `com.dreamingdog0529.movement` 向け任意アダプタ
- `UnityKits.Pathfinding.Movement.Entities` (`Unity/Runtime/MovementEntities/`) — DOTS 版 `UnityKits.Movement` 向け任意アダプタ

## 使い方

### Flow Field（大規模群衆・地面／サーフェス／飛行）

```csharp
using Unity.Mathematics;
using UnityKits.Pathfinding;
using UnityKits.Pathfinding.FlowField;

// 1. 共通 NavigationVolumeAsset から移動種別ごとの FlowFieldWorld を構築
var surfaceProfile = AgentProfile.Surface(radius: 0.3f, maxSurfaceAngleDeltaDegrees: 100f);
var settings = FlowFieldSettings.Default
    .WithSeparation(cellSize: 2.0f, radius: 0.9f, weight: 1.8f)
    .WithInitialAgentCapacity(2048);

using var field = new FlowFieldWorld(volumeAsset, in surfaceProfile, settings);
field.SetGoals(new float3[] { playerPos, allyPos });

// 2. SoA + Burst SortJob + 空間ハッシング分離による群衆シミュレーション
using var crowd = new FlowFieldCrowdSimulation(settings);
crowd.AddAgent(spawnPos, maxSpeed: 6f, radius: 0.4f, stoppingDistance: 2.5f, flankWeight: 0.5f);

// 毎フレーム更新（変更がない場合 Flow Field 再計算は 0ms でスキップ）
crowd.Step(field, deltaTime);
```

### A\* / HPA\*（個別経路探索）

```csharp
using UnityKits.Pathfinding;
using UnityKits.Pathfinding.AStar;

using var world = PathfindingWorld
    .FromAsset(volumeAsset)
    .ConfigureSettings(s => s.WithMaxQueriesPerFrame(32).WithHpaStar(true, chunkDistanceThreshold: 2))
    .Build();

var profile = AgentProfile.Ground(radius: 0.4f, height: 1.8f);
var result = await world.Query(start, goal).WithProfile(profile).FindAsync(cancellationToken);
```
