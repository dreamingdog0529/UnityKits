# UnityKits.Debug

デバッグ状態の収集と操作コントロールの登録を担うパッケージ

## 概要

機能ごとの状態セクションと実行中の操作コントロールを登録し、例外を隔離した JSON スナップショットとして一括取得するためのパッケージ。コアは Unity API に依存しない純粋な C# アセンブリであり、ヘッドレスなツールやテストからもそのまま利用できる。

パッケージには同じスナップショットとコントロールをインゲームで表示・操作する軽量な UI Toolkit パネル `UnityKits.Debug.UI` も含まれる。

## できること

- 機能ごとの状態を名前付きセクションとして公開する
- デリゲート渡しで5種の標準コントロールを登録し、ID 指定の JSON で操作する
- セクション例外を隔離した統合スナップショットを取得する
- インゲームのデバッグパネルでセクションの整形 JSON とコントロールを表示・操作する

## 入れ方

UPM で入れる。バージョンは `0.4.0`。

```json
"com.dreamingdog0529.debug": "https://github.com/dreamingdog0529/UnityKits.git?path=/Debug/Unity"
```

プロジェクトを開く前に、NuGetForUnity で必要な NuGet パッケージを復元しておく必要がある。

- `UnityKits.Debug`: `System.Text.Json` 8.0.5 以上
- `UnityKits.Debug.UI`: `R3` 1.3.1 以上、`Microsoft.Extensions.Logging.Abstractions` 8.0.0 以上、`System.Text.Json` 8.0.5 以上

UPM 側では追加の UI パッケージは不要で、Unity 標準の UI Toolkit (`UnityEngine.UIElements`) で動作する。

## 主な型

名前空間およびアセンブリ名は `UnityKits.Debug`。

- `IDebugSection` — 名前付き状態セクションの契約。`Name` と `CaptureSnapshot` を持つ
- `DebugControl` — 操作コントロールの共通基底。`Id`、`Label`、`Kind`、`IsInteractable`、`CaptureSnapshot` を持つ
- `IDebugInvokable` — 実行操作を提供する能力インターフェース
- `IDebugValueControl` — JSON による値の取得と設定を提供する能力インターフェース
- `DebugValueControl<T>` — 型安全な値コントロールの基底。検証と例外隔離を担う
- `DebugButton` — デリゲートで実行処理を渡すボタンコントロール
- `DebugToggle` — 真偽値を扱うトグルコントロール
- `DebugSlider` — 範囲制約とステップ丸めを持つ数値スライダーコントロール
- `DebugSelect` — 候補一覧から文字列を選ぶ選択コントロール
- `DebugInput` — 文字列およびスカラー値を入力するコントロール
- `DebugRange` — スライダーの下限・上限・ステップを表す値型
- `DebugControlKind` — コントロール種別を表す列挙型。JSON では camelCase 文字列になる
- `DebugControlError` — 操作失敗の種別を表す列挙型。JSON では camelCase 文字列になる
- `DebugControlResult` — 操作結果を表す値型。失敗時のエラー種別、メッセージ、例外を保持する
- `DebugControlSnapshot` — コントロールのある時点の写し
- `DebugSectionSnapshot` — セクションのある時点の写し。取得失敗時はエラー情報と例外を保持する
- `DebugSnapshot` — セクションとコントロールの統合スナップショット。`Capture` で一括取得する
- `DebugControlRegistry` — コントロールの登録、検索、スナップショット取得、操作ディスパッチを担うレジストリ

## 型の関係

```mermaid
classDiagram
    class IDebugSection {
        +Name string
        +CaptureSnapshot() JsonElement
    }
    class DebugControl {
        +Id string
        +Kind DebugControlKind
        +CaptureSnapshot() DebugControlSnapshot
    }
    class IDebugInvokable
    class IDebugValueControl
    class DebugValueControl~T~
    class DebugButton
    class DebugToggle
    class DebugSlider
    class DebugSelect
    class DebugInput
    class DebugControlRegistry {
        +Register(control) IDisposable
        +Invoke(id) DebugControlResult
        +SetValue(id, value) DebugControlResult
    }
    class DebugControlResult
    class DebugSnapshot {
        +Capture(sections, registry)$ DebugSnapshot
    }
    class DebugSectionSnapshot
    class DebugControlSnapshot
    class DebugPanelModel
    class DebugPanelView
    DebugControl <|-- DebugValueControl~T~
    DebugValueControl~T~ ..|> IDebugValueControl
    DebugControl <|-- DebugButton
    DebugButton ..|> IDebugInvokable
    DebugValueControl~T~ <|-- DebugToggle
    DebugValueControl~T~ <|-- DebugSlider
    DebugValueControl~T~ <|-- DebugSelect
    DebugValueControl~T~ <|-- DebugInput
    DebugControlRegistry o-- DebugControl
    DebugControlRegistry ..> DebugControlResult : 操作結果
    DebugControl ..> DebugControlSnapshot : CaptureSnapshot
    IDebugSection ..> DebugSectionSnapshot : CaptureSnapshot
    DebugSnapshot *-- DebugSectionSnapshot
    DebugSnapshot *-- DebugControlSnapshot
    DebugPanelModel --> DebugControlRegistry
    DebugPanelModel ..> DebugSnapshot : Refresh
    DebugPanelView --> DebugPanelModel
```

