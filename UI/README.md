# UnityKits.UI

UI Toolkit (`UnityEngine.UIElements`) の上に置くリアクティブ拡張・入力遮断・フォーカス境界・画面 DI スコープを担う Unity パッケージ。バージョンは `0.4.0`。

## 概要

UI Toolkit 標準コントロール（`Button`, `Toggle`, `Slider`, `SliderInt`, `RadioButtonGroup`, `DropdownField`, `ScrollView` 等）をそのまま活かしつつ、R3 購読ブリッジ・入力遮断とフォーカス解放・フォーカス閉じ込め・`UIDocument` 起点の画面 DI スコープを薄型アダプタとして提供する。コアは `UnityEngine.UIElements` のみに依存し、Editor 拡張からもそのまま利用できる。`UnityKits.SignalRouter` と `UnityKits.Navigation` への連携は任意アダプタアセンブリに分離している。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.ui": "https://github.com/dreamingdog0529/UnityKits.git?path=/UI/Unity"
```

必須依存は R3、VContainer、UniTask。`UnityKits.SignalRouter`、`UnityKits.Navigation` は対応する任意アダプタを使う環境でのみ必要になる。

### アセンブリ構成

- `UnityKits.UI` — コアの R3 拡張・入力遮断・フォーカス境界・画面 DI スコープを提供するランタイムアセンブリ。名前空間は `UnityKits.UI`
- `UnityKits.UI.SignalRouter` — `com.dreamingdog0529.signalrouter` 導入時のみ有効になる任意アダプタ。名前空間は `UnityKits.UI.SignalRouter`
- `UnityKits.UI.Navigation` — `com.dreamingdog0529.navigation` 導入時のみ有効になる任意アダプタ。名前空間は `UnityKits.UI.Navigation`

## コア API

名前空間は `UnityKits.UI`。

### 主な型

- `UiToolkitObservableExtensions` — UI Toolkit 標準要素を R3 の `Observable<T>` へ変換する拡張メソッド群。`ClickedAsObservable`、`OnValueChangedAsObservable`、`CancelledAsObservable`、`SubmittedAsObservable`、`HoverStateAsObservable`、`FocusStateAsObservable`、`PointerPressedAsObservable`、`BindTo` を備え、パネル離脱 (`DetachFromPanelEvent`) 時に自動で `OnCompleted` を流して待機残留を防ぐ
- `UiGroup` — `VisualElement` コンテナの不透明度 (`Alpha`)・操作可否 (`Interactable`)・入力遮断 (`IsInputBlocked`) をまとめるコントローラ。入力遮断時は `PickingMode` 切替・配下フォーカス解放 (`Blur`)・ポインタおよびナビゲーションイベントの遮断を連動させる
- `UiVisualElementExtensions` — `IsInputBlockedInHierarchy`、`AcceptsInput`、`BlurDescendantFocus` を提供する拡張クラス
- `FocusScopeManipulator` — スコープ要素内にフォーカス移動を閉じ込める `Manipulator`。`WrapAround` によるループと `ExplicitFocusNavigation` による明示的ターゲット指定に対応する
- `ExplicitFocusNavigation` / `FocusScopeExtensions` — `SetExplicitNavigation` / `TryGetExplicitNavigation` で要素ごとの上下左右移動先を指定する
- `ToggleGroupController` — `AllowEmptySelection` を備えた任意 `Toggle` 要素の排他選択コントローラ。`SelectedToggle` (`ReadOnlyReactiveProperty<Toggle?>`)、`Members`、`Add`、`Remove`、`Select`、`ClearSelection` を備える
- `NestedScrollManipulator` — 内側 `ScrollView` がスクロール端に達したときの `WheelEvent` を親 `ScrollView` へ転送する `Manipulator`
- `UiDocumentScope` — `UIDocument` 起点の VContainer `LifetimeScope`。同一 `GameObject` 上の `UIDocument` と `rootVisualElement` を登録し、Pure C# の Presenter / Controller へ注入する

### 購読と待機

```csharp
// 購読はパネル離脱時に自動完了するため、FirstAsync の待機が残留しない
button.ClickedAsObservable()
    .Subscribe(_ => StartGame())
    .AddTo(disposables);

slider.OnValueChangedAsObservable()
    .Subscribe(value => ApplyVolume(value))
    .AddTo(disposables);

await button.ClickedAsObservable().FirstAsync(cancellationToken);
```

### 入力遮断とフォーカス境界

```csharp
using var group = new UiGroup(screenRoot);
screenRoot.AddManipulator(new FocusScopeManipulator(wrapAround: true));

// モーダル待機や遷移中はポインタとフォーカス双方を遮断する
group.IsInputBlocked = true;
```

### 画面 DI スコープ

```csharp
// ConfigureScope には自スコープの登録だけを書く
public sealed class SettingsScreenScope : UiDocumentScope
{
    protected override void ConfigureScope(IContainerBuilder builder)
    {
        builder.RegisterEntryPoint<SettingsPresenter>();
    }
}
```

`UiDocumentScope` は `UIDocument` と `VisualElement` (`rootVisualElement`) を登録し、`UIDocument.OnEnable()` 前に `Awake()` が走った場合も `Start()` へ遅延ビルドして非 null の `rootVisualElement` を注入する。

## 任意アダプタ

### SignalRouter アダプタ

名前空間は `UnityKits.UI.SignalRouter`。`com.dreamingdog0529.signalrouter` 導入時にコンパイルされる。

- `UiToolkitSignalBinder` — `SignalHost` に対して `Button`、`Toggle`、`Slider`、`SliderInt`、`RadioButtonGroup`、`DropdownField`、`ToggleGroupController` をノードとして登録するバインダ。任意で `ILogger<UiToolkitSignalBinder>` を受け取る

```csharp
var host = new SignalHost();
using var binder = new UiToolkitSignalBinder(host);

using var startBinding = binder.BindButton("ui.title.start", startButton);
using var modeBinding = binder.BindRadioButtonGroup("ui.settings.mode", modeGroup, new[] { "easy", "hard" });
```

### Navigation アダプタ

名前空間は `UnityKits.UI.Navigation`。`com.dreamingdog0529.navigation` 導入時にコンパイルされる。

- `VisualElementScreenPresentation` — `IScreenPresentation` の実装。`VisualElement`、`UIDocument`、または `UiGroup` を受け取り、`ShowAsync` / `HideAsync` / `SetInputBlocked` で表示切替・フォーカス解放・入力遮断を行う

```csharp
using var presentation = new VisualElementScreenPresentation(screenRoot, hideWithDisplayNone: true);
```

## USS スタイル規約

パッケージ同梱および利用側の USS では、リネーム事故と色・文字サイズの散乱を防ぐため以下を守る（`tools/check-uss.py` および `tools/lint.sh` で自動検査する）。

- **タイプセレクタ禁止**: `Button { }` や `Label { }` のような型名セレクタを使わず、BEM クラス（`.unitykits-*`, `.uk-*`）または標準パーツクラス（`.unity-*`）を使う。
- **色と文字サイズは CSS 変数のみ**: ルートクラス（または `:root`）にカスタムプロパティ（`--uk-color-*`, `--uk-font-size-*` 等）を定義し、各プロパティからは `var(--...)` のみで参照する。これにより、テーマなし自己完結性を保ったまま利用側からの変数上書きにも対応できる。
