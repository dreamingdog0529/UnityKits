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

DLL の再発行は、.NET 側の語彙や公開 API を変える変更と常に対にする。同じ変更の中でバージョンを上げ、`task publish-unity` で UnityKits.SignalRouter.* の DLL 一式をローカルフィードへ再発行し、新規の消費プロジェクトでコンパイルできることを確認する。語彙を変えた場合は、この文書の移行ノートへ旧名と新名の対応を同じ変更で追記する。

## 移行ノート

### 0.4.0

カーネルの表面を `SignalRouterKernel` へ寄せ、記録と再生の受け口を Sessions 側へ揃えた。

| 旧名 | 新名 |
|---|---|
| KernelRuntime | SignalRouterKernel |
| KernelOptions | SignalRouterOptions |
| IExternalSideEffectExecutor | ISideEffectExecutor |
| UnityExternalSideEffectExecutorBase | SideEffectExecutorBase |
| DurableEvidenceCoordinator | DurableSessionRecorder |
| IArtifactStore | ISessionStore |
| IIngressSource | IInvocationSource |
| ReplayDriver | SessionReplayer |
| ReplayPreScan | SessionReplayer.Inspect |

### 0.2.2

0.2.1 から公開語彙を変えた。記録形式に変更は無い。

| 旧名 | 新名 |
|---|---|
| Pump | Advance |
| UnityPumpHost | UnityAdvanceHost |
| Effect | SideEffect |
| EffectRequest | SideEffectRequest |
| IEffectExecutor | ISideEffectExecutor |
| UnityEffectExecutorBase | SideEffectExecutorBase |
| Completeness | Coverage |
| CapabilityContract | CapabilityDescriptor |
| CapabilityContractRef | CapabilityId |
| CapabilityContractDescriptor | CapabilityDescriptor |
| RegisterCapabilityContract | RegisterCapability |
| CapabilityInvocation.Contract | CapabilityInvocation.Capability |
| EvidenceSemantics | EvidenceRules |
| PredicateCatalog | FieldSchemaTable |
| PredicateContractId | RecordedPredicateDescriptor |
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
- 決定性: カーネルと述語の評価と状態の符号化の公開操作は、注入された時計の読みを含め、同じ入力からは常に同じ結果を返す。例外はアダプタが実装する ISideEffectExecutor で、ここが非決定的な境界になる

### 世界の組み立て

カーネルの生成には `SignalRouterOptions` を渡す。時計と状態コーデックには既定があるので、差し替える場合だけ指定する。主体とセキュリティドメインの対応は `SecurityOptions`、秘匿用の鍵は `RedactionOptions` で渡す。ノードとケイパビリティの登録は `Registry` から行い、開始は `Start` へ副作用の実行側を渡す。

```csharp
// 記録を使う場合は、保存先を持つ記録役を Recorder へ渡す。渡さなければ記録は残らない
var recorder = new DurableSessionRecorder(new FileSessionStore("sessions"));

var options = new SignalRouterOptions
{
    Clock = new ManualClock(),
    Recorder = recorder,
    Security = new SecurityOptions(
        defaultRecordDomain: "record-domain",
        principalDomains: new Dictionary<string, string>
        {
            [Principal.WellKnownKinds.AgentSession] = "agent-domain",
        }),
    Redaction = new RedactionOptions(new byte[] { 1, 2, 3, 4 }),
};
var kernel = new SignalRouterKernel(options);

// 登録は Registry から行う。ケイパビリティの宣言が先で、ノードは宣言済みのケイパビリティを参照する
var invoke = new CapabilityId("Invoke");
kernel.Registry.RegisterCapability(new CapabilityDescriptor(invoke, ArgumentSchema.Empty, precondition: null, completionProfile: "Applied", postcondition: null));
var saveNode = kernel.Registry.RegisterNode(new NodeRegistration("save", NodeRole.Button, parent: null,
    ImmutableArray.Create(new NodeAttribute("label", FieldValue.Of("Save"))),
    ImmutableArray.Create(new CapabilityDeclaration(invoke, initiallyAvailable: true)),
    new ExposurePolicy(ImmutableArray.Create("agent-domain", "record-domain"))));

kernel.Start(executor);
```

状態の公開に使うソースは、あらかじめ `Registry.RegisterStateSource` で宣言しておく。

### 呼び出しの投入と状態の公開

