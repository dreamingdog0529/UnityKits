# UnityKits.Pathfinding

地面 `Ground`・サーフェス `Surface`・飛行 `Air` の 3 移動種別を共通モデルで扱う 3D 経路探索パッケージ。Pure C# コア、Unity 6000.6 / DOTS 最適化アダプタ、Godot 4 .NET アダプタで構成する。バージョンは `0.4.0`。

## パッケージ構成

| レイヤ | プロジェクト / パッケージ | 役割 |
| --- | --- | --- |
| Pure C# コア | `packages/Pathfinding/src/UnityKits.Pathfinding/UnityKits.Pathfinding.csproj` | `netstandard2.1` 向けのエンジン非依存コア。`IPathfindingWorld`・`AgentProfile`・`NavVec3` 等の共通型とボクセルプリミティブを提供 |
| Pure C# R3 アダプタ | `packages/Pathfinding/src/UnityKits.Pathfinding.R3/UnityKits.Pathfinding.R3.csproj` | Pure C# 向けの R3 拡張 |
| Unity アダプタ | `packages/Pathfinding/Unity/` | Unity 6000.6 / DOTS 向け UPM パッケージ。`AStar`・`FlowField`・Entities 連携と任意アダプタ群を収録 |
| Godot アダプタ | `packages/Pathfinding/Godot/UnityKits.Pathfinding.Godot.csproj` | Godot 4 .NET 向けアダプタ。`NavigationServer3D` 連携の `GodotPathfindingWorld`・`GodotLocalAvoidanceSimulation`・`GodotPathfindingHostNode`・`GodotPathfindingObstacleNode`・数学型変換を提供 |

## 概要

- **アルゴリズム別構成と単一コアアセンブリ**: Unity 向けでは共通基盤 `UnityKits.Pathfinding` の上に、個別経路探索向けの `UnityKits.Pathfinding.AStar` と大規模群衆向けの `UnityKits.Pathfinding.FlowField` を並列に配置する。`com.unity.burst`・`com.unity.collections`・`com.unity.entities`・`com.unity.mathematics` を標準前提として単一コアアセンブリへ統合する。
- **Flow Field パスファインディング**: `UnityKits.Pathfinding.FlowField` は Cost Field・Integration Field・Flow Field の 3 段階 Burst + Jobs パイプラインを持つ。地形・目標・方向のダーティ状態を独立管理して変更のない段階を自動スキップし、到達不能時は `SetGoalOrNearestReachable` で現在位置から到達可能な最近点を連結成分ごとの多源ゴールとして解決する。`FlowFieldCrowdSimulation` の SoA レイアウトと空間ハッシング分離、Entities 6.6 連携の `FlowFieldCrowdSystem` を備える。
- **A\* / HPA\* パスファインディング**: `UnityKits.Pathfinding.AStar` は短距離の直接 3D A\*、中長距離の階層型 HPA\*、32 エリア通行コストと回避、Area-Only 局所更新、ソート済み 3D 空間ハッシュと ORCA 局所衝突回避の `LocalAvoidanceSimulation` を提供する。
- **Godot NavigationServer3D 連携**: `UnityKits.Pathfinding.Godot` は `NavigationServer3D` マップをバックエンドとする `GodotPathfindingWorld` と RVO2 回避をラップする `GodotLocalAvoidanceSimulation` を提供し、`IPathfindingWorld` 共通インターフェースで扱える。なお Godot アダプタは `NavigationServer3D` 上の 3D 経路探索および RVO2 回避に対応しており、Unity 側のボクセルベース `Surface` 壁・天井歩行や 3 形態群衆ソルバーは非対応である。
- **Editor 可視化スコープ**: `UnityKits.Pathfinding.Editor` は `NavigationVolumeAsset` のベイクウィンドウおよび Scene ビューギズモ可視化を担当し、ランタイムの群衆フィールドオーバーレイ描画はデモまたは利用側シーンで制御する。

## ボクセルサイズとエージェント半径

通行可否に使う必要クリアランスはボクセル単位の整数で、`ceil(半径 / ボクセルサイズ + 0.5 - 1e-4)` で決まる。末尾の微小項は浮動小数点誤差で境界値が切り上がるのを防ぐもので、半径がボクセルサイズの半分を超えると必要クリアランスは 1 ボクセルから 2 ボクセルへ跳ね上がり、階段や狭い通路が通行不能になりやすい。ボリュームをベイクする前に、ボクセルサイズと各エージェント半径から必要クリアランスを検算し、最狭部の幅がそれを満たすか確認する。

## 導入

### Unity UPM

`Packages/manifest.json` に Git URL を追加する。

```json
"com.dreamingdog0529.pathfinding": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Pathfinding/Unity"
```

