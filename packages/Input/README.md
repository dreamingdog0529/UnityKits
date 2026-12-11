# Input

Unity Input System のアセット管理、マップ切替、ポーリング読み取り、イベント購読、リバインド、ローカルマルチプレイ、入力調整、操作ヒント解決、戻る入力ルーティング、オンスクリーン操作を統合するパッケージ。

## 概要

`InputActionAsset` の所有と破棄、スコープスタックによるアクションマップ切替、ゼロアロケーションのポーリング読み取りハンドル、破棄安全な C# イベント購読、`ValueTask<RebindResult>` ベースのインタラクティブリバインドとコンフィグ操作、プレイヤー別のデバイス割り当てとローカルマルチプレイ統括、読み取り経路へ統合された入力調整パイプライン、アクティブデバイス連動の操作ヒント解決、優先度付き戻る入力ルータを提供する。バージョンは `0.5.0`、対応 Unity は `6000.6` 以降。

コアの必須依存は `com.unity.inputsystem` と `Microsoft.Extensions.Logging.Abstractions` のみで、`UniTask`・`R3`・`VContainer`・`MessagePipe`・`SaveData` への必須依存はない。オンスクリーンスティックはコア `UnityKits.Input` へ統合し、外部パッケージ依存のある R3・VContainer・Debug・Navigation のみを `Unity/Runtime/<Adapter>/` 配下の任意アダプタとして分離している。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.input": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Input/Unity"
```

### 事前コンパイル DLL の導入前提

Unity プロジェクト側へ以下の事前コンパイル DLL が配置されている必要がある。

- コア必須: `Microsoft.Extensions.Logging.Abstractions.dll`（`UnityKits.Input` コアに加え、`UnityKits.Input.VContainer.asmdef` の `precompiledReferences` でも明示参照する）
- R3 アダプタ有効時: `R3.dll`
- Debug アダプタ有効時: `System.Text.Json.dll`

## アセンブリ構成

| アセンブリ | 配置 | 役割 | `defineConstraints` |
|---|---|---|---|
| `UnityKits.Input` | `Unity/Runtime/` | コア：`InputService`・`InputServiceBuilder`・`InputSession`・`InputDevices`・`InputAdjustments`・`InputBindings`・`InputHints`・`InputButton`・`InputValue<T>`・`BackInputRouter`・`OnScreenStickElement` | なし |
| `UnityKits.Input.R3` | `Unity/Runtime/R3/` | `InputButton`・`InputValue<T>`・`InputService`・`InputDevices`・`InputAdjustments`・`InputBindings`・`InputHints`・`InputSession`・`OnScreenStickElement` の R3 `Observable` 拡張 | `UNITYKITS_INPUT_R3` |
| `UnityKits.Input.VContainer` | `Unity/Runtime/VContainer/` | `RegisterInput` / `RegisterInputAsset` / `RegisterInputSession` の Fluent DI 登録 | `UNITYKITS_INPUT_VCONTAINER` |
| `UnityKits.Input.Debug` | `Unity/Runtime/Debug/` | `BindDebug` による `InputService` / `InputSession` のスナップショット観測と一括抑止トグル | `UNITYKITS_INPUT_DEBUG` |
| `UnityKits.Input.Navigation` | `Unity/Runtime/Navigation/` | `BindBackNavigation` による画面優先・シーン後続の戻る入力連携 | `UNITYKITS_INPUT_NAVIGATION` |

## 使い方

### 構築

```csharp
using UnityKits.Input;

using var input = InputService
    .FromTemplate(actionsTemplate) // または InputService.FromAsset(actions.asset)
    .WithPlayerPrefsStore()
    .WithPlayerPrefsAdjustmentStore()
    .WithLogger(logger)
    .LoadBindings()
    .LoadAdjustments()
    .WithInitialMap("Player")
    .WithOverlayMap("Overlay")
    .Build();
```

既存 4 引数コンストラクタ `new InputService(asset, bindingStore, ownsAsset, logger)` も最小形として維持している。新機能の設定は `InputServiceBuilder` 経由で指定する。

### ポーリング読み取りと C# イベント購読

```csharp
var move = input.GetValue<Vector2>(actions.Player.Move, InputAdjustmentRole.Move);
var look = input.GetValue<Vector2>(actions.Player.Look, InputAdjustmentRole.Look);
var jump = input.GetButton(actions.Player.Jump);

