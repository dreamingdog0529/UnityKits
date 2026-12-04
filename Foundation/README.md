# UnityKits.Foundation

汎用プリミティブを提供する最下層パッケージ。

## 概要

特定ドメインに属さない小さな部品だけを置き、外部パッケージには一切依存しない。ソースの正本は UPM パッケージの `Runtime` に置き、.NET プロジェクトからリンク参照して Unity と .NET の双方で同一コードを共有する。

構成は単一のランタイムアセンブリ `UnityKits.Foundation` のみ。バージョンは UPM・NuGet とも `0.3.0`。

## 入れ方

Unity 側は UPM で入れる。外部依存はゼロ。

```json
"com.dreamingdog0529.foundation": "https://github.com/dreamingdog0529/UnityKits.git?path=/Foundation/Unity"
```

.NET 側は NuGet で入れる。

```bash
dotnet add package UnityKits.Foundation
```

## 公開型

全体で 2 型のみを公開する。

- `UnityKits.Foundation.Progress.CompositeProgress` — 複数の子進捗を重み付き平均で 1 つの `IProgress<float>` へ合成する
- `UnityKits.Foundation.Threading.ReusableCancellationTokenSource` — キャンセル後に世代を差し替えて再利用できる `CancellationTokenSource` ラッパー

## 型の関係

```mermaid
classDiagram
    class CompositeProgress {
        +CurrentValue float
        +CreateChild(weight) IProgress~float~
    }
    class ReusableCancellationTokenSource {
        +Token CancellationToken
        +CancelAndReset() CancellationToken
    }
    class IProgress~float~
    class CancellationTokenSource
    CompositeProgress --> IProgress~float~ : 合成先
    CompositeProgress ..> IProgress~float~ : 子進捗
    ReusableCancellationTokenSource ..> CancellationTokenSource : 世代の差し替え
```

`CompositeProgress` は合成先の `IProgress<float>` へ子の報告を重み付きで合成し、`ReusableCancellationTokenSource` は内部の `CancellationTokenSource` を世代として差し替える。

## 使い方

### CompositeProgress

`CreateChild` で子進捗を作成し、各子の報告を重み付き平均で合成する。子からの報告値は `[0, 1]` にクランプされ、`CurrentValue` で最新の合成値を参照できる。

```csharp
using UnityKits.Foundation.Progress;

// 全体の進捗はこの1つへ集約し、内訳は子へ分けて持つ
var composite = new CompositeProgress(target);

// 重みは合成時の比率になるため、読み込み量の見込みに合わせて配る
var assets = composite.CreateChild(3f);
var scene = composite.CreateChild(1f);

// 子は自分の進みだけを報告し、合成は composite 側が行う
assets.Report(0.5f);
scene.Report(1f);
```

### ReusableCancellationTokenSource

`CancelAndReset` は現行世代のキャンセルと新世代への差し替えを原子的に行い、旧世代の `CancellationTokenSource` を即座に破棄して新しい `CancellationToken` を返す。`Reset` はキャンセル済みのときだけ新世代へ差し替える。

```csharp
using UnityKits.Foundation.Threading;

using var cts = new ReusableCancellationTokenSource();
var token = cts.Token;

// 旧世代のトークン保持者はキャンセルで止まり、以降の処理は戻り値の新しいトークンを受け取る
var nextToken = cts.CancelAndReset();
```

## テスト

純粋 C# の単体テスト正本は .NET ソリューション側に一本化している。Unity 側にはランタイム疎通を確認する最小スモークテストのみを置く。

```bash
dotnet test Foundation/Foundation.slnx
```