必須 UPM 依存は `com.unity.burst`・`com.unity.collections`・`com.unity.entities`・`com.unity.mathematics`。任意アダプタは対応パッケージ導入時に `versionDefines` で自動有効化する。

### Godot 4 .NET

Godot プロジェクトの `.csproj` から `UnityKits.Pathfinding.Godot.csproj` を参照する。ビルド時にリポジトリ直下の `.local-feed` へ NuGet パッケージも生成されるため、ローカルフィード経由でも導入できる。

```xml
<ItemGroup>
  <ProjectReference Include="path/to/packages/Pathfinding/Godot/UnityKits.Pathfinding.Godot.csproj" />
</ItemGroup>
```

### Unity アセンブリ構成

- `UnityKits.Pathfinding`: `Unity/Runtime/` 配置。共通基盤・`AStar`・`FlowField`・Entities 連携を統合したコアアセンブリ
- `UnityKits.Pathfinding.Editor`: `Unity/Editor/` 配置。シーンベイクウィンドウと Scene ビューギズモ可視化
- `UnityKits.Pathfinding.R3`: `Unity/Runtime/R3/` 配置。`com.cysharp.r3` 向け任意アダプタ
- `UnityKits.Pathfinding.VContainer`: `Unity/Runtime/VContainer/` 配置。`jp.hadashikick.vcontainer` 向け任意アダプタ
- `UnityKits.Pathfinding.Debug`: `Unity/Runtime/Debug/` 配置。`com.dreamingdog0529.debug` 向け任意アダプタ
- `UnityKits.Pathfinding.Movement`: `Unity/Runtime/Movement/` 配置。`com.dreamingdog0529.movement` 向け任意アダプタ
- `UnityKits.Pathfinding.Movement.Entities`: `Unity/Runtime/MovementEntities/` 配置。DOTS 版 `UnityKits.Movement` 向け任意アダプタ

## 使い方

### Unity Flow Field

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

// 到達不能な目標を現在位置から到達可能な最近点へ解決する場合
var resolution = field.SetGoalOrNearestReachable(requestedGoal, currentAgentPositions);

// 2. SoA + Burst SortJob + 空間ハッシング分離による群衆シミュレーション
using var crowd = new FlowFieldCrowdSimulation(settings);
crowd.AddAgent(spawnPos, maxSpeed: 6f, radius: 0.4f, stoppingDistance: 2.5f, flankWeight: 0.5f);

// 毎フレーム更新（変更がない場合 Flow Field 再計算は 0ms でスキップ）
crowd.Step(field, deltaTime);
```

`SetGoalOrNearestReachable` は単一の共有 Flow Field に対して連結成分ごとの多源ゴールを設定する。段差からの一方通行降下のように上段成分から下段成分へ到達可能な場合、両成分のゴールはいずれもコスト 0 となるため、上段のエージェントは歩行コストが小さい側のゴールへ向かう。

### Unity A\* / HPA\*

```csharp
using UnityEngine;
using UnityKits.Pathfinding;
using UnityKits.Pathfinding.AStar;

using var world = PathfindingWorld
    .FromAsset(volumeAsset)
    .ConfigureSettings(s => s.WithMaxQueriesPerFrame(32).WithHpaStar(true, chunkDistanceThreshold: 2))
    .Build();

var profile = AgentProfile.Ground(radius: 0.4f, height: 1.8f);
Vector3 start = transform.position;
Vector3 goal = target.position;
var result = await world
    .Query(start.ToNavVec3(), goal.ToNavVec3())
    .WithProfile(profile)
    .FindAsync(cancellationToken);
```

### Godot

`GodotPathfindingWorld.FromNode3D` で `World3D.NavigationMap` へ接続し、`PathfindingWorldGodotExtensions.AttachToNode` でフレーム駆動を有効化する。クエリは Godot の `Vector3` をそのまま渡せる。

```csharp
using System;
using System.Threading;
using Godot;
using UnityKits.Pathfinding;
using UnityKits.Pathfinding.Godot;

public sealed partial class NavigationAgentHost : Node3D
{
    private GodotPathfindingWorld? _world;
    private IDisposable? _driverHandle;

    public override void _Ready()
    {
        _world = GodotPathfindingWorld.FromNode3D(this);
        _driverHandle = _world.AttachToNode(this);
    }

    public async System.Threading.Tasks.Task<PathQueryResult> FindPathAsync(
        Vector3 start,
        Vector3 goal,
        CancellationToken ct = default
    )
    {
        return await _world!.Query(start, goal).FindAsync(ct);
    }

    public override void _ExitTree()
    {
        _driverHandle?.Dispose();
        _world?.Dispose();
    }
}
```
