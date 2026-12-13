# UnityKits.Pathfinding

地面 `Ground`・サーフェス `Surface`・飛行 `Air` の 3 移動種別を共通モデルで扱う 3D 経路探索パッケージ。Pure C# コア、Unity 6000.6 / Burst・Jobs 最適化アダプタ、Godot 4 .NET アダプタで構成する。バージョンは `0.5.0`。

## パッケージ構成

| レイヤ | プロジェクト / パッケージ | 役割 |
| --- | --- | --- |
| Pure C# コア | `packages/Pathfinding/src/UnityKits.Pathfinding/UnityKits.Pathfinding.csproj` | `netstandard2.1` 向けのエンジン非依存コア。`IPathfindingWorld`・`ICrowdNavigationWorld`・`AgentProfile`・`NavVec3` 等の共通型とボクセルプリミティブを提供 |
| Pure C# R3 アダプタ | `packages/Pathfinding/src/UnityKits.Pathfinding.R3/UnityKits.Pathfinding.R3.csproj` | Pure C# 向けの R3 拡張 |
| Unity アダプタ | `packages/Pathfinding/Unity/` | Unity 6000.6 向け UPM パッケージ。`AStar`・`Crowd` コアおよび任意 Entities・外部連携アダプタ群を収録 |
| Godot アダプタ | `packages/Pathfinding/Godot/UnityKits.Pathfinding.Godot.csproj` | Godot 4 .NET 向けアダプタ。`NavigationServer3D` 連携の `GodotPathfindingWorld`・`GodotLocalAvoidanceSimulation`・`GodotPathfindingHostNode`・`GodotPathfindingObstacleNode`・数学型変換を提供 |

## 概要

- **アルゴリズム別構成とコアアセンブリからの Entities 分離**: Unity コアアセンブリ `UnityKits.Pathfinding` は `com.unity.burst`・`com.unity.collections`・`com.unity.mathematics` のみに依存し、個別経路探索向けの `UnityKits.Pathfinding.AStar` と 3 形態大規模群衆向けの `UnityKits.Pathfinding.Crowd` を提供する。Entities 連携は独立した任意アセンブリ `UnityKits.Pathfinding.Crowd.Entities` へ分離した。
- **3 形態最適化群衆ナビゲーション**: `CrowdNavigationWorld` は単一インスタンスで地面・サーフェス・飛行の 3 形態を統合制御する。地面は Compact Heightfield 2.5D 疎タイルと N-way ポータル混雑 EMA・孤島代替探索を用い、サーフェスは 16 バイト有向 6 面グラフ・2D ヒンジ展開・2 層自動切替回避と Frame-0 足場検証・落下復帰を備え、飛行は 4 階層 SVO・Sector Path Sharing・Terminal Direct-LOS・2 段階閉じ込め脱出を実行する。非 Entities 環境では `CrowdTransformSyncUtility` により `TransformAccessArray` 並列同期を行える。
- **A\* / HPA\* パスファインディング**: `UnityKits.Pathfinding.AStar` は短距離の直接 3D A\*、中長距離の階層型 HPA\*、32 エリア通行コストと回避、Area-Only 局所更新、ソート済み 3D 空間ハッシュと ORCA 局所衝突回避の `LocalAvoidanceSimulation` を提供する。
- **Godot NavigationServer3D 連携と非対応範囲**: `UnityKits.Pathfinding.Godot` は `NavigationServer3D` マップをバックエンドとする `GodotPathfindingWorld` と RVO2 回避をラップする `GodotLocalAvoidanceSimulation` を提供し、`IPathfindingWorld` 共通インターフェースで扱える。なお Godot アダプタは `NavigationServer3D` 上の 3D 経路探索および RVO2 回避に対応しており、Unity 側のボクセルベース `Surface` 壁・天井歩行および 3 形態群衆ソルバーは非対応である。
- **Editor 可視化スコープ**: `UnityKits.Pathfinding.Editor` は `NavigationVolumeAsset` のベイクウィンドウおよび Scene ビューギズモ可視化を担当し、ランタイムの群衆フィールドオーバーレイ描画はデモまたは利用側シーンで制御する。

## 0.5.0 への移行と測定範囲

- 旧密格子の `IFlowField` と `FlowFieldWorld` をはじめとする旧 FlowField 公開 API は撤去済みで、互換ラッパーは提供しない。群衆移動は `ICrowdNavigationWorld` と `CrowdNavigationWorld` へ移行する。
- `com.unity.entities` は UPM の必須依存ではない。Entities 連携は対応パッケージがそろったプロジェクトでのみ有効化する。
- 群衆の性能値は目標更新・地形変更の適用・物理吸着・群衆更新・Transform 同期を含む範囲で扱う。部分区間の値や Editor 測定から実機性能は推定しない。

