# Pooling

世代番号付きハンドルで二重返却を防ぐオブジェクトプールを担うパッケージ（Unity 6000.6+）。

## 概要

Unity 標準のプールでは、アセットの寿命との連携や返却済みハンドルからの誤操作防止が足りないため、世代番号付き `PooledHandle<T>` を備えた `ObjectPool<T>` と `PrefabPoolPolicy<T>` を単一コアアセンブリ `UnityKits.Pooling` に統合し、外部パッケージ連携のみ任意アダプタ（`R3` / `VContainer` / `Debug` / `AssetLoading`）として提供している。

- `UnityKits.Pooling` に `ObjectPool<T>` と `PrefabPoolPolicy<T>` を統合
- 貸出は世代番号付きの `PooledHandle<T>`（`readonly struct`）で返し、定常状態の貸出・返却は 0 アロケーション
- 状態変化・貸出・返却は素の C# `event`（`StatsChanged` / `Rented` / `Returned`）で公開し、R3 は任意アダプタ `UnityKits.Pooling.R3` で購読可能
- オプションが多い構築（`ObjectPool.Create(...)`、`AssetPool.Create<T>(...)`、`builder.RegisterPrefabPool(...)`）に Fluent Builder を採用

## 入れ方

UPM で入れる。バージョンは `0.2.0`（Unity `6000.6` 以上）。

```json
"com.dreamingdog0529.pooling": "https://github.com/dreamingdog0529/UnityKits.git?path=/Pooling/Unity"
```

| アセンブリ | 配置 | 有効化条件 |
|---|---|---|
| `UnityKits.Pooling` | `Unity/Runtime/` | 常時（`ObjectPool<T>` / `PrefabPoolPolicy<T>`） |
| `UnityKits.Pooling.R3` | `Unity/Runtime/R3/` | `com.cysharp.r3` 導入時 |
| `UnityKits.Pooling.VContainer` | `Unity/Runtime/VContainer/` | `jp.hadashikick.vcontainer` 導入時 |
| `UnityKits.Pooling.Debug` | `Unity/Runtime/Debug/` | `com.dreamingdog0529.debug` 導入時 |
| `UnityKits.Pooling.AssetLoading` | `Unity/Runtime/AssetLoading/` | `com.dreamingdog0529.assetloading` 導入時 |

スレッドセーフではない。Unity のメインスレッドから使う前提にしている。

## 主な型

### コア（`UnityKits.Pooling`）

- `ObjectPool<T>` — プール本体。`Rent` / `TryRent` / スコープ貸出 `Rent(Action<T>)` / `Rent<TResult>(Func<T, TResult>)` / 状態渡しスコープ貸出 `Rent<TState>(TState, Action<T, TState>)` / `Rent<TState, TResult>(TState, Func<T, TState, TResult>)`、`Prewarm` / `Clear` / `TrimExcess`、統計 `GetStats()`、C# イベント `StatsChanged` / `Rented` / `Returned`、`MaxActive` 上限管理を持つ
- `ObjectPool` / `ObjectPoolBuilder<T>` — ポリシーまたはデリゲートからプールを構築するビルダー
- `PrefabPoolPolicy<T>`（Unity / UPM 専用） — 非アクティブな親の下でプレハブを生成し、貸出時に有効化、返却時に `Animator.ResetControllerState(true)`（無効化可）と `IPoolable` フックを実行
- `PooledHandle<T>` — 貸出ハンドル。`Return()` または `Dispose()` で返却
- `IPooledObjectPolicy<T>` — 生成・貸出・返却・破棄の差し込み口
- `IPoolable` — オブジェクト側で `OnRent()` / `OnReturn()` を受ける任意インターフェース
- `PoolStats` — 貸出数・待機数・ピーク貸出数・累計貸出/生成/破棄数を保持する不変値型

### 任意アダプタ

- `PoolingR3Extensions`（アセンブリ `UnityKits.Pooling.R3`、名前空間 `UnityKits.Pooling`） — `ObserveStats` / `ObserveCountActive` / `ObserveCountInactive` / `ObserveRented` / `ObserveReturned`
- `VContainerPrefabPoolPolicy<T>` / `PoolingVContainerExtensions`（アセンブリ・名前空間 `UnityKits.Pooling.VContainer`） — `IObjectResolver.Instantiate` 利用のポリシーと `builder.RegisterObjectPool` / `builder.RegisterPrefabPool` の Fluent 登録ビルダー
- `PoolingDebugExtensions`（アセンブリ・名前空間 `UnityKits.Pooling.Debug`） — `pool.BindDebug(hub, "bullets")` でライブ統計と `Clear` ボタンを登録
- `AssetPool` / `AssetPool<T>`（アセンブリ・名前空間 `UnityKits.Pooling.AssetLoading`） — `AssetLoader` で読み込んだプレハブから `ValueTask<AssetPool<T>>` でプールを構築

## 使い方

### プレハブのプール

```csharp
using UnityKits.Pooling;

using var pool = ObjectPool
    .Create(new PrefabPoolPolicy<EnemyView>(enemyPrefab, activeParent: activeRoot, inactiveRootName: "EnemyPool"))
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

### アセット読み込みとの連携

```csharp
using UnityKits.Pooling.AssetLoading;

using var pool = await AssetPool
    .Create<EnemyView>(assetLoader, "Prefabs/Enemy")
    .WithActiveParent(activeRoot)
    .WithMaxCapacity(32)
    .WithPrewarm(8)
    .BuildAsync(cancellationToken);

using var handle = pool.Rent();
```
