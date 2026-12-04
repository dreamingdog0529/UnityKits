# UnityKits.SignalRouter

UI操作のシミュレーションとリプレイを担うパッケージ

## 概要

UI 操作を構造化コマンドとして扱うライブラリ。操作を記録してそのまま再生できるので、デバッグが再現可能になる。主な入り口は CLI で、コアは Pure C# で書かれている。

世界の側は、操作対象をノードとして登録し、できる操作をケイパビリティとして宣言する。カーネルは投入された呼び出しを順に処理し、副作用の実行はアダプタ側に委ねる。記録は成果物として残り、再生は記録を別の環境で流して意味の比較で突き合わせる。同じ入力からは常に同じ結果が返ることが設計の中心にある。

## 構成

CLI はカーネルを持たず、HTTP ゲートウェイ越しに実行中のホストへ接続する。Unity 側の組み立ては `UnitySignalRouterHost` が担う。

```mermaid
flowchart LR
    CLI["CLI (signalrouter)"] -->|HTTP| HttpHost["SignalRouterHttpHost"]
    HttpHost --> Kernel["SignalRouterKernel"]
    UnityHost["UnitySignalRouterHost"] --> Kernel
    Kernel --> Executor["ISideEffectExecutor"]
    Kernel --> Recorder["ISessionRecorder"]
```

```mermaid
classDiagram
    class SignalRouterKernel {
        +Start(executor)
        +Submit(request) OperationId
        +Advance(budget) AdvanceReport
        +Recording IRecordingController
    }
    class SignalRouterOptions
    class IMonotonicClock
    class ManualClock
    class IDeterministicStateCodec
    class DeterministicStateCodec
    class ISessionRecorder
    class INodeSource
    class NodeSourceBase
    class ISideEffectExecutor
    class SideEffectExecutorBase
    class ControlCatalog
    class UnitySignalRouterHost
    class UnityAdvanceHost
    class SignalRouterHttpHost
    class ISessionStore
    class FileSessionStore
    class InMemorySessionStore
    class SessionReplayer
    SignalRouterKernel --> SignalRouterOptions : 生成時
    SignalRouterKernel --> IMonotonicClock
    SignalRouterKernel --> IDeterministicStateCodec
    SignalRouterKernel --> ISessionRecorder : 記録
    IMonotonicClock <|.. ManualClock
    IDeterministicStateCodec <|.. DeterministicStateCodec
    INodeSource <|.. NodeSourceBase
    NodeSourceBase <|-- ControlCatalog
    ISideEffectExecutor <|.. SideEffectExecutorBase
    ISideEffectExecutor <|.. ControlCatalog
    UnitySignalRouterHost --> SignalRouterKernel : 組み立て
    UnitySignalRouterHost o-- INodeSource : AddNodeSource
    UnitySignalRouterHost --> UnityAdvanceHost
    SignalRouterHttpHost --> SignalRouterKernel : 公開
    ISessionStore <|.. FileSessionStore
    ISessionStore <|.. InMemorySessionStore
    SessionReplayer ..> ISessionStore : ReplayAsync
```

カーネルはノードとケイパビリティの登録を受け、投入された呼び出しを `Advance` で進める。副作用の実行はアダプタ側の `ISideEffectExecutor` へ委ねる。

## 入れ方

コアは NuGet から参照する。バージョンは 0.4.0 で、ローカルのフィードから配布している。

- UnityKits.SignalRouter — カーネル本体と操作語彙、アダプタ向け受け口
- UnityKits.SignalRouter.Sessions — セッション記録と再生、意味の比較
- UnityKits.SignalRouter.Http — 実行中のホストへ接続する HTTP ゲートウェイ
- UnityKits.SignalRouter.Tck — アダプタ適合検証用のテストスイート

CLI は .NET ツールとして入れる。ツール名は signalrouter。

Unity adapter は UPM で入れる。

