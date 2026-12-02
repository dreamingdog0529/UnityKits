# SignalRouter

UI操作のシミュレーションとリプレイを担うパッケージ

## 概要

UI 操作を構造化コマンドとして扱うライブラリ。操作を記録してそのまま再生できるので、デバッグが再現可能になる。主な入り口は CLI で、コアは Pure C# で書かれている。

世界の側は、操作対象をノードとして登録し、できる操作をケイパビリティとして宣言する。カーネルは投入された呼び出しをポンプで順に処理し、効果の実行はアダプタ側に委ねる。記録は成果物として残り、再生は記録を別の環境で流して意味の比較で突き合わせる。同じ入力からは常に同じ結果が返ることが設計の中心にある。

## 入れ方

コアは NuGet から参照する。バージョンは 0.2.1 で、ローカルのフィードから配布している。

- SignalRouter.Contracts — 操作と結果の語彙。BCL のみに依存する
- SignalRouter.AdapterSdk — アダプタ作者向けの受け口
- SignalRouter.Kernel — 実行時
- SignalRouter.Recording — 記録の調整
- SignalRouter.Codec.Recording — 記録成果物の読み書き
- SignalRouter.Replay — 再生の実行
- SignalRouter.Comparison — 意味の比較
- SignalRouter.Codec.CanonicalState — 状態の正規化符号化
- SignalRouter.Tck — アダプタの適合性を確かめるキット

CLI は .NET ツールとして入れる。ツール名は signalrouter。

Unity adapter は UPM で入れる。

```json
"com.dreamingdog0529.signalrouter.unity": "https://github.com/dreamingdog0529/UnityKits.git?path=/SignalRouter/src/SignalRouter.Unity/Assets/SignalRouter.Adapter.Unity"
```

Unity 側のアセンブリはコアの DLL を precompiled 参照として期待する。UPM 側に依存宣言は無いので、NuGet 側で揃えた DLL をプロジェクトに置いておく必要がある。

## 使い方

### 世界の組み立て

カーネルの生成には、単調時計と秘匿用の鍵と、主体とセキュリティドメインの対応と、記録用のドメインが要る。ノードとケイパビリティの登録は起動時に行う。

```csharp
var kernelOptions = new KernelOptions(new ManualClock(), new byte[] { 9, 9, 9, 9 },
    ValueArray<PrincipalDomainBinding>.From(new[] { new PrincipalDomainBinding(Principal.WellKnownKinds.AgentSession, agentDomain) }),
    recordDomain, canonicalStateCodec: new CanonicalStateCodec());
var runtime = new KernelRuntime(new RuntimeIncarnationId("incarnation-1"), kernelOptions, coordinator);

runtime.Bootstrap.RegisterCapabilityContract(new CapabilityContractDescriptor(invoke, ArgumentSchema.Empty, precondition: null, applied, postcondition: null));
runtime.Bootstrap.RegisterNode(new NodeRegistration(new AuthorKey("save"), NodeRole.Button, parent: null,
    ValueArray<NodeAttribute>.From(new[] { new NodeAttribute("label", FieldValue.Of("Save"), Sensitivity.Standard) }),
    ValueArray<CapabilityDeclaration>.From(new[] { new CapabilityDeclaration(invoke, initiallyAvailable: true) }),
    new ExposurePolicy(ValueArray<SecurityDomainId>.From(new[] { agentDomain, recordDomain }))));
runtime.Start(executor);
```

記録を使う場合は、成果物の置き場を持つ DurableEvidenceCoordinator を生成時に渡す。渡さなければ記録は使えない。

### 呼び出しの投入と状態の公開

```csharp
runtime.Ingress.Submit(new IntentSubmission(new RequestId(request), invoke,
    TargetReference.ForKey(new AuthorKey("save")), InvocationPayload.Empty,
    new IdentityEnvelope(agent, IngressPath.InProcessApi, Provenance.Automation, Causality.Root()), observer: null));

runtime.Ingress.PublishSourceDocument(new SourcePublication(new StateSourceKey("inventory"),
    new SourceDocument(ValueArray<NamedField>.From(new[] { new NamedField("count", FieldValue.Of(count)) })), causation));

runtime.Pump(new PumpBudget(64, long.MaxValue, new LogicalTime(now), FramePhase.Update));
```

処理は Pump を呼ぶたびに進む。ホストがフレームやティックの間隔を決める。

### 効果の実行側

効果の実体はアダプタ側が持ち、IEffectExecutor として渡す。受け取った要求を引き受けるか返し、完了は sink へ報告する。

```csharp
public EffectAdoption Execute(EffectRequest request)
{
    Requests.Add(request);
    return EffectAdoption.Adopted;
}

// 完了時
sink.ReportCompletion(new EffectCompletion(request.Permit,
    EffectResolution.Succeeded(new CompletionEvidence(applied, CompletionEvidenceKind.Applied, default)), continuations: null));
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

名前空間は SignalRouter.Adapter.Unity。Unity 側のノード源と入力源と効果実行を基底クラスから作り、UnityAdapterHost.Create で実行時を組み立てて Start で始める。

```csharp
bootstrap.RegisterCapabilityContract(UiCapabilities.InvokeDescriptor());
bootstrap.RegisterCapabilityContract(UiCapabilities.SetValueDescriptor());
bootstrap.RegisterCapabilityContract(UiCapabilities.CloseDescriptor());
bootstrap.RegisterNode(new NodeRegistration(buttonKey, NodeRole.Button, parent: null, attributes, capabilities, exposurePolicy));
```

UI 用のケイパビリティは UiCapabilities に定義されており、呼び出しと値の設定と閉じる操作の3つ。CLI から操作したい場合は GatewayHost でゲートウェイを立て、接続ファイル経由で CLI につなぐ。

現時点でゲームへの組み込み実例は無く、Unity 側の使い方の実例はパッケージ内のサンプルとテストになる。

## 振る舞い

テストで固定している契約。

- 同じ手順を流すと同じ答えと同じイベント列が返る。状態の正規化符号化は、インスタンスや入力順に依らずバイト単位で決定的
- 記録したセッションは双子の環境で再生でき、全て一致すれば等しいと判定される。差異が注入されると、最初に一致しなかった比較で止まり、型つきの差分が返る
- 結果の分類は仕様表に沿って固定されている。記録の不完全を表す結果は理由なしには作れない
- アダプタは TCK のハーネスを通すことで適合とみなす。不正なハーネスは拒否される
- 各アセンブリの公開 API はスナップショットで固定されており、変更はテストの失敗として現れる

## ホスト側の作業

- KernelOptions に渡す単調時計、秘匿用の鍵、主体とドメインの対応、記録用ドメインを用意する
- INodeSource と IIngressSource と IEffectExecutor を実装し、起動時の登録と効果の実行を担う
- 記録の成果物の置き場として IArtifactStore を用意する。Unity アダプタでは、証拠の調整役を渡さなければメモリ上の置き場が使われ、その場合は記録は永続化されない
- CLI から操作する場合は IGatewayWorld を実装して GatewayHost を立てる。接続ファイルとトークンの発行はゲートウェイ側が行う