jump.OnPerformed(PerformJump, destroyCancellationToken);

// ホットパス（ゼロアロケーション）
Vector2 moveDir = move.Read();
Vector2 lookDelta = look.Read();
Vector2 rawLook = look.ReadRaw();
if (jump.WasPressedThisFrame || jump.IsActive)
    PerformJump();
```

### ローカルマルチプレイとデバイス管理

`InputSession` がプレイヤーごとの `InputService` とデバイス割り当てを独立管理する。既定のスロット数は 4 だが、パッケージ側に固定の人数上限はなく、`WithMaxPlayers` で 1 人以上の任意の人数を指定できる。プラットフォームや接続デバイス側の実上限は外部制約として扱う。

```csharp
using var session = InputSession
    .FromTemplate(actionsTemplate)
    .WithMaxPlayers(6)
    .WithKeyboardMousePolicy(KeyboardMousePolicy.SinglePlayerPair)
    .WithReconnectPolicy(DeviceReconnectPolicy.ClaimNextUnpairedForLostPlayer)
    .ConfigurePlayer((builder, playerIndex) => builder.WithInitialMap("Player"))
    .Build();

using var joining = session.EnableJoining();
using var suppressAll = session.SuppressAll();
```

単一プレイヤー用途では `input.Devices` から `ActiveDevice`・`ActiveDeviceFamily`・`ActiveControlScheme` の参照や `SetMotorSpeeds` / `StopHaptics` によるハプティクス制御を行える。

### 入力調整と永続化

`input.Adjustments` でスティック・ポインタ・トリガー・AimContext・Hold/Toggle・振動設定をプレイヤー単位で管理する。値変更時はメモリ上へ即時反映して `Changed` を発火し、`Save()` 呼び出し時にのみ `IInputAdjustmentStore` へ保存する。`ExportSnapshot()` と `ApplySnapshot(...)` を使えば `SaveData` 等へ疎結合に保存できる。

```csharp
input.Adjustments.LookStick = input.Adjustments.LookStick with
{
    InnerDeadzone = 0.08f,
    ResponseCurve = StickSettings.CurveClassic,
    SensitivityX = 1.4f,
    InvertY = true,
};
input.Adjustments.SetButtonMode(actions.Player.Aim, ButtonActivationMode.Toggle);
input.Adjustments.Save();
```

Unity 標準の `Gamepad` レイアウト既定の `StickDeadzoneProcessor` が有効な場合、パッケージ側の小さなインナーデッドゾーン設定が内側へ吸収されることがある。対象バインドへ `StickDeadzone(min=0,max=1)` を設定する構成を推奨する。

### 対話的リバインドとコンフィグ操作

```csharp
var result = await input.Bindings
    .Rebind(actions.Player.Jump, bindingIndex)
    .WithConflictScope(RebindConflictScope.SameActionMap)
    .WithConflictResolution(RebindConflictResolution.Swap)
    .AllowScrollWheelDirections()
    .CancelWith("<Keyboard>/escape")
    .SuppressInput(true)
    .StartAsync(destroyCancellationToken);
```

個別アクションのバインド編集には `GetBindingSlotCount`・`GetBindingSlots`・`TryGetBindingSlot`・`Unbind`・`SetBinding`・`Swap`・`ResetAction`・`ResetScheme`・`BeginBatch` を提供する。

### コンテキスト依存の操作ヒント解決

`input.Hints` はアクティブデバイスとバインド変更に追随して `InputHint` をキャッシュ返却する。パッケージ側は `DisplayText`・決定論的 `GlyphKey`・複合バインド分解までを担当し、スプライト紐づけと UI 描画はアプリ側で行う。

```csharp
InputHint jumpHint = input.Hints.GetHint(jump);
string label = jumpHint.DisplayText;
```

### Navigation との戻る入力連携

```csharp
using UnityKits.Input.Navigation;

