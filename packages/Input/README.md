# Input

Unity Input System のアセット管理、マップ切替、ポーリング読み取り、イベント購読、リバインド、戻る入力ルーティング、オンスクリーン操作を統合するパッケージ。

## 概要

`InputActionAsset` の所有と破棄、スコープスタックによるアクションマップ切替、ゼロアロケーションのポーリング読み取りハンドル、破棄安全な C# イベント購読、`ValueTask<RebindResult>` ベースのインタラクティブリバインド、優先度付き戻る入力ルータ（`BackInputRouter`）を提供する。バージョンは `0.4.0`（Unity `6000.6` 対応、v2 + Fluent 標準形）。

コアの必須依存は `com.unity.inputsystem` と `Microsoft.Extensions.Logging.Abstractions` のみで、`UniTask`・`R3`・`VContainer`・`MessagePipe` への必須依存はない。オンスクリーンスティックはコア `UnityKits.Input`（R3 拡張は `UnityKits.Input.R3`）へ統合し、外部パッケージ依存のある R3・VContainer・Debug・Navigation のみを `Unity/Runtime/<Adapter>/` 配下の任意アダプタ（`autoReferenced: true`、`versionDefines` 自動有効化）として分離している。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.input": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Input/Unity"
```

### 事前コンパイル DLL の導入前提

Unity プロジェクト側（NuGetForUnity 等）に以下の事前コンパイル DLL が配置されている必要がある。

- コア必須: `Microsoft.Extensions.Logging.Abstractions.dll`
- R3 アダプタ有効時（`UNITYKITS_INPUT_R3`）: `R3.dll`
- Debug アダプタ有効時（`UNITYKITS_INPUT_DEBUG`）: `System.Text.Json.dll`

## アセンブリ構成

| アセンブリ | 配置 | 役割 | `defineConstraints` |
|---|---|---|---|
| `UnityKits.Input` | `Unity/Runtime/` | コア：`InputService`・`InputServiceBuilder`・`InputButton`・`InputValue<T>`・`InputBindings`・`RebindBuilder`・`BackInputRouter`・`OnScreenStickElement` | なし |
| `UnityKits.Input.R3` | `Unity/Runtime/R3/` | `ObserveStarted` / `ObservePerformed` / `ObserveCanceled` / `ObserveActiveMapsChanged` / `ObserveIsSuppressed` / `ObserveBindingsChanged` / `ObserveIsRebinding` / `ObserveValue` / `ObserveIsPressed` | `UNITYKITS_INPUT_R3` |
| `UnityKits.Input.VContainer` | `Unity/Runtime/VContainer/` | `builder.RegisterInput(template)` / `RegisterInputAsset(asset)` の Fluent DI 登録 | `UNITYKITS_INPUT_VCONTAINER` |
| `UnityKits.Input.Debug` | `Unity/Runtime/Debug/` | `input.BindDebug(host)` によるアクティブマップ・抑止・リバインド・上書き数の観測と操作 | `UNITYKITS_INPUT_DEBUG` |
| `UnityKits.Input.Navigation` | `Unity/Runtime/Navigation/` | `BindBackNavigation` / `RegisterScreenNavigator` / `RegisterSceneNavigator` を提供し、画面を先に閉じて未消費時のみシーンを戻す | `UNITYKITS_INPUT_NAVIGATION` |

## 使い方

### 構築（Fluent Builder）

```csharp
using UnityKits.Input;

using var input = InputService
    .FromTemplate(actionsTemplate) // または InputService.FromAsset(actions.asset)
    .WithPlayerPrefsStore()
    .WithLogger(logger)
    .LoadBindings()
    .WithInitialMap("Player")
    .WithOverlayMap("Overlay")
    .Build();
```

既存コンストラクタ `new InputService(asset, bindingStore, ownsAsset, logger)` も最小形として利用できる。

### ポーリング読み取りと C# イベント購読

```csharp
var move = input.GetValue<Vector2>(actions.Player.Move);
var jump = input.GetButton(actions.Player.Jump);

jump.OnPerformed(PerformJump, destroyCancellationToken);

// ホットパス（ゼロアロケーション）
Vector2 dir = move.Read();
if (jump.WasPressedThisFrame)
    PerformJump();
```

### 対話的リバインド（`RebindBuilder` -> `ValueTask<RebindResult>`）

```csharp
var result = await input.Bindings
    .Rebind(actions.Player.Jump, bindingIndex)
    .CancelWith("<Keyboard>/escape")
    .Exclude("<Mouse>/position") // RebindOptions.Default の既定除外（<Pointer>/position, <Pointer>/delta, <Mouse>/scroll）に追加
    .SuppressInput(true)
    .StartAsync(destroyCancellationToken);
```

### Navigation との戻る入力連携

```csharp
using UnityKits.Input.Navigation;

// 画面を先に閉じ、画面側で消費されなければシーンを戻す（遷移中の多重入力は自動抑止）
using var backBinding = input.BindBackNavigation("UI", "Cancel", screenNavigator, sceneNavigator);
```

`BackInputRouter`（`ScreenPriority = 100` > `ScenePriority = 0`、同一優先度内 LIFO、再入抑止）は Pure C# コア（`UnityKits.Input.Core`）で単独利用できる。Unity 側では `InputButton.BindBackRouter(router)` で `InputButton` の `Performed` 入力を `BackInputRouter` へ接続できる。

### オンスクリーンスティック（`OnScreenStickElement`）

```csharp
using UnityKits.Input.OnScreenControls;

var stick = new OnScreenStickElement
{
    Mode = OnScreenStickMode.Floating,
    MovementRange = 64f,
};
rootVisualElement.Add(stick);

// 仮想ゲームパッドへ出力（Input System の <Gamepad>/leftStick へ連携）
using var stickBinding = stick.BindToInputSystem();
```

R3 拡張（`ObserveValue` / `ObserveIsPressed`）は `UnityKits.Input.OnScreenControls.R3` 名前空間で提供される。

```csharp
using R3;
using UnityKits.Input.OnScreenControls.R3;

stick.ObserveValue().Subscribe(v => Move(v)).AddTo(disposables);
stick.ObserveIsPressed().Subscribe(p => SetPressed(p)).AddTo(disposables);
```

### R3 / VContainer / Debug 任意アダプタ

```csharp
// R3 (UnityKits.Input.R3)
jump.ObservePerformed().Subscribe(_ => PerformJump()).AddTo(disposables);
input.ObserveIsSuppressed().Subscribe(s => UpdateUi(s)).AddTo(disposables);

// VContainer (UnityKits.Input.VContainer)
builder.RegisterInput(actionsTemplate)
    .WithPlayerPrefsStore()
    .LoadBindings()
    .WithInitialMap("Player");

// Debug (UnityKits.Input.Debug)
using var debugBinding = input.BindDebug(signalHost);
```

## テスト・ベンチマーク

```bash
# Pure C# コアテスト (.NET 10)
dotnet test packages/Input/Input.slnx

# ベンチマーク
dotnet run -c Release --project packages/Input/benchmarks/UnityKits.Input.Benchmarks/UnityKits.Input.Benchmarks.csproj -- --filter "*"
```
