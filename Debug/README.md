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

## 動的登録ハブ（DebugSectionRegistry / DebugHub）

`0.4.0` から、シーンやオブジェクトの寿命にあわせて `IDebugSection` を動的に着脱できる `DebugSectionRegistry` と、セクションとコントロールを1つの入口へ統合する `DebugHub` を備えている。

- `DebugSectionRegistry` — `DebugControlRegistry` と同じく `IDisposable Register(IDebugSection)` で登録し、解除時はインスタンス一致を確認する。`CaptureSection(name)` で単一セクションのみ取得できる
- `DebugHub` — `Sections` と `Controls` を統合し、`Register(section, params DebugControl[])` でセクションと関連コントロールを一括登録する（途中失敗時は全ロールバック）
- `DebugPanelModel(DebugHub, ILogger?)` — `DebugHub` を渡すと、`Refresh` のたびに最新の動的登録状態がパネルへ反映される
- `UnityKits.Debug.VContainer` — VContainer 導入時に自動有効化され、`builder.RegisterDebugHub()` で `DebugSectionRegistry` / `DebugControlRegistry` / `DebugHub` を一括登録する

## リモート HTTP デバッグ（UnityKits.Debug.Http / UnityKits.Debug.Http.Unity）

`DebugHub` のスナップショット取得とコントロール操作を、外部依存ゼロのローカル HTTP JSON API（既定 `127.0.0.1`）として公開する。ターミナル・自動テスト・CI・AI エージェントから稼働中のゲーム内部状態を直接観測・操作できる。

- `DebugHttpServer`（`UnityKits.Debug.Http`・Pure C#）— `Pump()` によるホストメインスレッド実行（Unity 向け）と `AutoDispatch`（ヘッドレス .NET 向け）の両方に対応。任意の `BearerToken` 認証を備える
- `UnityDebugHttpHost`（`UnityKits.Debug.Http.Unity`）— `UnityDebugHttpHost.Start(hub, options, logger)` の1行で隠し `DontDestroyOnLoad` ホストを起動し、毎フレームの `Update` で安全にリクエストを処理する

### エンドポイント

| メソッド | パス | 用途 |
| --- | --- | --- |
| `GET` | `/health` | 稼働状態・登録セクション数・コントロール数 |
| `GET` | `/snapshot` | 全セクションと全コントロールの統合 JSON スナップショット（`?section=<name>` で単一取得可） |
| `GET` | `/sections` | 登録済みセクション名の一覧 |
| `GET` | `/sections/{name}` | 指定セクションの最新スナップショット |
| `GET` | `/controls` | 登録済みコントロールのスナップショット一覧 |
| `POST` | `/controls/{id}/invoke` | ボタン等の実行系コントロールを呼び出す |
| `POST` | `/controls/{id}/value` | `{"value": ...}` を渡して値系コントロールを更新する |

## 各 UnityKits パッケージ標準 Debug アダプタ

`com.dreamingdog0529.debug` が導入されている環境では、以下の各パッケージの任意アダプタ（`versionDefines` 自動有効化）から `BindDebug(hub)` の1行でライブ観測・動的制御を接続できる。

| パッケージ | アセンブリ | 観測・制御できる内容 |
| --- | --- | --- |
| `UnityKits.Time` | `UnityKits.Time.Debug` | 全時間チャネルの階層・倍率・停止状態・経過時間、`PauseAll`/`ResumeAll`、チャネル別 Pause/Scale |
| `UnityKits.Lifecycle` | `UnityKits.Lifecycle.Debug` | `IsPaused` / `IsFocused` / `IsQuitting` / `IsActive`、`AppLifecycle` への Pause/Focus 切替・LowMemory/Quit 擬似発火 |
| `UnityKits.Pooling` | `UnityKits.Pooling.Debug` | `ObjectPool<T>` の貸出中・待機中・合計・上限、`Clear` 実行 |
| `UnityKits.Logging` | `UnityKits.Logging.Debug` | `LogLevelFilter` 動的最小レベル切替、`LogBuffer` 件数・Warning/Error 件数・直近ログ・クリア |
| `UnityKits.Graphics` | `UnityKits.Graphics.Debug` | 解像度・フルスクリーン・画質・VSync・目標 FPS の観測と即時切替 |
| `UnityKits.Audio` | `UnityKits.Audio.Debug` | 全音響チャネルの音量・実効音量・ミュート状態、`StopAll`・チャネル別 Volume/Mute/Stop |
| `UnityKits.Navigation` | `UnityKits.Navigation.Debug` | シーンスタック深さ・現在シーン・履歴・遷移進捗、`Back`/`Pop` 実行 |
| `UnityKits.Movement` | `UnityKits.Movement.Debug` | `CharacterMotor` の位置・速度・接地・床情報・設定値、`MaxSpeed`/`Acceleration`/`Gravity`/`SlopeLimit`/`GroundConstraint` のライブ調整 |

```csharp
using UnityKits.Debug;
using UnityKits.Debug.Http;
using UnityKits.Debug.Http.Unity;
using UnityKits.Time.Debug;
using UnityKits.Lifecycle.Debug;
using UnityKits.Logging.Debug;

var hub = new DebugHub();
using var timeDebug = time.BindDebug(hub);
using var lifecycleDebug = lifecycle.BindDebug(hub);
using var loggingDebug = LoggingDebugExtensions.BindDebug(hub, logLevelFilter, logBuffer);
using var httpHost = UnityDebugHttpHost.Start(hub, new DebugHttpOptions { Port = 58123 });
```
