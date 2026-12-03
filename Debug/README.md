# UnityKits.Debug

デバッグ情報の登録と取得を担うパッケージ

## 概要

機能ごとのデバッグ状態、操作できる要素、エンティティを、同じ形で登録し取得するためのパッケージ。ホストはセクションの出し手と操作要素とエンティティを DI に登録し、取得側は登録済みのものをまとめて受け取る。

集約の形はパッケージに置かない。出し手の CaptureSnapshot は JsonElement を返し、並べてスナップショットにするのはホスト側の仕事になる。

型名の語彙は2層に分ける。生成時に決まる制約は Definition、ある時点で取得した値の写しは Snapshot と呼び、実行中の対象そのものは Control と Entity と Section の出し手で表す。

## できること

- 機能ごとのデバッグ状態を名前付きセクションとして出す
- 実行中の対象を操作する要素を、種類ごとの形で登録する
- エンティティを位置と状態の標準形で登録する
- 登録済み要素の写しを JSON で受け渡す

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.debug": "https://github.com/dreamingdog0529/UnityKits.git?path=/Packages/Debug.Unity"
```

System.Text.Json 8.0.5 と Microsoft.Extensions.Logging.Abstractions 8.0.0 を、プロジェクトを開く前に NuGetForUnity で復元しておく必要がある。

## 主な型

名前空間は UnityKits.Debug。

- IDebugSectionProvider — セクションの出し手。SectionName と CaptureSnapshot を持ち、CaptureSnapshot は JsonElement を返す
- IDebugControl — 操作要素の受け口。Id と CaptureSnapshot を持つ
- DebugControlBase — 操作要素の基底。型付きの基底として ButtonControlBase、DialogControlBase、SliderControlBase、ToggleControlBase、SelectControlBase、InputControlBase がある
- DebugControlSnapshot — 要素を取得した時点の写し。Id、種類、可能な操作、実行可否、ラベル、定義、現在の値、値の種類と例をまとめる
- DebugControlDefinition — 要素の定義。SliderDefinition と SelectDefinition があり、JSON では "type" 識別子で区別する
- DebugControlResult — 操作の結果。失敗時はエラーコードと理由をあわせて持つ
- IDebugRegistry<T> / DebugRegistry<T> — 操作要素とエンティティ共通の登録先。登録すると解除用の IDisposable が返る
- IDebugEntity — エンティティの受け口。Id と CaptureSnapshot を持つ
- DebugEntitySnapshot — エンティティを取得した時点の写し。Id、種類、位置、状態を表す文字列を持つ
- DebugEntitySnapshotList — レジストリ全体の取得結果。Capture で一括取得する

## 使い方

### 状態を出す

出し手は IDebugSectionProvider を実装し、セクション名と、JSON 化した状態を返す。

```csharp
using UnityKits.Debug;

public sealed class LocaleDebugSectionProvider : IDebugSectionProvider
{
    private readonly ILocaleService _localeService;

    public LocaleDebugSectionProvider(ILocaleService localeService)
    {
        _localeService = localeService;
    }

    public string SectionName => "locale";

    public JsonElement CaptureSnapshot()
    {
        return JsonSerializer.SerializeToElement(new LocaleDebugSnapshot
        {
            Current = _localeService.CurrentLocaleCode.CurrentValue,
        });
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
                DebugControlResult.NotInteractable,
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

エンティティは IDebugEntity を実装し、CaptureSnapshot でその時点の状態を返す。登録と解除はスコープの開始と破棄に結び付ける。

```csharp
public sealed class PlayerDebugEntityRegistration : IStartable, IDisposable
{
    private readonly IDebugRegistry<IDebugEntity> _registry;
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
builder.Register<IDebugRegistry<IDebugControl>, DebugRegistry<IDebugControl>>(Lifetime.Singleton);
builder.Register<IDebugRegistry<IDebugEntity>, DebugRegistry<IDebugEntity>>(Lifetime.Singleton);

#if DEVELOPMENT_BUILD || UNITY_EDITOR
builder.Register<IDebugSectionProvider, LocaleDebugSectionProvider>(Lifetime.Singleton);
#endif
```

## UnityKits.Debug.UI

登録済みの状態と操作要素をゲーム内のパネルで表示・操作するためのビューア。本体パッケージに含まれている。

名前空間は UnityKits.Debug.UI。

- DebugPanelModel — パネルのモデル。コンストラクタで出し手の一覧と操作レジストリと ILogger を受け取る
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

振る舞いとして、例外を投げる出し手は例外メッセージを持つエラーセクションに劣化し、Refresh 自体は例外を投げない。セクションは出し手の登録順に並ぶ。登録されていない Id への操作は OperationFailed で失敗する。