```json
"com.dreamingdog0529.signalrouter": "https://github.com/dreamingdog0529/UnityKits.git?path=/SignalRouter/Unity"
```

Unity 側のアセンブリはコアの DLL を precompiled 参照として期待する。UPM 側に依存宣言は無いので、NuGet 側で揃えた DLL をプロジェクトに置いておく必要がある。

DLL の再発行は、.NET 側の語彙や公開 API を変える変更と常に対にする。同じ変更の中でバージョンを上げ、 で UnityKits.SignalRouter.* の DLL 一式をローカルフィードへ再発行し、新規の消費プロジェクトでコンパイルできることを確認する。語彙を変えた場合は、この文書の移行ノートへ旧名と新名の対応を同じ変更で追記する。

## 移行ノート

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


## 使い方

### 用語集

- Node: 操作対象の単位。画面上の要素をカーネルへ登録したもので、呼び出しの宛先になる
- Capability: ノードに対してできる操作の宣言。呼び出しはケイパビリティを単位に行う
- Evidence: 実行の過程で確定した事実の記録。記録と再生は証拠を単位に突き合わせる
- Advance: カーネルの処理を進める操作。ホストがフレームやティックの間隔を決めて呼ぶ
- SideEffect: カーネルの外で起きる実際の変更。実行はアダプタ側が担う
- Coverage: 観測が対象範囲をどこまで覆えているかを表す表。覆えていない範囲は理由とともに残る
- Predicate: 観測に対する条件式。閉じた構文木で表し、記録へ埋め込める形で保持する
- 決定性: カーネルと述語の評価と状態の符号化の公開操作は、注入された時計の読みを含め、同じ入力からは常に同じ結果を返す。例外はアダプタが実装する IExternalSideEffectExecutor だけで、非決定的な境界であることは External の接頭辞で示す

### 世界の組み立て

カーネルの生成には、単調時計と秘匿用の鍵と、主体とセキュリティドメインの対応と、記録用のドメインが要る。ノードとケイパビリティの登録は起動時に行う。

```csharp
var kernelOptions = new KernelOptions(new ManualClock(), new byte[] { 9, 9, 9, 9 },
    ImmutableArray.CreateRange(new[] { new PrincipalDomainBinding(Principal.WellKnownKinds.AgentSession, agentDomain) }),
    recordDomain, deterministicStateCodec: new DeterministicStateCodec());
var runtime = new KernelRuntime(new RuntimeIncarnationId("incarnation-1"), kernelOptions, NullLogger<KernelRuntime>.Instance, coordinator);

runtime.Bootstrap.RegisterCapability(new CapabilityDescriptor(invoke, ArgumentSchema.Empty, precondition: null, applied, postcondition: null));
runtime.Bootstrap.RegisterNode(new NodeRegistration(new AuthorKey("save"), NodeRole.Button, parent: null,
    ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Save"), Sensitivity.Standard) }),
    ImmutableArray.CreateRange(new[] { new CapabilityDeclaration(invoke, initiallyAvailable: true) }),
    new ExposurePolicy(ImmutableArray.CreateRange(new[] { agentDomain, recordDomain }))));
runtime.Start(executor);
```

記録を使う場合は、成果物の置き場を持つ DurableEvidenceCoordinator を生成時に渡す。渡さなければ記録は使えない。

### 呼び出しの投入と状態の公開

```csharp
runtime.Ingress.Submit(new IntentSubmission(new RequestId(request), invoke,
    TargetReference.ForKey(new AuthorKey("save")), InvocationPayload.Empty,
    new IdentityEnvelope(agent, IngressPath.InProcessApi, Provenance.Automation, Causality.Root()), observer: null));

runtime.Ingress.PublishSourceDocument(new SourcePublication(new StateSourceKey("inventory"),
    new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(count)) })), causation));

runtime.Advance(new AdvanceBudget(64, long.MaxValue, new LogicalTime(now), FramePhase.Update));
```

