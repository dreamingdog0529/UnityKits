# DebugContracts

デバッグ情報の公開契約を担うパッケージ

## 概要

機能ごとのデバッグ状態、操作できる要素、エンティティを、デバッグ用スナップショットへ同じ形で出すための契約。ホストは状態の出し手と操作要素を DI に登録し、スナップショット側は登録済みのものをまとめて受け取る。

集約の形はパッケージに置かない。プロバイダの CaptureState は object を返し、並べてスナップショットにするのはホスト側の仕事になる。

## できること

- 機能ごとのデバッグ状態を名前付きセクションとして出す
- 実行中の対象を操作する要素を、種類ごとの形で登録する
- エンティティを位置と状態の標準形で登録する
- 登録済み要素の記述を JSON で受け渡す

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.debug-contracts": "https://github.com/dreamingdog0529/UnityKits.git?path=/DebugContracts/src/DebugContracts.Unity/Assets/DebugContracts.Unity"
```

System.Text.Json 8.0.5 と Microsoft.Extensions.Logging.Abstractions 8.0.0 を、プロジェクトを開く前に NuGetForUnity で復元しておく必要がある。

## 主な型

名前空間は DebugContracts。

- IDebugStateProvider — 状態の出し手。SectionName と CaptureState を持ち、CaptureState は object を返す
- IDebugControl — 操作要素の受け口。Id と種類と、実行可否と現在の値を持つ
- DebugControlBase — 操作要素の基底。型付きの基底として ButtonControlBase、DialogControlBase、SliderControlBase、ToggleControlBase、SelectControlBase、InputControlBase がある
- DebugControlDescriptor — 要素の記述。Id、種類、可能な操作、実行可否、ラベル、仕様、値の書式をまとめる
- DebugControlSpec — 要素の仕様。SliderSpec と SelectSpec があり、JSON では "type" 識別子で区別する
- DebugControlResult — 操作の結果。失敗時は DebugControlErrorCodes のコードと理由をあわせて持つ
- IDebugControlRegistry / DebugControlRegistry — 操作要素の登録先。登録すると解除用の IDisposable が返る
- IDebugEntity — エンティティの受け口。Id と CaptureState を持つ
- DebugEntityState — エンティティの状態。Id、種類、位置、状態文字列を持つ
- IDebugEntityRegistry / DebugEntityRegistry — エンティティの登録先。登録すると解除用の IDisposable が返る
- DebugEntitiesState — レジストリ全体の取得結果。Capture で一括取得する

## 使い方

### 状態を出す

出し手は IDebugStateProvider を実装し、セクション名と状態オブジェクトを返す。

```csharp
using DebugContracts;

public sealed class LocaleDebugStateProvider : IDebugStateProvider
{
    private readonly ILocaleService _localeService;

    public LocaleDebugStateProvider(ILocaleService localeService)
    {
        _localeService = localeService;
    }

    public string SectionName => "locale";

    public object CaptureState()
    {
        return new LocaleDebugState
        {
            Current = _localeService.CurrentLocaleCode.CurrentValue,
        };
    }
}
```

### 操作要素を登録する

要素は種類に合った基底を継承し、Id を基底へ渡す。実行可否は Interactable、操作の本体は種類ごとのメソッドで上書きする。

```csharp
private sealed class DialogControl : DialogControlBase
{
    public DialogControl(DialogService service, PendingRequest pending)
        : base($"dialog:{pending.Request.Id}")
    {
        _service = service;
        _pending = pending;
    }

    protected override bool Interactable => _service.IsTopmost(_pending);

