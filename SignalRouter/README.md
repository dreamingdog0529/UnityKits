# UnityKits.SignalRouter

UI操作のシミュレーションとリプレイを担うパッケージ

## 概要

UI 操作を構造化コマンドとして扱うライブラリ。操作を記録してそのまま再生できるので、デバッグが再現可能になる。主な入り口は CLI で、コアは Pure C# で書かれている。

世界の側は、操作対象をノードとして登録し、できる操作をケイパビリティとして宣言する。カーネルは投入された呼び出しを順に処理し、副作用の実行はアダプタ側に委ねる。記録は成果物として残り、再生は記録を別の環境で流して意味の比較で突き合わせる。同じ入力からは常に同じ結果が返ることが設計の中心にある。

0.4.0 で公開表面を全面的に作り替えた。旧 API と旧記録形式との互換は無い。移行の対応は末尾の移行ノートにまとめた。

## 入れ方

コアは NuGet から参照する。バージョンは 0.4.0 で、ローカルのフィードから配布している。パッケージは1つだけである。

- UnityKits.SignalRouter — カーネル、標準ホスト、記録、リプレイ

CLI は .NET ツールとして入れる。ツール名は signalrouter。

Unity adapter は UPM で入れる。

```json
"com.dreamingdog0529.signalrouter.unity": "https://github.com/dreamingdog0529/UnityKits.git?path=/Packages/SignalRouter.Adapter.Unity"
```

Unity 側のアセンブリは UnityKits.SignalRouter.dll を precompiled 参照として期待する。DLL は NuGetForUnity 経由で UnityKits.SignalRouter パッケージをプロジェクトへ入れることで揃う。

DLL の再発行は、.NET 側の語彙や公開 API を変える変更と常に対にする。同じ変更の中でバージョンを上げ、UnityKits.SignalRouter をローカルフィードへ再発行し、新規の消費プロジェクトでコンパイルできることを確認する。語彙を変えた場合は、この文書の移行ノートへ旧名と新名の対応を同じ変更で追記する。バージョンの単一の真実はリポジトリ内の VERSION ファイルで、.NET アセンブリと Unity パッケージの package.json が一致していることはテストで検証する。

## 使い方

### 用語集

- Node: 操作対象の単位。画面上の要素をカーネルへ登録したもので、呼び出しの宛先になる
- Capability: ノードに対してできる操作の宣言。呼び出しはケイパビリティを単位に行う
- Evidence: 実行の過程で確定した事実の記録。記録と再生は証拠を単位に突き合わせる
- Tick: カーネルの処理を進める操作。ホストがフレームやティックの間隔を決めて呼ぶ
- SideEffect: カーネルの外で起きる実際の変更。実行はアダプタ側が担う唯一の非決定的な境界で、ISideEffectExecutor が受け口になる
- Coverage: 観測が対象範囲をどこまで覆えているかを表す表。覆えていない範囲は理由とともに残る
- StatePredicate: 観測に対する条件式。閉じた構文木で表し、記録へ埋め込める形で保持する
- 決定性: カーネルの公開操作は、同じ入力からは常に同じ結果を返す。時刻はカーネル内部の論理カウンタだけで表し、壁時計は使わない

### 世界の組み立て

カーネルの生成に必須の指定は無い。ノードとケイパビリティと状態ドキュメントの登録はビルダーで行う。

```csharp
var builder = SignalKernel.CreateBuilder();
builder.AddInvokeNode("title.start");
builder.AddStateDocument("game.state", doc => doc.AddInt32("score").AddInt32("hp"));

using SignalKernel kernel = builder.Build();
kernel.Start(SideEffectExecutor.Create(request => SideEffectResult.Succeeded()));
```

動的なノードは開始後にも登録できる。戻り値を破棄すると登録が解除される。

```csharp
using IDisposable registration = kernel.Nodes.Register(descriptor);
```

### 呼び出しの投入と状態の公開

