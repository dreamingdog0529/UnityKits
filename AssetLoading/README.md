# AssetLoading

アセット読み込みの基盤を担うパッケージ

## 概要

Addressables の上に、参照カウントつきのリースでアセットを共有するローダを置く。同じアドレスと型の組み合わせは1回だけ読み込んで使い回し、最後のリースが手放された時点で解放する。読み込みの実体は `IAssetBackend` 越しに差し替えられ、省略時は標準の `AddressablesAssetBackend.Default` を使う。

シーン単位のまとまりはパッケージの機能ではなく、ホストの DI スコープで作る。シーンのスコープに紐づけて `AssetLoader` を登録すれば、シーンを閉じるときにスコープごと破棄され、そのシーンの分がまとめて解放される。

## 入れ方

UPM で入れる。バージョンは `0.3.0`。

```json
"com.dreamingdog0529.assetloading": "https://github.com/dreamingdog0529/UnityKits.git?path=/AssetLoading/Unity"
```

依存は UniTask と Addressables で、NuGet の事前導入は要らない。アセンブリ `UnityKits.AssetLoading` は自動参照が無効なので、使う側の asmdef から参照を足す。

## 主な型

名前空間は `UnityKits.AssetLoading`。公開型は次の5型のみ。

- `AssetLoader` — 参照カウントと共有キャッシュでアセットを読み込むローダ。バックエンド省略時は `AddressablesAssetBackend.Default` を使う
- `AssetLease<T>` — 読み込んだアセットの保持権を表すリース。`Asset` でアセットを取得し、`IsValid` で有効性を確認し、`Dispose` で保持を手放す
- `IAssetBackend` — 読み込み実体の受け口。`LoadAsync` で `LoadedAsset<T>` を返す
- `LoadedAsset<T>` — バックエンドが返す読み込み結果と解放処理の組。解放処理はローダから1回だけ呼ばれる
- `AddressablesAssetBackend` — Addressables を使う標準のバックエンド実装。既定の共有インスタンスとして `Default` を備える

## 型の関係

```mermaid
classDiagram
    class AssetLoader {
        +LoadAsync~T~(address) AssetLease~T~
    }
    class AssetLease~T~ {
        +Asset T
        +IsValid bool
    }
    class IAssetBackend {
        +LoadAsync~T~(address) LoadedAsset~T~
    }
    class LoadedAsset~T~
    class AddressablesAssetBackend {
        +Default AddressablesAssetBackend
    }
    AssetLoader --> IAssetBackend
    AssetLoader ..> AssetLease~T~ : 共有して返す
    IAssetBackend <|.. AddressablesAssetBackend
    IAssetBackend ..> LoadedAsset~T~ : 読み込み結果
```

`AssetLoader` は `IAssetBackend` 越しに読み込み、同じアドレスと型の組み合わせを共有して `AssetLease<T>` を返す。

## 使い方

### リースで読み込む

```csharp
// バックエンドを省略すると、標準の Addressables 実装が使われる
using var loader = new AssetLoader();

// 同じアドレスと型の組み合わせでは、読み込みは共有され実体は1回だけ読み込まれる
using var leaseA = await loader.LoadAsync<GameObject>("shared");
using var leaseB = await loader.LoadAsync<GameObject>("shared");

// アセットは最後のリースが破棄されるまで解放されない
var prefab = leaseA.Asset;
```

2つのリースは同じ読み込みを共有し、実体の読み込みは1回だけ走る。キャッシュ済みのキーに対する `LoadAsync` は同期完了パスで返る。実体が解放されるのは最後のリースが `Dispose` された時点で、長く使い回すアセットはホストがリースを持ち続けることで保持する。

### 読み込み実体を差し替える

`IAssetBackend` を実装して `AssetLoader` のコンストラクタへ渡せば、Addressables 以外の読み込み元にもつなげる。テスト用の偽物も同じ形で作る。

```csharp
// 読み込み元を差し替える場合は IAssetBackend を実装し、AssetLoader のコンストラクタへ渡す
public sealed class CustomBackend : IAssetBackend
{
    public UniTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
        where T : UnityEngine.Object
    {
        // 読み込んだアセットと解放処理を LoadedAsset<T> に詰めて返す
    }
}
```

### DI への登録

共有かシーンかは寿命の違いであり、型は分けていない。登録の Lifetime で決める。

```csharp
// 寿命の違いは型ではなく登録側の Lifetime で表す
builder.Register<AssetLoader>(Lifetime.Singleton);
```

標準の `AddressablesAssetBackend` を使う場合はバックエンドの登録は不要で、`AssetLoader` の登録だけで足りる。シーン側はシーンの `LifetimeScope` で `Lifetime.Scoped` として `AssetLoader` を登録する。シーンが閉じてスコープが破棄されるとローダの `Dispose` が走り、抱えているアセットが解放される。

## 振る舞い

テストで固定している契約。

- キャッシュの単位はアドレスと型の組み合わせで、アドレスの比較は Ordinal とする。同じアドレスでも型が違えば別々に読み込む
- 同じ組み合わせへの同時読み込みは1回の実体読み込みにまとまり、完了前に待機者分のリース枠を予約する
- 読み込みに失敗した分、null アセットが返った分、キャンセルされた分はキャッシュに残らず、やり直せる
- 同時読み込み中に1人の待機者がキャンセルすると、その待機者だけが即座に `OperationCanceledException` で離脱し、残りの待機者の読み込みは継続する
- 全待機者がキャンセルして0人になったとき、またはローダを `Dispose` したときにだけバックエンドへキャンセルを伝える。キャンセルや `Dispose` の後にバックエンドが完了した場合は即座に解放してリークを防ぐ
- ローダを `Dispose` すると、リースが残っていても全て即座に解放される。解放後は `IsValid` が false になり、`Asset` の参照は `ObjectDisposedException` になり、リース自体の `Dispose` は安全な無操作になる
- `Dispose` したローダへの `LoadAsync` は `ObjectDisposedException` になる
- `address` が null の場合は `ArgumentNullException`、空または空白のみの場合は `ArgumentException` になる

## ホスト側の作業

- 標準の `AddressablesAssetBackend` 以外を使う場合のみ、`IAssetBackend` の実装を用意して `AssetLoader` へ渡す
- 共有とシーンのどちらの寿命で使うかは DI の登録で決める。パッケージ側にシーンを検知する仕組みはない
- Addressables のアドレスとコンテンツの管理はホストの担当
