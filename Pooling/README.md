# Pooling

世代番号付きハンドルで二重返却を防ぐオブジェクトプールを担うパッケージ（Unity 6000.6+ / .NET Standard 2.0）。

## 概要

Unity 標準のプールでは、アセットの寿命との連携や返却済みハンドルからの誤操作防止が足りないため、世代番号付き `PooledHandle<T>` と Pure C# コア、および任意アダプタ群（`Unity` / `R3` / `VContainer` / `Debug` / `AssetLoading`）に分けて構成している。

- コア `UnityKits.Pooling` は UnityEngine・R3・UniTask・MessagePipe への依存がゼロの Pure C#
- 貸出は世代番号付きの `PooledHandle<T>`（`readonly struct`）で返し、定常状態の貸出・返却は 0 アロケーション
- 状態変化・貸出・返却は素の C# `event`（`StatsChanged` / `Rented` / `Returned`）で公開し、R3 は任意アダプタ `UnityKits.Pooling.R3` で購読可能
- 構築と状態操作は Fluent API（`ObjectPool.Create(...)`、`PrefabPoolPolicy.For(...)`、`AssetPool.Create<T>(...)`、`builder.RegisterPrefabPool(...)` 等）に統一

## 入れ方

UPM で入れる。バージョンは `0.2.0`（Unity `6000.6` 以上）。

```json
"com.dreamingdog0529.pooling": "https://github.com/dreamingdog0529/UnityKits.git?path=/Pooling/Unity"
```

中核のアセンブリ `UnityKits.Pooling` は外部依存ゼロで動作する。任意アダプタは `versionDefines` により対象パッケージ導入時のみ自動で有効化される。

| アセンブリ | 配置 | 有効化条件 |
|---|---|---|
| `UnityKits.Pooling` | `Unity/Runtime/` | 常時（Pure C#、依存ゼロ） |
| `UnityKits.Pooling.Unity` | `Unity/Runtime/Unity/` | 常時（UnityEngine 依存部） |
| `UnityKits.Pooling.R3` | `Unity/Runtime/R3/` | `com.cysharp.r3` 導入時 |
| `UnityKits.Pooling.VContainer` | `Unity/Runtime/VContainer/` | `jp.hadashikick.vcontainer` 導入時 |
| `UnityKits.Pooling.Debug` | `Unity/Runtime/Debug/` | `com.dreamingdog0529.debug` 導入時 |
| `UnityKits.Pooling.AssetLoading` | `Unity/Runtime/AssetLoading/` | `com.dreamingdog0529.assetloading` 導入時 |

スレッドセーフではない。Unity のメインスレッドから使う前提にしている。

## 主な型

### コア（`UnityKits.Pooling`）

- `ObjectPool<T>` — プール本体。`Rent` / `TryRent` / スコープ貸出 `Rent(Action<T>)` / `Rent<TResult>(Func<T, TResult>)`、`Prewarm` / `Clear` / `TrimExcess`（Fluent 返却）、統計 `GetStats()`、C# イベント `StatsChanged` / `Rented` / `Returned`、`MaxActive` 上限管理を持つ
- `ObjectPool` / `ObjectPoolBuilder<T>` — ポリシーまたはデリゲートからプールを Fluent に構築するビルダー
- `PooledHandle<T>` — 貸出ハンドル。`Return()` または `Dispose()` で返却。返却後は `IsValid` が `false`、`Value` は `ObjectDisposedException`、`TryGetValue` は `false`
- `IPooledObjectPolicy<T>` — 生成・貸出・返却・破棄の差し込み口
- `IPoolable` — オブジェクト側で `OnRent()` / `OnReturn()` を受ける任意インターフェース
- `PoolStats` — 貸出数・待機数・ピーク貸出数・累計貸出/生成/破棄数を保持する不変値型

### Unity / 任意アダプタ

- `PrefabPoolPolicy` / `PrefabPoolPolicy<T>`（`UnityKits.Pooling.Unity`） — 非アクティブな親の下でプレハブを生成し、貸出時に有効化、返却時に `Animator.ResetControllerState(true)`（無効化可）と `IPoolable` フックを実行
- `PoolingR3Extensions`（`UnityKits.Pooling` / `UnityKits.Pooling.R3`） — `ObserveStats` / `ObserveCountActive` / `ObserveCountInactive` / `ObserveRented` / `ObserveReturned`
- `VContainerPrefabPoolPolicy` / `PoolingVContainerExtensions`（`UnityKits.Pooling.VContainer`） — `IObjectResolver.Instantiate` 利用のポリシーと `builder.RegisterObjectPool` / `builder.RegisterPrefabPool` の Fluent 登録ビルダー
- `PoolingDebugExtensions`（`UnityKits.Pooling.Debug`） — `pool.BindDebug(hub, "bullets")` でライブ統計と `Clear` ボタンを登録
- `AssetPool` / `AssetPool<T>`（`UnityKits.Pooling.AssetLoading`） — `AssetLoader` で読み込んだプレハブから `ValueTask<AssetPool<T>>` でプールを構築。破棄時はプールを先に破棄し、その後にアセットリースを解放する

## 使い方

### Pure C# のプール（Fluent 構築）

```csharp
using var pool = ObjectPool
    .Create(() => new Enemy())
    .OnRent(e => e.ResetState())
    .OnReturn(e => e.ClearTargets())
    .WithMaxCapacity(64)
    .WithMaxActive(128)
    .WithPrewarm(16)
    .Build();

using var handle = pool.Rent();
handle.Value.Attack();
```

### プレハブのプール

```csharp
using var pool = PrefabPoolPolicy
    .For(enemyPrefab)
    .WithActiveParent(activeRoot)
    .WithInactiveRootName("EnemyPool")
    .CreatePool()
    .WithMaxCapacity(64)
    .WithPrewarm(16)
    .Build();

if (pool.TryRent(out var handle))
{
    using (handle)
    {
        handle.Value.PlaySpawnEffect();
    }
}
```

### アセット読み込みとの連携（`ValueTask` + Fluent）

```csharp
using var pool = await AssetPool
    .Create<EnemyView>(assetLoader, "Prefabs/Enemy")
    .WithActiveParent(activeRoot)
    .WithMaxCapacity(32)
    .WithPrewarm(8)
    .BuildAsync(cancellationToken);

using var handle = pool.Rent();
```

### VContainer 登録・R3 購読・Debug 連携

```csharp
// VContainer
builder.RegisterPrefabPool(enemyPrefab)
    .WithActiveParent(activeRoot)
    .WithMaxCapacity(64)
    .WithPrewarm(16);

// R3
pool.ObserveCountActive()
    .Subscribe(active => UpdateHud(active))
    .AddTo(disposables);

// Debug
pool.BindDebug(debugHub, "enemies").AddTo(disposables);
```
