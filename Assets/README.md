# Assets

アセット読み込みの基盤を担うパッケージ

## 概要

Addressables の上に、参照カウントつきのリースでアセットを共有するローダを置く。同じアドレスと型の組み合わせは1回だけ読み込んで使い回し、保持者が全部いなくなった時点で解放する。読み込みの実体は IAssetBackend の受け口越しで、標準では Addressables 用の実装が付いている。

シーン単位のまとまりはパッケージの機能ではなく、ホストの DI スコープで作る。シーンのスコープに紐づけてローダを登録すれば、シーンを閉じるときにスコープごと破棄され、そのシーンの分がまとめて解放される。

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.assets": "https://github.com/dreamingdog0529/UnityKits.git?path=/Assets/src/Assets.Unity/Assets/UnityKits.Assets"
```

依存は UniTask と Addressables で、NuGet の事前導入は要らない。アセンブリ UnityKits.Assets は自動参照が無効なので、使う側の asmdef から参照を足す。

## 主な型

名前空間は UnityKits.Assets。

- IAssetLoader — 読み込みの共通の受け口
- ISharedAssetLoader — アプリ全体で共有するローダを指すマーカーのインターフェース
- ISceneAssetLoader — シーン単位のローダを指すマーカーのインターフェース
- AssetLoader — 2つのマーカーを実装する唯一の実装で、コンストラクタで IAssetBackend を受け取る
- IAssetLease<T> — リース。Asset でアセットを取り出し、Dispose で保持を手放す
- IAssetBackend — 読み込み実体の受け口。LoadAsync が IAssetHandle を返す
- IAssetHandle — 読み込み結果のハンドル。Dispose で実体を解放する
- AddressablesAssetBackend — Addressables を使う標準の実体

## 使い方

### 読み込んで使い回す

```csharp
var loader = new AssetLoader(backend);

var first = await loader.LoadAsync<GameObject>("a");
var second = await loader.LoadAsync<GameObject>("a");
```

2回目の読み込みはキャッシュから返り、実体の読み込みは1回だけ走る。LoadAsync で読み込んだ分は Release か ReleaseAll で手放す。

```csharp
bool released = loader.Release<GameObject>("a");
loader.ReleaseAll();
```

Release の戻り値は、その時点でキャッシュを手放せたかどうか。読み込みの最中や、リースだけが保持している分については false になる。

### リースで保持する

```csharp
var leaseA = await loader.AcquireAsync<GameObject>("shared");
var leaseB = await loader.AcquireAsync<GameObject>("shared");

leaseA.Dispose();
leaseB.Dispose();
```

2つのリースは同じ読み込みを共有する。実体が解放されるのは最後のリースが Dispose された時点。LoadAsync でキャッシュが保持している間は、リースを全部手放しても解放されない。逆に、リースが残っている分は Release や ReleaseAll でも解放されない。

### 読み込み実体を差し替える

IAssetBackend を実装すれば、Addressables 以外の読み込み元にもつなげる。テスト用の偽物も同じ形で作る。

```csharp
public sealed class CustomBackend : IAssetBackend
{
    public UniTask<IAssetHandle> LoadAsync<T>(string address, CancellationToken cancellation)
        where T : UnityEngine.Object
    {
        // 読み込んだアセットを Asset に持ち、Dispose で解放する IAssetHandle を返す
    }
}
```

### DI への登録

共有ローダは単一で、シーン用ローダはシーンのスコープで登録する形が想定の使い方。M4U ではルートで共有側を登録している。

```csharp
builder.Register<IAssetBackend, AddressablesAssetBackend>(Lifetime.Singleton);
builder.Register<ISharedAssetLoader, AssetLoader>(Lifetime.Singleton);
```

シーン側はシーンの LifetimeScope で Lifetime.Scoped として ISceneAssetLoader を登録する。シーンが閉じてスコープが破棄されるとローダの Dispose が走り、抱えているアセットが解放される。共有ローダ側はシーンをまたいでも残るので、手放すときは Release を明示的に呼ぶ。

## 振る舞い

テストで固定している契約。

- キャッシュの単位はアドレスと型の組み合わせで、同じアドレスでも型が違えば別々に読み込む
- 同じ組み合わせへの同時読み込みは、1回の実体読み込みにまとまる
- 読み込みに失敗した分と、開始前にキャンセルされた分はキャッシュに残らず、やり直せる
- 共有読み込みに参加した1人がキャンセルしても読み込み自体は止まらず、その人は結果を受け取る
- ローダを Dispose すると、リースが残っていても全て即座に解放される。解放後にリースの Asset を読むと ObjectDisposedException になり、リース自体の Dispose は安全な無操作になる
- Dispose したローダへの LoadAsync と Release は ObjectDisposedException になる
- 空のアドレスでの読み込みは ArgumentException になる

## ホスト側の作業

- IAssetBackend の実装を用意する。標準の AddressablesAssetBackend で足りるなら、それを登録するだけでよい
- 共有とシーンのどちらの寿命で使うかは DI の登録で決める。パッケージ側にシーンを検知する仕組みはない
- Addressables のアドレスとコンテンツの管理はホストの担当
