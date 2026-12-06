# Input

Unity Input System のアセット管理、マップ切替、ポーリング読み取り、イベント購読、リバインドを統合するパッケージ。

## 概要

`InputActionAsset` の所有と破棄、スコープスタックによるアクションマップ切替、ゼロアロケーションのポーリング読み取りハンドル、破棄安全なイベント購読、永続化付きインタラクティブリバインドを単一の `InputService` へまとめる。バージョンは `0.3.0`。

アクション定義そのものと自動生成 C# ラッパーはホスト側に置く。表示文字列生成は Unity 標準の `GetBindingDisplayString` に委ね、重複ラッパーは持たない。

## 構成

- `UnityKits.Input` — コアアセンブリ。`InputService` を中心に読み取りハンドル、マップスタック、イベント購読、バインディング管理を提供する
- `UnityKits.Input.R3` — `com.cysharp.r3` 導入時に `versionDefines` と `defineConstraints` で自動有効化される任意アダプタアセンブリ
- `UnityKits.Input.OnScreenControls` — `com.unity.inputsystem` 導入時に有効になるオンスクリーンスティック等の画面上仮想操作コントロールと Input System 仮想デバイス連携を提供する独立アセンブリ（R3・VContainer 非依存）。名前空間は `UnityKits.Input.OnScreenControls`
- `UnityKits.Input.OnScreenControls.R3` — `com.cysharp.r3` 導入時のみ有効になるオンスクリーン操作向け R3 拡張アダプタ。名前空間は `UnityKits.Input.OnScreenControls.R3`

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.input": "https://github.com/dreamingdog0529/UnityKits.git?path=/Input/Unity"
```

必須依存は UniTask、Unity Input System、`Microsoft.Extensions.Logging.Abstractions`。アセンブリ `UnityKits.Input` と `UnityKits.Input.R3` は自動参照が無効なので、利用側の asmdef から参照を追加する。ロガーは `ILogger<InputService>` をコンストラクタまたはファクトリで任意に注入でき、省略時は無出力になる。

## 主な型

コアの名前空間は `UnityKits.Input`。

- `InputService` — アセットのライフサイクル、マップ切替、ハンドル解決、購読管理、および `Bindings` を所有する中核サービス
- `InputButton` — ボタン系アクションのポーリング読み取りとイベント購読を担う読み取り専用構造体ハンドル
- `InputValue<T>` — 値系アクションの現在値読み取りとイベント購読を担う読み取り専用構造体ハンドル
- `InputBindings` — `InputService.Bindings` から取得するバインディング永続化、リバインド、競合検出、リセットの操作面
- `IInputBindingStore` — 上書き JSON 文字列の永続化境界
- `PlayerPrefsInputBindingStore` — `PlayerPrefs` へ保存し即座に永続化する標準ストア実装
- `RebindOptions` — キャンセル入力、除外コントロール、入力抑止の有無、操作構成フックを定める設定レコード
- `RebindResult` — リバインド結果を表す閉じた抽象レコード階層。派生レコードとして `Completed`、`Canceled`、`Conflicted`、`DeviceMismatch` を持つ
- `InputBindingConflict` — 競合先のアクション、バインディング位置、パスを保持する読み取り専用レコード構造体

R3 アダプタの名前空間は `UnityKits.Input.R3`。

- `InputObservableExtensions` — `InputButton`、`InputValue<T>`、`InputService`、`InputBindings` を `Observable<T>` として購読する拡張メソッド群

## 型の関係

```mermaid
classDiagram
    class InputService {
        +Bindings InputBindings
        +GetButton(action) InputButton
        +GetValue~T~(action) InputValue~T~
        +SwitchMap(map)
        +PushMap(map) IDisposable
    }
    class InputButton
    class InputValue~T~
    class InputBindings {
        +Load()
        +RebindAsync(action, bindingIndex)
        +ResetAll()
    }
    class IInputBindingStore
    class PlayerPrefsInputBindingStore
    class RebindOptions
    class RebindResult {
        <<abstract>>
    }
    class Completed
    class Canceled
    class Conflicted
    class DeviceMismatch
    class InputBindingConflict
    class InputObservableExtensions
    InputService *-- InputBindings
    InputService ..> InputButton : ハンドル解決
    InputService ..> InputValue~T~ : ハンドル解決
    InputBindings --> IInputBindingStore
    IInputBindingStore <|.. PlayerPrefsInputBindingStore
    InputBindings ..> RebindOptions
    InputBindings ..> RebindResult : RebindAsync の結果
    RebindResult <|-- Completed
    RebindResult <|-- Canceled
    RebindResult <|-- Conflicted
    RebindResult <|-- DeviceMismatch
    Conflicted --> InputBindingConflict
    InputObservableExtensions ..> InputService : R3 購読
    InputObservableExtensions ..> InputBindings : R3 購読