    protected override DebugControlResult OnClose()
    {
        if (!_service.IsTopmost(_pending))
        {
            return DebugControlResult.Fail(
                DebugControlErrorCodes.NotInteractable,
                "最前面でないダイアログは閉じられない");
        }

        _pending.Close();
        return DebugControlResult.Ok;
    }
}
```

登録はレジストリへ渡し、返ってきた IDisposable を対象の寿命にあわせて保持する。

```csharp
pending.AddRegistration(_controlRegistry.Register(new DialogControl(this, pending)));
```

### エンティティを登録する

エンティティは IDebugEntity を実装し、CaptureState でその時点の状態を返す。登録と解除はスコープの開始と破棄に結び付ける。

```csharp
public sealed class PlayerDebugEntityRegistration : IStartable, IDisposable
{
    private readonly IDebugEntityRegistry _registry;
    private readonly CharacterMotor _motor;
    private IDisposable? _registration;

    public void Start()
    {
        _registration = _registry.Register(new PlayerDebugEntity(_motor.transform));
    }

    public void Dispose()
    {
        _registration?.Dispose();
        _registration = null;
    }
}
```

## 振る舞い

- 同じ Id の要素を重ねて登録すると例外になる
- 登録解除は、解除した登録が指す要素だけを外す。古い登録を破棄しても、同じ Id で登録し直した新しい要素は外れない
- レジストリが返す要素は Id 順に並ぶ
- Interactable が偽の要素は実行されず、本体は呼ばれないまま失敗が返る
- Slider の値はステップへ丸められる。中点はゼロから離れる方向へ寄る
- Toggle が受け付けるのは JSON の真偽値だけ、Select が受け付けるのは候補に挙がった値だけになる
- 要素が対応しない操作コードは失敗として返る

## ホスト側の作業

レジストリは受け手の有無によらず登録し、出し手の登録だけを開発時へ寄せる形が基本になる。次は M4U の登録例。

```csharp
builder.Register<IDebugControlRegistry, DebugControlRegistry>(Lifetime.Singleton);
builder.Register<IDebugEntityRegistry, DebugEntityRegistry>(Lifetime.Singleton);

#if DEVELOPMENT_BUILD || UNITY_EDITOR
builder.Register<IDebugStateProvider, LocaleDebugStateProvider>(Lifetime.Singleton);
#endif
```

## DebugContracts.UI

登録済みの状態と操作要素をゲーム内のパネルで表示・操作するためのビューア。別パッケージで入れる。

```json
"com.dreamingdog0529.debug-contracts.ui": "https://github.com/dreamingdog0529/UnityKits.git?path=/DebugContracts/src/DebugContracts.Unity/Assets/DebugContracts.UI"
```

名前空間は DebugContracts.UI。

- DebugPanelModel — パネルのモデル。コンストラクタでプロバイダ群と操作レジストリと、任意で ILogger を受け取る
- DebugPanelSection — 名前と整形済みテキストを持つセクション
- DebugPanelView — コードで組み立てる uGUI のビュー。Canvas の並び順は 2001 で、隠れた状態で始まる
- DebugControlValueText — 要素の値を表示文字列へ整形する

モデルは Sections と Controls を公開し、Refresh で取り直す。Changed は Refresh のたびに1回流れる。要素の操作は InvokeControl、値の設定は SetControlValue、閉じる操作は CloseControl で行い、結果は DebugControlResult で返る。

```csharp
_model = new DebugPanelModel(_providers, _controlRegistry, _loggerFactory.CreateLogger<DebugPanelModel>());
_root = new GameObject("DebugPanel", typeof(DebugPanelView));
UnityEngine.Object.DontDestroyOnLoad(_root);
_root.GetComponent<DebugPanelView>().Initialize(_model);
```

表示の切り替えは Show、Hide、Toggle で行い、IsVisible で状態を読む。キーを押して切り替える配線はホスト側の選択になる。M4U では F10 で切り替えている。

振る舞いとして、例外を投げるプロバイダは例外メッセージを持つエラーセクションに劣化し、Refresh 自体は例外を投げない。セクションはプロバイダの登録順に並ぶ。登録されていない Id への操作は OperationFailed で失敗する。