```csharp
kernel.State.Publish("game.state", w => w.Set("score", 10).Set("hp", 100));
OperationId operationId = kernel.Submit("title.start", "invoke");
kernel.Tick();

OperationResult result = kernel.GetOperation(operationId);
StateSnapshot snapshot = kernel.State.GetSnapshot();
```

処理は Tick を呼ぶたびに進む。ホストがフレームやティックの間隔を決める。非同期の副作用の完了は、次の Tick で操作 ID の順に取り込まれる。

### 副作用の実行側

副作用の実体はアダプタ側が持ち、ISideEffectExecutor として渡す。同期で完結する処理はデリゲートから作れる。

```csharp
kernel.Start(SideEffectExecutor.Create(request =>
    request.NodeId == "title.start"
        ? SideEffectResult.Succeeded()
        : SideEffectResult.NotCovered($"Unknown node '{request.NodeId}'.")));
```

結果の分類は Succeeded、Failed、Rejected、Refused、NotCovered の5つで固定されている。NotCovered は理由なしには作れない。

### 標準ホストと CLI

稼働中のゲームへ CLI から接続する場合は、標準ホスト SignalRouterHost を使う。ホストはループバック専用の HTTP で受け付け、要求はゲーム側のフレームループが host.Tick() を呼ぶ中でだけ処理する。受信スレッドがカーネルに触れることは無い。

```csharp
using SignalRouter.Hosting;

_host = SignalRouterHost.StartNew(
    configure: builder =>
    {
        builder.AddInvokeNode("title.start");
        builder.AddStateDocument("game.state", doc => doc.AddInt32("score"));
    },
    execute: request => SideEffectResult.Succeeded());

// フレームごと
_host.State.Publish("game.state", w => w.Set("score", score));
_host.Tick();
```

開始時に接続ファイルが書かれ、終了時に消える。既定の置き場はカレントディレクトリ直下の .signalrouter/connection.json で、環境変数 SIGNALROUTER_CONNECTION_FILE と SignalRouterHostOptions.ConnectionFilePath で上書きできる。Unity では SignalRouterHostBehaviour が既定の置き場を解決する。Editor ではプロジェクト直下の .signalrouter/connection.json、Player では Application.persistentDataPath 直下の signalrouter.json になる。

認証はセッションごとに生成される Bearer トークンで、接続ファイルにだけ書かれる。CLI の接続先の解決順は、コマンドラインの指定、環境変数、接続ファイルの順。接続ファイルはカレントディレクトリから上位へ探索し、記録されたプロセスが生きていないファイルは残留として明示的にエラーにする。

```bash
signalrouter status
signalrouter nodes
signalrouter state
signalrouter invoke title.start
signalrouter operations
signalrouter record start
signalrouter record stop
signalrouter replay <recording>
```

終了コードは、成功が 0、ホスト側の失敗を含むエラーが 1、使い方が誤っている場合が 2。replay はホストへ接続せず、記録からカーネル構成を復元して直接実行する。

### 記録と再生

記録は稼働中のカーネルへいつでも着脱できる。記録を途中から始めた場合は、開始時点の状態とノード一覧がベースラインとして記録され、カバレッジの欠けが理由つきで残る。

```csharp
using RecordingSession recording = kernel.StartRecording("session.srec");
RecordingSummary summary = recording.Stop();
```

再生は ReplayRunner が担い、記録された実行と再演を突き合わせて、最初に一致しなかった箇所で止まり型つきの差分を返す。記録の要約だけを見たい場合は EvidenceReader.ReadSummary を使う。

記録形式は NDJSON の formatVersion 2 で、旧形式の記録は IncompatibleFormat として明示的に拒否する。

## Unity アダプタ

名前空間は UnityKits.SignalRouter.Adapter.Unity。接着層は SignalRouterHostBehaviour と接続ファイルの既定パス解決だけである。

```csharp
var behaviour = gameObject.AddComponent<SignalRouterHostBehaviour>();
behaviour.StartHost(
    builder => builder.AddInvokeNode("title.start"),
    request => SideEffectResult.Succeeded());
```

StartHost は接続ファイルの置き場を Unity 向けの既定で解決し、毎フレーム host.Tick() を呼び、破棄時にホストを終了する。自分で生成した SignalRouterHost を Bind することもできる。

