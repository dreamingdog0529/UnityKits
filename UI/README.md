# UnityKits.UI

uGUI の上に置く UI コンポーネント群と画面単位の DI スコープを担う Unity パッケージ。バージョンは `0.3.0`。

## 概要

uGUI の操作モデルと R3 の購読規則に沿って UI コンポーネントを提供する。継続する状態はすべて `ReadOnlyReactiveProperty<T>` で公開し、瞬間イベントは `Observable<Unit>` で公開する。コアは `UnityKits.SignalRouter` と `UnityKits.Navigation` に依存せず、連携は任意アダプタアセンブリに分離している。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.ui": "https://github.com/dreamingdog0529/UnityKits.git?path=/UI/Unity"
```

必須依存は R3、VContainer、Unity uGUI。`UnityKits.SignalRouter`、`UnityKits.Navigation`、`UniTask` は対応する任意アダプタを使う環境でのみ必要になる。

### アセンブリ構成

- `UnityKits.UI` — コアの UI コンポーネントと画面 DI スコープを提供するランタイムアセンブリ。名前空間は `UnityKits.UI`
- `UnityKits.UI.R3` — `com.cysharp.r3` 導入時のみ有効になるオンスクリーンスティック向け R3 拡張アダプタ。名前空間は `UnityKits.UI.R3`
- `UnityKits.UI.SignalRouter` — `com.dreamingdog0529.signalrouter` 導入時のみ有効になる任意アダプタ。名前空間は `UnityKits.UI.SignalRouter`
- `UnityKits.UI.Navigation` — `com.dreamingdog0529.navigation` 導入時のみ有効になる任意アダプタ。名前空間は `UnityKits.UI.Navigation`

## コア API

名前空間は `UnityKits.UI`。

### 主な型

- `RefinedSelectable` — 操作可能 UI の抽象基底。`UIBehaviour` を継承し、`IsInteractable`、`IsInteractableInHierarchy`、`IsInputBlocked`、`AcceptsInput`、`IsHovered`、`IsPressed`、`IsFocused`、`Cancelled`、`Navigation`、`Select()`、`FindNavigationTarget` を備える
- `RefinedButton` — クリックと Submit を担うボタン。`Clicked`、`PerformClick()`、`OnClicked()` を備える
- `RefinedSlider` — 任意範囲の数値入力スライダー。`Value`、`NormalizedValue`、`MinValue`、`MaxValue`、`WholeNumbers`、`FillRect`、`HandleRect`、`Direction`、`SetValue`、`SetNormalizedValue` を備える
- `RefinedScrollbar` — スクロールつまみ。`Value`、`Size`、`HandleRect`、`Direction`、`SetValue` を備える
- `RefinedToggle` — 単独またはグループ所属のトグル。`IsOn`、`Group`、`SetIsOn` を備える
- `RefinedToggleGroup` — トグルの排他選択グループ。`SelectedToggle`、`Members`、`AllowEmptySelection`、`Select`、`ClearSelection` を備える
- `RefinedScrollView` — ドラッグ・ホイール・慣性・弾性・ネスト転送・スクロールバー同期を担うスクロールビュー。`NormalizedPosition`、`Velocity`、`SetNormalizedPosition`、`StopMovement` と階層状態プロパティを備える
- `RefinedGroup` — `CanvasGroup` を必須伴走する階層状態合成コンポーネント。`Alpha`、`Interactable`、`BlocksRaycasts`、`IgnoreParentGroups` を `CanvasGroup` と子孫コントロールへ同期する
- `RefinedScope` — 画面や独立パネル単位の VContainer `LifetimeScope`。`ConfigureScope`、`FindParent`、`InjectSubtree` を備える
- `FocusNavigation` — フォーカス移動設定を表す構造体。静的ファクトリ `Automatic`、`None`、`Explicit` を備える
- `FocusNavigationMode` — フォーカス移動方式の列挙型
- `AxisDirection` — スライダーとスクロールバーで共有する軸方向の列挙型
- `ScrollMovementType` — スクロール端の挙動を表す列挙型

### 型の関係

```mermaid
classDiagram
    class RefinedSelectable {
        +IsInteractable
        +Cancelled
        +Navigation
        +Select()
    }
    class RefinedButton {
        +Clicked
        +PerformClick()
    }
    class RefinedSlider {
        +Value
        +SetValue()
    }
    class RefinedScrollbar {
        +Value
        +Size
        +SetValue()
    }
    class RefinedToggle {
        +IsOn
        +Group
        +SetIsOn()
    }
    class RefinedToggleGroup {
        +SelectedToggle
        +Members
        +Select()
        +ClearSelection()
    }
    class RefinedScrollView {
        +NormalizedPosition
        +HorizontalScrollbar
        +VerticalScrollbar
        +SetNormalizedPosition()
    }
    class RefinedGroup {
        +Alpha
        +Interactable
        +BlocksRaycasts
    }
    RefinedSelectable <|-- RefinedButton
    RefinedSelectable <|-- RefinedSlider
    RefinedSelectable <|-- RefinedScrollbar
    RefinedSelectable <|-- RefinedToggle
    RefinedToggle --> RefinedToggleGroup : Group
    RefinedToggleGroup o-- RefinedToggle : メンバー
    RefinedScrollView --> RefinedScrollbar : 同期
    RefinedGroup ..> RefinedSelectable : 階層状態の合成
    RefinedGroup ..> RefinedScrollView : 階層状態の合成