## ボクセルサイズとエージェント半径

通行可否に使う必要クリアランスはボクセル単位の整数で、`ceil(半径 / ボクセルサイズ + 0.5 - 1e-4)` で決まる。末尾の微小項は浮動小数点誤差で境界値が切り上がるのを防ぐもので、半径がボクセルサイズの半分を超えると必要クリアランスは 1 ボクセルから 2 ボクセルへ跳ね上がり、階段や狭い通路が通行不能になりやすい。ボリュームをベイクする前に、ボクセルサイズと各エージェント半径から必要クリアランスを検算し、最狭部の幅がそれを満たすか確認する。

## 導入

### Unity UPM

`Packages/manifest.json` に Git URL を追加する。

```json
"com.dreamingdog0529.pathfinding": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Pathfinding/Unity"
```

コア実行の必須依存は `com.unity.burst`・`com.unity.collections`・`com.unity.mathematics`。`com.unity.entities` をはじめとする任意アダプタは対応パッケージ導入時に `versionDefines` で自動有効化する。

### Godot 4 .NET

Godot プロジェクトの `.csproj` から `UnityKits.Pathfinding.Godot.csproj` を参照する。ビルド時にリポジトリ直下の `.local-feed` へ NuGet パッケージも生成されるため、ローカルフィード経由でも導入できる。

```xml
<ItemGroup>
  <ProjectReference Include="path/to/packages/Pathfinding/Godot/UnityKits.Pathfinding.Godot.csproj" />
</ItemGroup>
```

### Unity アセンブリ構成

- `UnityKits.Pathfinding`: `Unity/Runtime/` 配置。共通基盤・`AStar`・`Crowd` を収めたコアアセンブリ。`Unity.Entities` へは依存しない
- `UnityKits.Pathfinding.Crowd.Entities`: `Unity/Runtime/Crowd/Entities/` 配置。`com.unity.entities` 導入時に有効化する `CrowdEntitySyncSystem` 連携アダプタ
- `UnityKits.Pathfinding.Editor`: `Unity/Editor/` 配置。シーンベイクウィンドウと Scene ビューギズモ可視化
- `UnityKits.Pathfinding.R3`: `Unity/Runtime/R3/` 配置。`com.cysharp.r3` 向け任意アダプタ
- `UnityKits.Pathfinding.VContainer`: `Unity/Runtime/VContainer/` 配置。`jp.hadashikick.vcontainer` 向け任意アダプタ
- `UnityKits.Pathfinding.Debug`: `Unity/Runtime/Debug/` 配置。`com.dreamingdog0529.debug` 向け任意アダプタ
- `UnityKits.Pathfinding.Movement`: `Unity/Runtime/Movement/` 配置。`com.dreamingdog0529.movement` 向け任意アダプタ
- `UnityKits.Pathfinding.Movement.Entities`: `Unity/Runtime/MovementEntities/` 配置。DOTS 版 `UnityKits.Movement` 向け任意アダプタ

## 使い方

### Unity 3 形態群衆ナビゲーション

```csharp
using UnityEngine;
using UnityEngine.Jobs;
using UnityKits.Pathfinding;
using UnityKits.Pathfinding.Crowd;

// 1. 共通 NavigationVolumeAsset から 3 形態統合の CrowdNavigationWorld を構築
var settings = new CrowdWorldSettings()
    .WithMemoryTier(CrowdMemoryTier.Tier1Budget64MiB)
    .WithInitialAgentCapacity(1024);

using var crowd = new CrowdNavigationWorld(volumeAsset, settings);
crowd.SetGoals(
    new[]
    {
        CrowdGoalDescriptor.Create(1, playerPos.ToNavVec3()).WithPriority(200),
        CrowdGoalDescriptor.Create(2, decoyPos.ToNavVec3()).WithPriority(250).WithDecoy(true),
    }
);

// 2. Ground・Surface・Air の各エージェントを登録
var groundAgent = crowd.AddAgent(
    CrowdAgentDescriptor.Create(AgentProfile.Ground(), spawnGround.ToNavVec3()).WithGoalId(1)
);
var surfaceAgent = crowd.AddAgent(
    CrowdAgentDescriptor.Create(AgentProfile.Surface(), spawnSurface.ToNavVec3()).WithSurfaceNormal(NavVec3.Up)
);
var airAgent = crowd.AddAgent(
    CrowdAgentDescriptor.Create(AgentProfile.Air(), spawnAir.ToNavVec3())
);

// 3. 毎フレーム更新および TransformAccessArray による並列ビジュアル同期
crowd.Step(Time.deltaTime);
CrowdTransformSyncUtility.SyncModeTransforms(crowd, LocomotionMode.Ground, groundTransforms, Time.deltaTime);
```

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
