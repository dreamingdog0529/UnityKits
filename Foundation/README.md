# UnityKits.Foundation

汎用プリミティブを提供する最下層パッケージ。

## 概要

特定ドメインに属さない小さな部品だけを置き、コアは外部パッケージや `UnityEngine` に一切依存しない（`noEngineReferences: true`）。ソースの正本は UPM パッケージの `Unity/Runtime` に置き、.NET プロジェクトからリンク参照して Unity と .NET の双方で同一コードを共有する。

コア表面は素の C# `event Action<...>` と Fluent API に統一し、R3 連携は `versionDefines`（`UNITYKITS_FOUNDATION_R3`）で自動有効化される任意アダプタ `UnityKits.Foundation.R3` として提供する。バージョンは UPM・NuGet とも `0.4.0`。

## 入れ方

Unity 側は UPM で入れる。必須の外部依存はゼロ。

```json
"com.dreamingdog0529.foundation": "https://github.com/dreamingdog0529/UnityKits.git?path=/Foundation/Unity"
```

`com.cysharp.r3` が導入されているプロジェクトでは `UnityKits.Foundation.R3` が自動で有効化される。

.NET 側は NuGet で入れる。

```bash
dotnet add package UnityKits.Foundation
# R3 アダプタを使う場合（任意）
dotnet add package UnityKits.Foundation.R3
```

## 構成

| アセンブリ | 配置 | 役割 |
|---|---|---|
| `UnityKits.Foundation` | `Unity/Runtime/` | Pure C# コア（依存ゼロ） |
| `UnityKits.Foundation.R3` | `Unity/Runtime/R3/` | R3 購読アダプタ（`com.cysharp.r3` 導入時のみ有効） |

## 公開型

コア（`UnityKits.Foundation`）は 4 型のみを公開する。

- `UnityKits.Foundation.Disposables.DisposableScope` — スレッドセーフ・LIFO 破棄の `IDisposable` スコープ（Fluent `Add` / `Clear`、および静的ファクトリ `Empty` / `Create` / `Combine`）
- `UnityKits.Foundation.Disposables.DisposableScopeExtensions` — `AddTo(DisposableScope)` 拡張メソッド
- `UnityKits.Foundation.Progress.CompositeProgress` — 複数の子進捗を重み付き平均で合成する進捗アグリゲータ（任意 `IProgress<float>`・`ProgressChanged` イベント・Fluent `AddChild` / `Reset`・`CreateChildComposite`）
- `UnityKits.Foundation.Threading.ReusableCancellationTokenSource` — キャンセル後に世代を差し替えて再利用できる `CancellationTokenSource` ラッパー（`Generation`・`GenerationChanged` イベント・Fluent `Cancel` / `CancelAfter` / `Reset`・`CancelAndReset`・`CreateLinkedSource`）

任意 R3 アダプタ（`UnityKits.Foundation.R3`）は 2 つの拡張メソッドを公開する。

- `CompositeProgress.ObserveProgress(bool replayCurrent = true)`
- `ReusableCancellationTokenSource.ObserveGeneration(bool replayCurrent = true)`

## 使い方

### DisposableScope

Pure C# 環境（R3 非導入）でも `using` と `AddTo` による LIFO 破棄を簡潔に記述できる。

```csharp
using UnityKits.Foundation.Disposables;

using var scope = new DisposableScope();
scope
    .Add(() => CleanupA())
    .Add(state, static s => CleanupB(s));

subscription.AddTo(scope);
```

### CompositeProgress

`IProgress<float>` への転送だけでなく、`ProgressChanged` イベントや `CurrentValue` のみでも利用できる。

```csharp
using UnityKits.Foundation.Progress;

var composite = new CompositeProgress(target)
    .AddChild(out var assets, weight: 3f)
    .AddChild(out var scene, weight: 1f);

composite.ProgressChanged += value => UpdateBar(value);

assets.Report(0.5f);
scene.Report(1f);
```

### ReusableCancellationTokenSource

`Cancel` / `CancelAfter` / `Reset` は自身を返すためチェーンできる。`CancelAndReset` は旧世代のキャンセルと新世代への差し替えを原子的に行い、新しい `CancellationToken` を返す。

```csharp
using UnityKits.Foundation.Threading;

using var cts = new ReusableCancellationTokenSource();
cts.CancelAfter(TimeSpan.FromSeconds(5));

var nextToken = cts.CancelAndReset();
using var linked = cts.CreateLinkedSource(externalToken);
```

### R3 任意アダプタ

```csharp
using R3;
using UnityKits.Foundation.Progress;
using UnityKits.Foundation.Threading;

progress.ObserveProgress().Subscribe(v => UpdateBar(v)).AddTo(disposables);
cts.ObserveGeneration().Subscribe(token => StartWork(token)).AddTo(disposables);
```

## テスト

Pure C# の単体テスト正本は .NET ソリューション側に一本化している。Unity 側にはランタイム疎通を確認する最小スモークテストのみを置く。

```bash
dotnet test Foundation/Foundation.slnx
```