```

操作系コンポーネントは `RefinedSelectable` を基底とし、状態は R3 の読み取り専用プロパティで公開する。

### 購読と待機

状態の読み取りは `.CurrentValue`、変化の購読は R3 の `.Subscribe(...)` を使う。1 回だけの待機は R3 標準の `FirstAsync` をそのまま使う。`RefinedSelectable` と `RefinedButton` は破棄時に `Cancelled` と `Clicked` を完了させるため、破棄後も待機が残留しない。

```csharp
// 購読は AddTo で自身の寿命に結び、破棄と一緒に解除される
button.Clicked
    .Subscribe(_ => StartGame())
    .AddTo(this);

button.IsPressed
    .Subscribe(pressed => ApplyPressVisual(pressed))
    .AddTo(this);

// 破棄時は Clicked が完了するため、この待機は残留しない
await button.Clicked.FirstAsync(cancellationToken);
```

### 階層状態合成とフォーカス境界

`RefinedGroup` は不透明度を `CanvasGroup` に委譲し、操作可否とレイキャスト可否は論理積で子孫へ効かせる。`IgnoreParentGroups` が有効なグループで親方向への遡りが止まり、無効化されたグループは合成に影響しない。`RefinedSelectable` は単独の `CanvasGroup` 変更にも追従する。

`FocusNavigationMode.Automatic` の自動探索は、自身と同一の最近接 `RefinedScope` に属する候補へ限定される。`RefinedScope` 配下にない場合は、同一のルート `Canvas` に属する候補へ限定される。

### 画面 DI スコープ

ホストは `RefinedScope` を継承し、`ConfigureScope` で自スコープの登録を書く。スコープは自身を `RefinedScope` として登録し、直下への子追加時に配下の未注入 `MonoBehaviour` へ注入する。深い階層へ動的に追加した場合は `InjectSubtree()` を呼ぶ。

```csharp
// ConfigureScope には自スコープの登録だけを書く
public sealed class SettingsScreenScope : RefinedScope
{
    protected override void ConfigureScope(IContainerBuilder builder)
    {
        builder.Register<SettingsPresenter>(Lifetime.Singleton);
    }
}
```

## オンスクリーンスティック（UI Toolkit）

UI Toolkit のカスタム `VisualElement`（`[UxmlElement]`）として、R3・Input System 非依存のオンスクリーンスティックを提供する。

### 主な型

- `OnScreenStickElement` — タッチ・ポインタ操作から長さ `<= 1` の 2D ベクトル（上方向 `+Y`）を出力する `VisualElement`。同期プロパティ `Value`・`IsPressed`、素の C# イベント `ValueChanged`・`PressedChanged`、強制リセット `ResetStick()`、視覚要素 `BackgroundElement`・`HandleElement` を備える。先着 `pointerId` のポインタ捕捉と `PointerCancel` / `PointerCaptureOut` / 無効化 / パネル離脱時の自動リセットを行う
- `OnScreenStickSettings` — `Mode`（既定 `Floating`）、`Axis`（既定 `Both`）、`MovementRange`（既定 `50f`）、`DeadZone`（既定 `0.1f`）、`RemapDeadZone`（既定 `true`）、`Sensitivity`（既定 `1f`）、`ResponseExponent`（既定 `1f`）、`ClampOriginToBounds`（既定 `true`）の設定とバリデーション（`Validate()`）
- `OnScreenStickState` — `VisualElement` に依存しない純粋計算状態機械（`Begin` / `Move` / `End`）
- `OnScreenStickMode` — `Fixed` / `Floating` / `Dynamic`
- `OnScreenStickAxis` — `Both` / `Horizontal` / `Vertical`

### USS クラス

既定スタイルシートは `Runtime/OnScreenStick/OnScreenStick.uss` に同梱している。

- `.uk-onscreen-stick` — タッチ受付ルート領域
- `.uk-onscreen-stick__background` — スティック外周リング
- `.uk-onscreen-stick__handle` — 動くつまみ
- `.uk-onscreen-stick--pressed` — 押下中に付与される状態クラス
- `.uk-onscreen-stick--hidden` — `ShowOnlyWhenPressed` が有効かつ非押下時に付与される状態クラス

### 利用例

```csharp
var stick = new OnScreenStickElement
{
    Mode = OnScreenStickMode.Floating,
    MovementRange = 60f,
    DeadZone = 0.1f,
};
stick.ValueChanged += move => virtualPad.SetMove(move);
rootVisualElement.Add(stick);