using var backBinding = input.BindBackNavigation("UI", "Cancel", screenNavigator, sceneNavigator);
```

`BackInputRouter` は Pure C# コア `UnityKits.Input.Core` で単独利用できる。Unity 側では `InputButton.BindBackRouter(router)` で接続できる。

### オンスクリーンスティック

```csharp
using UnityKits.Input.OnScreenControls;

var stick = new OnScreenStickElement
{
    Mode = OnScreenStickMode.Floating,
    MovementRange = 64f,
};
rootVisualElement.Add(stick);

using var stickBinding = stick.BindToInputSystem();
```

仮想デバイスは `OnScreen` usage で識別され、`InputSession` の自動参加対象から除外される。またアクティブデバイス判定では `InputDeviceFamily.Touch` として扱い、入力調整の二重適用を避けるためパススルーする。`Assigned` モードで仮想デバイスを利用する場合は単一プレイヤーへ明示ペアリングして使用する。

### R3 / VContainer / Debug 任意アダプタ

```csharp
// R3
jump.ObservePerformed().Subscribe(_ => PerformJump()).AddTo(disposables);
input.Hints.ObserveHint(jump).Subscribe(UpdatePrompt).AddTo(disposables);
session.ObservePlayerJoined().Subscribe(OnJoined).AddTo(disposables);

// VContainer
builder.RegisterInput(actionsTemplate)
    .WithPlayerPrefsStore()
    .WithPlayerPrefsAdjustmentStore()
    .LoadBindings()
    .LoadAdjustments()
    .WithInitialMap("Player");

builder.RegisterInputSession(actionsTemplate)
    .WithMaxPlayers(6);

// Debug
using var debugBinding = input.BindDebug(signalHost);
using var sessionDebugBinding = session.BindDebug(signalHost);
```

## 0.5.0 の破壊的変更と移行形

互換シムは残さない。

| 対象 | 変更内容 | 移行形 |
|---|---|---|
| `RebindOptions.Default` / `InputBindings.RebindAsync` / `Rebind().StartAsync()` | 競合走査の既定範囲を `EntireAsset` から `SameActionMap` へ変更 | マップ横断競合検出が必要な箇所のみ `WithConflictScope(RebindConflictScope.EntireAsset)` を明示する |
| `InputBindings.FindConflict` | 既定スコープを `SameActionMap` へ変更し、末尾に任意引数 `RebindConflictScope` を追加 | マップ横断が必要な箇所は `RebindConflictScope.EntireAsset` を明示し、その他は再コンパイルする |
| `InputService.GetButton` / `TryGetButton` / `GetValue<T>` / `TryGetValue<T>` | 末尾に任意引数 `InputAdjustmentRole? role = null` を追加 | ソース互換は維持されるため再コンパイルで移行する |
| `RebindResult.Completed` | `InputBindingConflict? ResolvedConflict` プロパティを追加 | 位置分解は維持される。`Swap` / `Overwrite` 時の `record` 等価比較や文字列比較テストのみ更新する |

## テスト・ベンチマーク

```bash
# Pure C# コアテスト
dotnet test packages/Input/Input.slnx

# Unity EditMode テスト（4 アセンブリ）
bash tools/check-unity-tests.sh --platform EditMode \
  --assembly UnityKits.Input.Tests.EditMode \
  --assembly UnityKits.Input.Debug.Tests.EditMode \
  --assembly UnityKits.Input.VContainer.Tests.EditMode \
  --assembly UnityKits.Input.OnScreenControls.Tests.EditMode

# Unity PlayMode テスト（5 アセンブリ）
bash tools/check-unity-tests.sh --platform PlayMode \
  --assembly UnityKits.Input.Tests.PlayMode \
  --assembly UnityKits.Input.R3.Tests.PlayMode \
  --assembly UnityKits.Input.Navigation.Tests.PlayMode \
  --assembly UnityKits.Input.OnScreenControls.Tests.PlayMode \
  --assembly UnityKits.Input.OnScreenControls.R3.Tests.PlayMode

# ベンチマーク
dotnet run -c Release --project packages/Input/benchmarks/UnityKits.Input.Benchmarks/UnityKits.Input.Benchmarks.csproj -- --filter "*"
```
