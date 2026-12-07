# AssetLoading

外部依存ゼロの Pure C# コアによる参照カウント付きアセット読み込み・共有キャッシュ基盤と、Addressables / R3 / VContainer / Debug の任意アダプタを提供するパッケージです。

- バージョン: `0.4.0`
- 前提: Unity `6000.6` / .NET Standard 2.1
- 構成: v2 + Fluent 標準形（コアは C# イベント + `ValueTask`、Addressables / R3 / VContainer / Debug は `versionDefines` 任意アダプタ）

## 入れ方

UPM で導入します。コアの必須外部依存はありません（`dependencies: {}`）。

```json
"com.dreamingdog0529.assetloading": "https://github.com/dreamingdog0529/UnityKits.git?path=/AssetLoading/Unity"
```

## アセンブリ構成

| アセンブリ | 配置 | 有効化条件 |
|---|---|---|
| `UnityKits.AssetLoading` | `Unity/Runtime/` | 常時（`noEngineReferences: true`, `autoReferenced: true`） |
| `UnityKits.AssetLoading.Addressables` | `Unity/Runtime/Addressables/` | `com.unity.addressables` 導入時 (`UNITYKITS_ASSETLOADING_ADDRESSABLES`) |
| `UnityKits.AssetLoading.R3` | `Unity/Runtime/R3/` | `com.cysharp.r3` 導入時 (`UNITYKITS_ASSETLOADING_R3`) |
| `UnityKits.AssetLoading.VContainer` | `Unity/Runtime/VContainer/` | `jp.hadashikick.vcontainer` 導入時 (`UNITYKITS_ASSETLOADING_VCONTAINER`) |
| `UnityKits.AssetLoading.Debug` | `Unity/Runtime/Debug/` | `com.dreamingdog0529.debug` 導入時 (`UNITYKITS_ASSETLOADING_DEBUG`) |

## 主な機能

- **共有キャッシュと同時読み込みの重複排除**: `(Address, Type)` 単位（Address は Ordinal 比較）で 1 回だけ読み込み、最後の `AssetLease<T>` 破棄時に解放。キャッシュヒット時は同期完了 `ValueTask<AssetLease<T>>` でゼロアロケーション返却。
- **リース操作の拡張**: `AssetLease<T>.Retain()` による独立リース複製、`TryGetAsset(out T)` による非例外取得、`TryAcquireCached<T>` による同期キャッシュ取得、`LoadManyAsync<T>`（部分失敗時の自動ロールバック付き `AssetLeaseGroup<T>`）、`UseAsync<T>` スコープ利用。
- **Fluent 構築と統計・C# イベント**: `AssetLoader.Create(backend)` / `AddressablesAssetBackend.CreateLoader()`、統計スナップショット `AssetLoaderStats`、エントリ一覧 `GetLoadedEntries()`、C# イベント（`StatsChanged` / `AssetLoaded` / `AssetReleased` / `LoadFailed`）。

## 使い方

### Addressables 連携 + Fluent 構築

```csharp
using UnityEngine;
using UnityKits.AssetLoading;
using UnityKits.AssetLoading.Addressables;

using var loader = AddressablesAssetBackend.CreateLoader().Build();

using var leaseA = await loader.LoadAsync<GameObject>("characters/hero");
using var leaseB = leaseA.Retain();
var prefab = leaseA.Asset;
```

### VContainer 任意アダプタ

```csharp
using VContainer;
using UnityKits.AssetLoading.VContainer;

// Addressables 標準構成
builder.RegisterAssetLoading(Lifetime.Scoped).WithAddressables();

// カスタムバックエンド
builder.RegisterAssetLoading(Lifetime.Singleton).WithBackend<MyCustomBackend>();
```

### R3 / Debug 任意アダプタ

```csharp
// R3（未購読コスト 0）
loader.ObserveLoadedCount().Subscribe(count => UpdateHud(count)).AddTo(disposables);
loader.ObserveLoadFailed().Subscribe(e => LogError(e.Key.Address, e.Exception)).AddTo(disposables);

// Debug
loader.BindDebug(debugHub, "scene").AddTo(disposables);
```