// ポーズやダイアログ表示時は明示的にリセットして入力張り付きを防ぐ
stick.ResetStick();
```

## 任意アダプタ

### R3 アダプタ

名前空間は `UnityKits.UI.R3`。`com.cysharp.r3` 導入時にコンパイルされる。

- `OnScreenStickR3Extensions` — `ObserveValue(bool replayCurrent = true)` と `ObserveIsPressed(bool replayCurrent = true)` を提供する拡張メソッド群。購読中のみ `OnScreenStickElement` の C# イベントへ接続し、未購読時の常駐コストを 0 に抑える

```csharp
stick.ObserveValue()
    .Subscribe(move => virtualPad.SetMove(move))
    .AddTo(disposables);
```

### SignalRouter アダプタ

名前空間は `UnityKits.UI.SignalRouter`。`com.dreamingdog0529.signalrouter` 導入時にコンパイルされる。

- `RefinedUiSignalBinder` — `ControlCatalog` に対して `RefinedButton`、`RefinedToggle`、`RefinedSlider`、`RefinedToggleGroup` を登録・同期するバインダ。任意で `ILogger<RefinedUiSignalBinder>` を受け取る。`BindToggleGroup` はオプション ID と `RefinedToggle` の辞書を明示的に受け取るため、メンバートグルを個別バインドする必要がない

```csharp
var catalog = new ControlCatalog(domains);

// バインダとバインディングは破棄で登録解除されるため、using で寿命を揃える
using var binder = new RefinedUiSignalBinder(catalog);

// ID は SignalRouter 側から操作するときの宛先になる
using var startBinding = binder.BindButton("ui.title.start", startButton);
using var tabsBinding = binder.BindToggleGroup("ui.settings.tabs", tabGroup, new Dictionary<string, RefinedToggle>
{
    { "audio", audioTab },
    { "control", controlTab },
});
```

### Navigation アダプタ

名前空間は `UnityKits.UI.Navigation`。`com.dreamingdog0529.navigation` 導入時にコンパイルされる。

- `RefinedGroupScreenPresentation` — `IScreenPresentation` の実装。`RefinedGroup` を介して表示切替と入力遮断を行い、ポインタだけでなくゲームパッドやキーボードのフォーカス入力も確実に遮断する

```csharp
// 非表示時に GameObject ごと無効化するかどうかは生成時に決める
var presentation = new RefinedGroupScreenPresentation(screenRootGroup, deactivateOnHide: true);
```

### アダプタの型の関係

```mermaid
classDiagram
    class RefinedUiSignalBinder {
        +BindButton(id, button)
        +BindToggleGroup(id, group, toggles)
    }
    class ControlCatalog["ControlCatalog (SignalRouter)"]
    class RefinedButton
    class RefinedToggleGroup
    class RefinedGroupScreenPresentation
    class IScreenPresentation["IScreenPresentation (Navigation)"]
    class RefinedGroup
    RefinedUiSignalBinder --> ControlCatalog : 登録と同期
    RefinedUiSignalBinder ..> RefinedButton : 対象
    RefinedUiSignalBinder ..> RefinedToggleGroup : 対象
    IScreenPresentation <|.. RefinedGroupScreenPresentation
    RefinedGroupScreenPresentation --> RefinedGroup : 表示切替
```

アダプタはコアへ依存せず、相手パッケージの型へ橋渡しする。

## UnityKits.Foundation からの移行

以前は UnityKits.Foundation パッケージに含まれていた。UnityKits.Foundation から使う場合は、先に UnityKits.Foundation 側を外してからこのパッケージを入れる。両方を同時に入れると型と GUID が重複する。名前空間と公開 API、スクリプトと asmdef の GUID は従来通りなので、コードの書き換えとシリアライズ済みコンポーネントの付け替えは要らない。変わるのはアセンブリ参照の名前だけで、参照側の asmdef は UnityKits.Foundation.RefinedUGUI から UnityKits.UI へ読み替える。