## 振る舞い

テストで固定している契約。

- 同じ手順を流すと同じ答えと同じイベント列が返る。状態の正規化符号化は、インスタンスや入力順に依らずバイト単位で決定的
- 記録したセッションは双子の環境で再生でき、全て一致すれば等しいと判定される。差異が注入されると、最初に一致しなかった比較で止まり、型つきの差分が返る
- 結果の分類は仕様表に沿って固定されている。観測が覆えていないことを表す結果は理由なしには作れない
- アダプタは TCK のハーネスを通すことで適合とみなす
- 各アセンブリの公開 API はスナップショットで固定されており、変更はテストの失敗として現れる
- バージョンは VERSION ファイルと .NET アセンブリと Unity パッケージで一致することがテストで検証される

## ホスト側の作業

- ノードとケイパビリティと状態ドキュメントをビルダーで登録する
- ISideEffectExecutor で副作用の実行を担う
- フレームごとに状態を公開し、Tick を呼ぶ。標準ホストを使う場合は SignalRouterHost がカーネルを保持する

## 移行ノート

### 0.4.0

0.2.2 から公開表面を全面的に作り替えた。旧 API と旧記録形式との互換は無い。

| 旧名 | 新名 |
|---|---|
| UnityKits.SignalRouter.Core / Recording / Replay | UnityKits.SignalRouter |
| KernelRuntime | SignalKernel |
| KernelOptions | SignalKernelOptions |
| Bootstrap / Registry | SignalKernelBuilder / SignalKernel.Nodes |
| Ingress | SignalKernel.Submit / SignalRouterHost.Submit |
| Advance | Tick |
| IExternalSideEffectExecutor | ISideEffectExecutor |
| 完了シンクと Permit | ISideEffectExecutor の戻り値 |
| EvidenceCut | EvidenceEntry |
| Seal | 記録フッターのチェックサム検証 |
| Materialization | StateSnapshot |
| Predicate | StatePredicate |
| ReplayDriver | ReplayRunner |
| ReplayPreScan | EvidenceReader.ReadSummary |
| ゲートウェイへの HTTP 接続 | SignalRouterHost |
| UnityAdapterHost / UnityAdvanceHost | SignalRouterHostBehaviour |
| UnityNodeSourceBase / UnityIngressSourceBase / UnityExternalSideEffectExecutorBase | SignalKernelBuilder / SignalRouterHost / ISideEffectExecutor |
| 記録形式 formatVersion 1 | formatVersion 2 |

あわせて、識別子のラッパー型は OperationId と ContentHash だけになり、人間が書く名前は文字列、順序のカウンタは long になった。セキュリティドメインと主体の概念は削除し、相関は任意の文字列で持つ。

### 0.2.2

0.2.1 から公開語彙を変えた。記録形式に変更は無い。

| 旧名 | 新名 |
|---|---|
| Pump | Advance |
| UnityPumpHost | UnityAdvanceHost |
| Effect | SideEffect |
| EffectRequest | SideEffectRequest |
| IEffectExecutor | IExternalSideEffectExecutor |
| UnityEffectExecutorBase | UnityExternalSideEffectExecutorBase |
| Completeness | Coverage |
| CapabilityContract | Capability |
| CapabilityContractRef | CapabilityRef |
| CapabilityContractDescriptor | CapabilityDescriptor |
| RegisterCapabilityContract | RegisterCapability |
| CapabilityInvocation.Contract | CapabilityInvocation.Capability |
| EvidenceSemantics | EvidenceRules |
| PredicateCatalog | FieldSchemaTable |
| PredicateContractId | RecordedPredicateId |
| PredicateContracts | RecordedPredicates |
| CanonicalStateCodec | DeterministicStateCodec |
| PredicateEvaluator | DeterministicPredicateEvaluator |

あわせて、フレームが開いていない LateUpdate を例外にせず受け流す形にした。非同期ブートの途中でホストを有効化しても、初回フレームに例外は出ない。
