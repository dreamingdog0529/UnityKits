# AssetLoading

参照カウント付きアセット読み込み・共有キャッシュ基盤と Addressables 標準バックエンド、および R3 / VContainer / Debug の任意アダプタを提供するパッケージです。

- バージョン: `0.4.0`
- 前提: Unity `6000.6`

## 入れ方

UPM で導入します。必須依存は `com.dreamingdog0529.core` `0.5.0` と `com.unity.addressables` です。Addressables の宣言版 `2.11.2` は Unity `6000.6` 向け公式リリース版を最低版としたもので、導入先プロジェクトはそれより新しい版を使えます。

```json
"com.dreamingdog0529.assetloading": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/AssetLoading/Unity"
```

## アセンブリ構成

| アセンブリ | 配置 | 有効化条件 |
|---|---|---|
| `UnityKits.AssetLoading` | `Unity/Runtime/` | 常時（`AssetLoader` + `AddressablesAssetBackend` 統合） |
| `UnityKits.AssetLoading.R3` | `Unity/Runtime/R3/` | `com.cysharp.r3` 導入時 (`UNITYKITS_ASSETLOADING_R3`) |
| `UnityKits.AssetLoading.VContainer` | `Unity/Runtime/VContainer/` | `jp.hadashikick.vcontainer` 導入時 (`UNITYKITS_ASSETLOADING_VCONTAINER`) |
| `UnityKits.AssetLoading.Debug` | `Unity/Runtime/Debug/` | `com.dreamingdog0529.debug` および `System.Text.Json.dll` 導入時 (`UNITYKITS_ASSETLOADING_DEBUG`) |

## 主な機能

- **共有キャッシュと同時読み込みの重複排除**: `(Address, Type)` 単位（Address は Ordinal 比較）で 1 回だけ読み込み、最後の `AssetLease<T>` 破棄時に解放。キャッシュヒット時は同期完了 `ValueTask<AssetLease<T>>` でゼロアロケーション返却。Unity 上では破棄済み `UnityEngine.Object` を標準で拒否。
- **リース操作の拡張**: `AssetLease<T>.Retain()` による独立リース複製、`TryGetAsset(out T)` による非例外取得、`TryAcquireCached<T>` による同期キャッシュ取得、`LoadManyAsync<T>`（部分失敗時の自動ロールバック付き `AssetLeaseGroup<T>`）、`UseAsync<T>` スコープ利用。
- **アセットプール**: `AssetPool` と `AssetPoolBuilder<T>` による Component プレハブのプール構築。リースはプールが保持し、貸出中インスタンスが残る破棄では最後の返却まで解放を遅延。
- **統計・C# イベント**: 統計スナップショット `AssetLoaderStats`、エントリ一覧 `GetLoadedEntries()`、C# イベント（`StatsChanged` / `AssetLoaded` / `AssetReleased` / `LoadFailed`）。

## 使い方

### Addressables 標準利用

```csharp
using UnityEngine;
using UnityKits.AssetLoading;

using var loader = new AssetLoader();

using var leaseA = await loader.LoadAsync<GameObject>("characters/hero");
using var leaseB = leaseA.Retain();
var prefab = leaseA.Asset;
```

### VContainer 任意アダプタ

```csharp
using VContainer;
using UnityKits.AssetLoading.VContainer;

// Addressables 標準構成
builder.RegisterAssetLoading(Lifetime.Scoped);

// カスタムバックエンド
builder.RegisterAssetLoading(Lifetime.Singleton).WithBackend<MyCustomBackend>();
```

### R3 / Debug 任意アダプタ

```csharp
// R3（未購読コスト 0）
loader.ObserveLoadedCount().Subscribe(count => UpdateHud(count)).AddTo(disposables);
loader.ObserveLoadFailed().Subscribe(e => LogError(e.Key.Address, e.Exception)).AddTo(disposables);

// Debug
loader.BindDebug(signalHost, "scene").AddTo(disposables);
```

### アセットプール

```csharp
using UnityKits.AssetLoading.Pooling;

using var pool = await AssetPool.Create<Enemy>(loader, "enemies/slime").WithPrewarm(8).BuildAsync();
using var handle = pool.Rent();
```