```

`InputService` がアセットとマップ切替を所有し、読み取りは構造体ハンドルへ解決する。バインディングの永続化とリバインドは `InputBindings` が担う。

## オンスクリーン操作（`UnityKits.Input.OnScreenControls`）

UI Toolkit のカスタム `VisualElement`（`[UxmlElement]`）と Input System 仮想デバイス連携を一体で提供する独立アセンブリ（R3・VContainer 非依存、`com.unity.inputsystem` 導入時に自動有効化）。コアの `UnityKits.Input` は UI Toolkit に依存しない。名前空間は `UnityKits.Input.OnScreenControls`。

### 主な型

- `OnScreenStickElement` — タッチ・ポインタ操作から長さ `<= 1` の 2D ベクトル（上方向 `+Y`）を出力する `VisualElement`。同期プロパティ `Value`・`IsPressed`、素の C# イベント `ValueChanged`・`PressedChanged`、強制リセット `ResetStick()`、視覚要素 `BackgroundElement`・`HandleElement` を備える。先着 `pointerId` のポインタ捕捉と `PointerCancel` / `PointerCaptureOut` / 無効化 / パネル離脱時の自動リセットを行う
- `OnScreenStickSettings` — `Mode`（既定 `Floating`）、`Axis`（既定 `Both`）、`MovementRange`（既定 `50f`）、`DeadZone`（既定 `0.1f`）、`RemapDeadZone`（既定 `true`）、`Sensitivity`（既定 `1f`）、`ResponseExponent`（既定 `1f`）、`ClampOriginToBounds`（既定 `true`）の設定とバリデーション（`Validate()`）
- `OnScreenStickState` — `VisualElement` に依存しない純粋計算状態機械（`Begin` / `Move` / `End`）
- `OnScreenStickMode` — `Fixed` / `Floating` / `Dynamic`
- `OnScreenStickAxis` — `Both` / `Horizontal` / `Vertical`
- `OnScreenStickInputBinding` / `OnScreenStickInputSystemExtensions` — `OnScreenStickElement` の出力ベクトルを `InputControlPath`（既定 `"<Gamepad>/leftStick"`）で指定した仮想 Input System デバイスの `InputControl<Vector2>` へ `InputSystem.QueueDeltaStateEvent` で送出する `IDisposable` バインディング。同一レイアウトの仮想デバイスは参照カウント付きで共有し、最後のバインディング破棄時に自動除去する

### USS クラス

既定スタイルシートは `OnScreenControls/OnScreenStick.uss` に同梱している。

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
using var moveBinding = stick.BindToInputSystem(); // 既定: "<Gamepad>/leftStick"
rootVisualElement.Add(stick);

// ポーズやダイアログ表示時は明示的にリセットして入力張り付きを防ぐ
stick.ResetStick();
```

### R3 アダプタ

名前空間は `UnityKits.Input.OnScreenControls.R3`。`com.cysharp.r3` 導入時にコンパイルされる。

- `OnScreenStickR3Extensions` — `ObserveValue(bool replayCurrent = true)` と `ObserveIsPressed(bool replayCurrent = true)` を提供する拡張メソッド群。購読中のみ `OnScreenStickElement` の C# イベントへ接続し、未購読時の常駐コストを 0 に抑える。Input System バインディングとも併用できる

```csharp
stick.ObserveValue()
    .Subscribe(move => virtualPad.SetMove(move))
    .AddTo(disposables);
```

## 使い方

### 生成と初期化

既存の `InputActionAsset` を使う場合はコンストラクタを呼ぶ。既定では外部所有として破棄しない。Project 内の `.inputactions` テンプレートを複製して所有したい場合は `CreateFromTemplate` を使う。

