# UnityKits.UI

UI Toolkit (`UnityEngine.UIElements`) 向けの**依存ゼロ極小コア**と、任意アダプタ（R3 / Navigation / SignalRouter）および自動レイアウト検査基盤（Testing）を提供する Unity パッケージ。バージョンは `0.5.0`（前提: Unity `6000.6` 以上）。

## 設計方針

- **構造は UXML とプレハブが正、コードは振る舞いの接続だけ**: C# ビルダーや継承基底クラスを持たず、`PanelRenderer` / `VisualElementReference<T>` / `VisualElement` へイベント購読・入力遮断・フォーカス閉じ込め・再読込フックを後付け接続する。
- **USS 非同梱・ヘッドレス**: 見た目（色・フォント・サイズ）を持つ `.uss` を同梱せず、セマンティッククラス契約（`.uk-input-blocked`, `.uk-screen-hidden`）とレイアウト検査基盤のみを提供する。
- **依存ゼロの極小コア＋任意アダプタ**: コア `UnityKits.UI` は `UnityEngine.UIElements` のみに依存し、外部パッケージへの必須依存を持たない。`R3` / `Navigation` / `SignalRouter` 連携は `versionDefines` + `defineConstraints` による任意アダプタとして自動有効化される。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.ui": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/UI/Unity"
```

必須依存はなし。`com.cysharp.r3`、`com.dreamingdog0529.navigation`、`com.dreamingdog0529.signalrouter` は対応する任意アダプタを使う環境でのみ必要になる。

### アセンブリ構成

- `UnityKits.UI` (`Runtime/`) — 外部依存ゼロの極小コア（入力遮断・フォーカス閉じ込め・パネル再読込フック）。名前空間は `UnityKits.UI`
- `UnityKits.UI.R3` (`Runtime/R3/`) — `com.cysharp.r3` 導入時のみ有効になる任意アダプタ。名前空間は `UnityKits.UI.R3`
- `UnityKits.UI.Navigation` (`Runtime/Navigation/`) — `com.dreamingdog0529.navigation` 導入時のみ有効になる任意アダプタ。名前空間は `UnityKits.UI.Navigation`
- `UnityKits.UI.SignalRouter` (`Runtime/SignalRouter/`) — `com.dreamingdog0529.signalrouter` 導入時のみ有効になる任意アダプタ。名前空間は `UnityKits.UI.SignalRouter`
- `UnityKits.UI.Testing` (`Editor/Testing/`) — Editor 専用の解像度横断レイアウト崩れ検査基盤（`UnityEngine.UIElements` のみ依存）。名前空間は `UnityKits.UI.Testing`

## コア API (`UnityKits.UI`)

- `UiInputBlocker` — 階層単位の入力遮断コントローラ。`IsBlocked = true` で `PickingMode` 退避・`.uk-input-blocked` 付与・配下フォーカス解放（`Blur`）・`TrickleDown` 入力イベント遮断を連動させ、`false` または `Dispose()` で復元する
- `UiVisualElementExtensions` — `InputBlockedClassName` (`"uk-input-blocked"`)、`IsInputBlockedInHierarchy`、`AcceptsInput`、`BlurDescendantFocus` を提供する拡張クラス
- `FocusScopeManipulator` / `ExplicitFocusNavigation` / `FocusScopeExtensions` — モーダルや画面内へキーボード／ゲームパッドのフォーカス移動を閉じ込める `Manipulator` と明示的ナビゲーション指定（`SetExplicitNavigation` / `TryGetExplicitNavigation`）
- `UiPanelLifecycle` — `PanelRenderer.BindReload(Action<VisualElement>)`（`VersionedUIReloadCallback` の重複発火を抑止）および `VisualElement.BindAttach(Func<IDisposable>)`

```csharp
using var blocker = new UiInputBlocker(screenRoot);
screenRoot.AddManipulator(new FocusScopeManipulator(wrapAround: true));

// モーダル待機や遷移中はポインタとフォーカス双方を遮断する
blocker.IsBlocked = true;
```

## 任意アダプタ

### R3 アダプタ (`UnityKits.UI.R3`)

`com.cysharp.r3` 導入時に自動有効化される。

- `UiToolkitObservableExtensions` — `ClickedAsObservable`、`OnValueChangedAsObservable`、`SubmittedAsObservable`、`CancelledAsObservable`、`HoverStateAsObservable`、`FocusStateAsObservable`、`PointerPressedAsObservable`、`BindTo`
- `UiPanelLifecycleR3Extensions` — `BindToPanel`、`BindWhileAttached`、`BindWhileResolved`（`VisualElementReference<T>` / `VisualElementReference` 対応）

```csharp
using UnityKits.UI.R3;

using var binding = buttonRef.BindWhileResolved((button, disposables) =>
{
    button.ClickedAsObservable()
        .Subscribe(_ => StartGame())
        .AddTo(disposables);
});
```

### Navigation アダプタ (`UnityKits.UI.Navigation`)

`com.dreamingdog0529.navigation` 導入時に自動有効化される。

- `PanelScreenPresentation` — `IScreenPresentation` の UI Toolkit 実装。`PanelRenderer` / `VisualElement`（および互換用の `UIDocument`）を受け取り、`display` と `.uk-screen-hidden` クラス、および `UiInputBlocker` による入力遮断・フォーカス解放のみを担う（アニメーション演出はアプリ側へ委譲）

```csharp
using var presentation = new PanelScreenPresentation(panelRenderer, hideWithDisplayNone: true);
```

### SignalRouter アダプタ (`UnityKits.UI.SignalRouter`)

`com.dreamingdog0529.signalrouter` 導入時に自動有効化される。

- `UiToolkitSignalBinder` — `SignalHost` に対して `Button`、`Toggle`、`Slider`、`SliderInt`、`RadioButtonGroup`、`DropdownField`、`ToggleButtonGroup` をノードとして登録するバインダ

```csharp
var host = new SignalHost();
using var binder = new UiToolkitSignalBinder(host);

using var startBinding = binder.BindButton("ui.title.start", startButton);
using var tabBinding = binder.BindToggleButtonGroup("ui.settings.tab", tabGroup, new[] { "general", "audio" });
```

## レイアウト検査基盤 (`UnityKits.UI.Testing`)

Editor 専用アセンブリ。`UiLayoutTestHarness` と `UiLayoutScanner`（`TextFit` / `ClipFit` / `LayoutFit` / `Overlap`）により、`1920x1080` / `1280x720` / `1080x1920` / `2560x1080` などの解像度横断でレイアウト崩れを自動検出する。

## USS スタイル規約

パッケージ利用側の USS では、`tools/check-uss.py` および `tools/lint.sh` で以下を自動検査する。

- **タイプセレクタ禁止**: `Button { }` や `Label { }` を使わず、BEM クラス（`.unitykits-*`, `.uk-*`）または標準パーツクラス（`.unity-*`）を使う。
- **色と文字サイズは CSS 変数のみ**: `:root` またはルートクラスにカスタムプロパティ（`--uk-color-*`, `--uk-font-size-*` 等）を定義し、`var(--...)` のみで参照する。