処理は Advance を呼ぶたびに進む。ホストがフレームやティックの間隔を決める。

### 副作用の実行側

副作用の実体はアダプタ側が持ち、IExternalSideEffectExecutor として渡す。受け取った要求を引き受けるか返し、完了は sink へ報告する。

```csharp
public SideEffectAdoption Execute(SideEffectRequest request)
{
    Requests.Add(request);
    return SideEffectAdoption.Adopted;
}

// 完了時
sink.ReportCompletion(new SideEffectCompletion(request.Permit,
    SideEffectResolution.Succeeded(new CompletionEvidence(applied, CompletionEvidenceKind.Applied, default)), continuations: null));
```

### 記録と再生

記録は Runtime.Recording の OpenRecording と CloseRecording で開始と終了を指示し、成否は IRecordingObserver に届く。再生は ReplayDriver が担い、1つのドライバは1回だけ実行できる。再生の前に ReplayPreScan で記録を走査し、環境のマニフェストと照合する。

## CLI

CLI は起動中のゲートウェイへの HTTP クライアントで、プロセス内でカーネルを持たない。

```bash
signalrouter nodes
signalrouter invoke <id>
signalrouter set <id> <value>
signalrouter record start
signalrouter record stop
signalrouter replay
```

接続先の解決順は、コマンドラインの指定、環境変数、現在のフォルダの signalrouter.json の順。環境変数は SIGNALROUTER_URL、SIGNALROUTER_TOKEN、SIGNALROUTER_CONNECTION_FILE。ファイルには token と、url か port を書く。

コマンドは、世界の読み取りに nodes と node と request、操作に invoke と set と close、記録に record start と record stop、再生に replay がある。replay に記録の指定が無ければ、ゲートウェイが最後に記録したものを使う。終了コードは、成功が 0、ゲートウェイ側の失敗を含むエラーが 1、使い方が誤っている場合が 2。

## Unity アダプタ

名前空間は UnityKits.SignalRouter.Unity。Unity 側のノード源と入力源と副作用の実行を基底クラスから作り、UnitySignalRouterHost で実行時を組み立てて Start で始める。

```csharp
// 標準の UI 操作は UiCapabilities の記述子をそのまま登録する
bootstrap.RegisterCapability(UiCapabilities.InvokeDescriptor());
bootstrap.RegisterCapability(UiCapabilities.SetValueDescriptor());
bootstrap.RegisterCapability(UiCapabilities.CloseDescriptor());

// ノードの登録で、その要素が持つケイパビリティと公開先が決まる
bootstrap.RegisterNode(new NodeRegistration(buttonKey, NodeRole.Button, parent: null, attributes, capabilities, exposurePolicy));
```


現時点でゲームへの組み込み実例は無く、Unity 側の使い方の実例はパッケージ内のサンプルとテストになる。

## 振る舞い

テストで固定している契約。

- 同じ手順を流すと同じ答えと同じイベント列が返る。状態の正規化符号化は、インスタンスや入力順に依らずバイト単位で決定的
- 記録したセッションは双子の環境で再生でき、全て一致すれば等しいと判定される。差異が注入されると、最初に一致しなかった比較で止まり、型つきの差分が返る
- 結果の分類は仕様表に沿って固定されている。観測が覆えていないことを表す結果は理由なしには作れない
- アダプタは TCK のハーネスを通すことで適合とみなす。不正なハーネスは拒否される
- 各アセンブリの公開 API はスナップショットで固定されており、変更はテストの失敗として現れる

## ホスト側の作業

- KernelOptions に渡す単調時計、秘匿用の鍵、主体とドメインの対応、記録用ドメインを用意する
- INodeSource と IIngressSource と IExternalSideEffectExecutor を実装し、起動時の登録と副作用の実行を担う
- 記録の成果物の置き場として IArtifactStore を用意する。Unity アダプタでは、証拠の調整役を渡さなければメモリ上の置き場が使われ、その場合は記録は永続化されない