```csharp
using UnityKits.Input;

// 既存のアセットは外部が所有する前提で借り、破棄対象から外す
using var input = new InputService(
    actions.asset,
    new PlayerPrefsInputBindingStore(),
    ownsAsset: false,
    logger);

// コンストラクタは全マップ無効で始まるため、保存済みの上書きを適用してから初期マップを有効化する
input.Bindings.Load();
input.SwitchMap(actions.Player);
```

コンストラクタでは I/O を行わず全マップ無効で開始する。起動時に `Bindings.Load` で上書きを適用してから `SwitchMap` で初期マップを有効化する。

### ポーリング読み取りとイベント購読

ハンドルは初期化時に 1 回だけ解決してフィールドへ保持する。毎フレームの読み取りはヒープ確保なしで動作する。

```csharp
private InputValue<Vector2> _move;
private InputButton _jump;

public void Construct(InputService input, GameInput actions)
{
    // ハンドルは初期化時に1回だけ解決して保持し、毎フレームの解決は行わない
    _move = input.GetValue<Vector2>(actions.Player.Move);
    _jump = input.GetButton(actions.Player.Jump);

    // 購読は所有者の破棄へ連動させるため、生存期間のトークンを渡す
    _jump.OnPerformed(PerformJump, destroyCancellationToken);
}

private void Update()
{
    // 毎フレームの読み取りは保持済みハンドルだけで完結する
    Vector2 move = _move.Read();
    if (_jump.WasPressedThisFrame)
    {
        PerformJump();
    }
}
```

文字列による解決には `GetButton`、`TryGetButton`、`GetValue<T>`、`TryGetValue<T>`、`GetMap` が使える。`default` の未初期化ハンドルを読んでも例外は出さず既定値を返し、購読メソッドのみ `InvalidOperationException` を送出する。

R3 を使う場合は `UnityKits.Input.R3` を参照して `OnStartedAsObservable`、`OnPerformedAsObservable`、`OnCanceledAsObservable`、`OnActiveMapsChangedAsObservable`、`OnBindingsChangedAsObservable` を呼ぶ。`InputService.Dispose` 時に購読者へ完了通知を送る。

### マップ切替とスコープ管理

- `SwitchMap` / `SwitchMaps` — ベース層の有効マップを排他的に切り替える。空の `ReadOnlySpan<InputActionMap>` でベース層を全無効化できる
- `PushMap` / `PushMaps` — モーダルやポーズ画面向けの一時的な排他スコープを積む。戻り値の `IDisposable` を破棄すると直前の層へ復元し、順不同破棄にも対応する
- `EnableOverlayMap` — 排他切替をまたいで常時有効に保つオーバーレイマップを登録する
- `Suppress` — オーバーレイを含め全入力を一時抑止する。ネスト可能で、すべてのスコープが破棄されるまで無効を維持する

切替前後で変化するマップのみ `Disable` と `Enable` を適用する。新規有効化されたマップでは、その更新ステップ中のエッジ読み取りを抑止して同一フレームの貫通を防ぐ。

### 対話的リバインドとリセット

```csharp
try
{
    // 結果は例外ではなく結果型で返るため、成否の種類ごとに分岐して扱う
    var result = await input.Bindings.RebindAsync(action, bindingIndex, destroyCancellationToken);
    switch (result)
    {
        case RebindResult.Completed(var path):
            break;
        case RebindResult.Canceled:
            break;
        case RebindResult.Conflicted(var conflict):
            break;
        case RebindResult.DeviceMismatch(var controlPath):
            break;
    }
}
catch (OperationCanceledException)
{
    // キャンセルだけは例外で届くため、ここで受けて静かに終える
}
```

既定の `RebindOptions.Default` では `SuppressInput` が `true` となっており、リバインド待機中は `InputService.Suppress` で全マップを抑止し、完了・キャンセル・例外のいずれでも直前のマップ状態へ復元する。`Bindings.Load` の適用時、リバインド完了時、`Reset`、`ResetAll` の各タイミングで `Bindings.Changed` が発火する。

## ベンチマーク

```bash
dotnet run -c Release --project Input/benchmarks/UnityKits.Input.Benchmarks/UnityKits.Input.Benchmarks.csproj -- --filter "*"
```
