# Pooling

世代番号付きハンドルで二重返却を防ぐオブジェクトプールを担うパッケージ

## 概要

オブジェクトプールの置き場所。Unity 標準のプールでは、アセットの寿命との連携と、返却済みハンドルからの誤操作の防止が足りないため、その2点を補うために用意した。

貸出は世代番号付きの `PooledHandle<T>` で返す。返却すると世代が進み、古いハンドルは無効になる。二重返却は無動作になり、返却後の値へのアクセスは例外になる。プールの中核は UnityEngine に依存しない Pure C# で、Unity 固有の生成やアセット読み込みとの連携は上の層に分けてある。

## 入れ方

UPM で入れる。バージョンは `0.1.0`。

```json
"com.dreamingdog0529.pooling": "https://github.com/dreamingdog0529/UnityKits.git?path=/Pooling/Unity"
```

中核のアセンブリ `UnityKits.Pooling` は依存ゼロで、そのまま使える。`UnityKits.Pooling.AssetLoading` は `com.dreamingdog0529.assetloading` がある場合にだけ有効になり、`UnityKits.Pooling.VContainer` は VContainer がある場合にだけ有効になる。

スレッドセーフではない。Unity のメインスレッドから使う前提にしている。

## 主な型

名前空間は `UnityKits.Pooling`。

- `ObjectPool<T>` — プール本体。`Rent`、`Prewarm`、`Clear`、`Dispose` と、待機数・貸出中の数を数えるプロパティを持つ
- `PooledHandle<T>` — 貸出の証跡。`Dispose` でプールへ返却する。返却後は `IsValid` が false になり、`Value` は例外を投げる
- `IPooledObjectPolicy<T>` — 生成と貸出・返却・破棄の手続きの差し込み口

名前空間 `UnityKits.Pooling.Unity`。

- `PrefabPoolPolicy<T>` — プレハブを非アクティブな親の下で生成し、貸出時に有効化する。生成直後に Awake や OnEnable が走らないため、DI の注入が完了してから有効化できる

名前空間 `UnityKits.Pooling.AssetLoading`。

- `AssetPool<T>` — AssetLoading で読み込んだプレハブからプールを作る。破棄時はプールの破棄を先に行い、その後にアセットのリースを解放する。破棄する前に、貸出中のハンドルはすべて返却しておくこと。貸出中が残ったまま破棄すると、生成時に渡された ILogger へ警告を出し（省略時は無出力）、残りは返却された時点で破棄される

名前空間 `UnityKits.Pooling.VContainer`。

- `VContainerPrefabPoolPolicy<T>` — 生成を `IObjectResolver.Instantiate` に差し替えた `PrefabPoolPolicy<T>`。プールは、渡した resolver が属する LifetimeScope 以下に置く

## 型の関係

```mermaid
classDiagram
    class ObjectPool~T~ {
        +Rent() PooledHandle~T~
        +Prewarm(count)
        +Clear()
        +Dispose()
    }
    class PooledHandle~T~ {
        +Value T
        +IsValid bool
        +TryGetValue(out value) bool
        +Dispose()
    }
    class IPooledObjectPolicy~T~ {
        <<interface>>
        +Create() T
        +OnRent(item)
        +OnReturn(item)
        +OnDestroy(item)
    }
    class PrefabPoolPolicy~T~ {
        +Create() T
        +OnRent(item)
        +OnReturn(item)
        +OnDestroy(item)
    }
    class VContainerPrefabPoolPolicy~T~
    class AssetPool~T~ {
        +CreateAsync(loader, address, policyFactory) AssetPool~T~
        +Rent() PooledHandle~T~
        +Dispose()
    }
    ObjectPool~T~ --> IPooledObjectPolicy~T~
    ObjectPool~T~ ..> PooledHandle~T~ : returns
    IPooledObjectPolicy~T~ <|.. PrefabPoolPolicy~T~
    PrefabPoolPolicy~T~ <|-- VContainerPrefabPoolPolicy~T~
    AssetPool~T~ --> ObjectPool~T~
```

## 使い方

### Pure C# のプール

```csharp
// 生成と貸出・返却・破棄の手続きを用意する
var policy = new EnemyPolicy();
using var pool = new ObjectPool<Enemy>(policy, maxCapacity: 64);

// 使い始める前に必要数だけ作っておく
pool.Prewarm(16);

// ハンドルを受け取り、使い終わったら Dispose で返却する
using var handle = pool.Rent();
handle.Value.Attack();
```

### プレハブのプール

```csharp
// 非アクティブな親の下で生成され、貸出時に有効化される
var policy = new PrefabPoolPolicy<EnemyView>(enemyPrefab);
using var pool = new ObjectPool<EnemyView>(policy);

// 貸出中はアクティブな階層に移り、返却で非アクティブな親へ戻る
using var handle = pool.Rent();
handle.Value.PlaySpawnEffect();
```

### アセット読み込みと組み合わせる

```csharp
// プレハブを読み込んでプールを作る。生成には既定の PrefabPoolPolicy が使われる
var pool = await AssetPool<EnemyView>.CreateAsync(
    assetLoader,
    "Prefabs/Enemy",
    prewarmCount: 8);

// 破棄すると、プール内の実体を壊してからアセットを解放する
pool.Dispose();
```

生成の手続きを差し替えたい場合は、ポリシーのファクトリを渡す形もある。

```csharp
// 読み込んだプレハブからポリシーを組み立てて渡す
var pool = await AssetPool<EnemyView>.CreateAsync(
    assetLoader,
    "Prefabs/Enemy",
    prefab => new VContainerPrefabPoolPolicy<EnemyView>(resolver, prefab),
    prewarmCount: 8);
```

### VContainer で注入しながら生成する

```csharp
// 生成だけを resolver 経由に差し替える。他の挙動は PrefabPoolPolicy と同じ
var policy = new VContainerPrefabPoolPolicy<EnemyView>(resolver, enemyPrefab);
using var pool = new ObjectPool<EnemyView>(policy);
```