```csharp
// 宛先は著者キーでも指定できる。戻り値は、カーネル側で割り当てられた操作 ID
var operation = kernel.Submit(new InvocationRequest(invoke, TargetReference.ForKey("save"), InvocationPayload.Empty,
    new InvocationContext(new Principal(Principal.WellKnownKinds.AgentSession, "agent-1"))));

// ノード ID で宛先を指定し、引数を辞書で渡す形もある
kernel.Submit(saveNode, invoke, new Dictionary<string, FieldValue> { ["value"] = FieldValue.Of("x") });

// 投入した操作の結果は、操作 ID で引く
var answer = kernel.GetOperation(operation);

// 状態の公開は、宣言済みのソースへ文書を差し替える
kernel.PublishSourceDocument(new SourcePublication("inventory",
    new SourceDocument(ImmutableArray.Create(new NamedField("count", FieldValue.Of(3L))))));

// 処理は Advance を呼ぶたびに進む。間隔はホストが決める
kernel.Advance(new AdvanceBudget(64, long.MaxValue, new LogicalTime(100), FramePhase.Update));
```

### 副作用の実行側

副作用の実体はアダプタ側が持ち、`ISideEffectExecutor` として `Start` へ渡す。`Attach` で完了報告用の sink を受け取り、`Execute` の戻り値で要求を引き受けるかどうかを返す。非同期に終える要求は、完了時に sink へ報告する。

```csharp
public sealed class MyExecutor : ISideEffectExecutor
{
    private ISideEffectCompletionSink _sink;

    public void Attach(ISideEffectCompletionSink sink) => _sink = sink;

    public void Detach() => _sink = null;

    // その場で終えられる要求は結果を戻り値で返し、長くかかる要求は引き受けだけを返す
    public SideEffectResolution Execute(SideEffectRequest request)
    {
        Requests.Add(request);
        return SideEffectResolution.Accepted();
    }

    public void RequestCancel(OperationId operationId) { }

    // 引き受けた要求が終わったら、完了を sink へ報告する
    public void Complete(SideEffectRequest request)
    {
        _sink.ReportCompletion(new SideEffectCompletion(request.OperationId, SideEffectResolution.Succeeded()));
    }
}
```

### 記録と再生

記録の開始と終了は `Recording` の `Start` と `Stop` で指示し、成否は `IRecordingObserver` へ届く。記録役を渡していないカーネルでは記録は使えない。

再生は Sessions の `SessionReplayer` が担う。`ReplayAsync` は保存先から記録を読み、再生環境を作るファクトリを受けて実行する。実行前に `Inspect` で記録を走査して `ReplayPlan` を作り、実行できる状態かを確認してから `ExecuteAsync` へ渡すこともできる。

```csharp
// 開始と終了は Recording から指示する
var recording = kernel.Recording.Start(new RecordingOpenRequest("default", "record-default"), observer);
kernel.Recording.Stop(recording, observer);

// 再生は、保存先とセッション ID と再生環境のファクトリを渡す
var replayer = new SessionReplayer();
var report = await replayer.ReplayAsync(store, sessionId, environmentFactory);
```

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

名前空間は UnityKits.SignalRouter.Unity。Unity 側のノード源と入力源と副作用の実行を基底クラスから作り、`UnitySignalRouterHost` で実行時を組み立てて `Start` で始める。

```csharp
var host = UnitySignalRouterHost.Create();
var registry = host.Kernel.Registry;

// 標準の UI 操作は UiCapabilities の記述子をそのまま登録する
registry.RegisterCapability(UiCapabilities.InvokeDescriptor());
registry.RegisterCapability(UiCapabilities.SetValueDescriptor());
registry.RegisterCapability(UiCapabilities.CloseDescriptor());

// ノードの登録で、その要素が持つケイパビリティと公開先が決まる
registry.RegisterNode(new NodeRegistration("save-button", NodeRole.Button, parent: null, attributes, capabilities, exposurePolicy));

host.Start();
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

- SignalRouterOptions に渡す単調時計、SecurityOptions の主体とドメインの対応、RedactionOptions の秘匿用の鍵を用意する
- INodeSource と ISideEffectExecutor を実装し、起動時の登録と副作用の実行を担う。外部からの投入を別コンポーネントに分けたい場合は IInvocationSource も実装する
- 記録の保存先として ISessionStore を用意し、DurableSessionRecorder を SignalRouterOptions の Recorder へ渡す。渡さなければ NullSessionRecorder が使われ、記録は残らない。Unity アダプタでは UnitySignalRouterOptions の SessionStore で保存先を差し替えられる