コントロールは `DebugControl` を基底とし、`DebugControlRegistry` が登録と操作のディスパッチを担う。スナップショットは `DebugSnapshot.Capture` でセクションとコントロールを一括取得する。

## 使い方

### 状態を出す

`IDebugSection` を実装し、セクション名と `JsonSerializer.SerializeToElement` で変換した状態を返す。

```csharp
using System.Text.Json;
using UnityKits.Debug;

// 状態を出したい機能ごとに用意し、Name がスナップショット上の識別子になる
public sealed class SaveDebugSection : IDebugSection
{
    private readonly ISaveService _saveService;

    public SaveDebugSection(ISaveService saveService)
    {
        _saveService = saveService;
    }

    public string Name => "save";

    // 例外を投げても他のセクションへは波及せず、このセクションだけがエラーとして隔離される
    public JsonElement CaptureSnapshot() => JsonSerializer.SerializeToElement(_saveService.GetState());
}
```

### コントロールを登録する

標準コントロールはデリゲート渡しで生成して `DebugControlRegistry` へ登録し、返された `IDisposable` を寿命にあわせて破棄する。

```csharp
using UnityKits.Debug;

var registry = new DebugControlRegistry();

// 登録の返り値を破棄すると、そのコントロールだけが登録解除される
using var closeButton = registry.Register(
    new DebugButton("dialog.close", CloseCurrentDialog, label: "Close Dialog", isInteractable: () => IsDialogOpen));

// 値の読み書きはデリゲート経由で実際の設定値へつなぐ
using var speedSlider = registry.Register(
    new DebugSlider("player.speed", 0, 20, () => _speed, v => _speed = v, step: 0.5, label: "Speed"));
```

独自の値型コントロールは `DebugValueControl<T>` を継承し、必要に応じて `GetValue`、`ApplyValue`、`TryReadValue`、`Validate` を上書きする。

### スナップショット取得と操作ディスパッチ

```csharp
// セクションとコントロールを一括で写し取る
var snapshot = DebugSnapshot.Capture(sections, registry);

// 操作は Id 指定でディスパッチし、成否は例外ではなく結果型で返る
var result = registry.Invoke("dialog.close");
var setResult = registry.SetValue("player.speed", JsonSerializer.SerializeToElement(10.0));
```

## 振る舞い

- 同じ `Id` のコントロールを重ねて登録すると `ArgumentException` になる
- 登録解除は該当インスタンスのみを外し、同じ `Id` で再登録された新しいコントロールは外さない
- `Controls` は `Id` の Ordinal 順に並び、変更時のみキャッシュを再構築する
- `DebugSnapshot.Capture` はセクションを `Name` の Ordinal 順に並べ、例外を投げたセクションをエラーセクションとして隔離する
- `IsInteractable` が偽のコントロールは本体を呼ばずに `NotInteractable` を返す
- コントロールのコールバック内で例外が発生した場合は `OperationFailed` と例外参照を返す
- `DebugSlider` の値はステップへ丸められ、中点はゼロから離れる方向へ寄る

## UnityKits.Debug.UI

登録済みの状態セクションとコントロールをゲーム内パネルで表示・操作する UI Toolkit ビューア。名前空間およびアセンブリ名は `UnityKits.Debug.UI`。

- `DebugPanelModel` — パネルのモデル。`ReadOnlyReactiveProperty<DebugSnapshot>` の `Snapshot` を公開し、`Refresh`、`Invoke`、`SetValue` を提供する
- `DebugPanelView` — コード構築の UI Toolkit ビュー。`DefaultSortingOrder` は 2001 で、`SortingOrder` の変更に対応する。未指定時は `PanelSettings` を自動生成し破棄時に解放する
- `DebugPanelViewOptions` — 外部の `PanelSettings`、`StyleSheet`、`FontDefinition`、`SortingOrder` を任意注入するための設定クラス

`DebugPanelModel` の `controls` と `logger` は省略できる。`logger` を渡した場合、失敗セクションと `OperationFailed` の例外を `LogError` へ記録する。

```csharp
using UnityEngine;
using UnityKits.Debug.UI;

var model = new DebugPanelModel(sections, registry, logger);

// ビューはコードで組み立てられるため、プレハブの用意やシーンへの配置は要らない
var root = new GameObject("DebugPanel", typeof(DebugPanelView));
Object.DontDestroyOnLoad(root);

var view = root.GetComponent<DebugPanelView>();
view.Initialize(model);
```

表示の切り替えは `Show`、`Hide`、`Toggle` で行い、`IsVisible` で状態を読む。ホットキーによる開閉の配線はホスト側で行う。
