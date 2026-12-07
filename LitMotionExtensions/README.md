# UnityKits.LitMotionExtensions

LitMotion v2 向けのスロット置換・対象単位制御・R3 / VContainer / Debug 連携を担うパッケージ（Unity 6000.6 以降）。

## 概要

トゥイーンエンジン本体は LitMotion v2 (`com.annulusgames.lit-motion`) を利用し、本パッケージは次のレイヤ構成（UnityKits v2 + Fluent 標準形）で提供する。

- **Pure C# コア（`UnityKits.LitMotionExtensions`）**: 外部依存ゼロ。`MotionProperty`、`ReplaceBehavior`、`MotionSlotRegistry<TTargetKey, THandle, TAdapter>`、C# `event`（`MotionRegistered` / `MotionReplaced` / `MotionStopped` / `EntryCountChanged`）、Pure C# `ValueTask` 待機（`WaitUntilSlotStoppedAsync`）を提供。
- **Unity / LitMotion 層（`UnityKits.LitMotionExtensions.Unity`）**: `MotionRegistry`（共有 `Default` ＋ 独立生成 `MotionRegistry.Create()...Build()`）、値型 Fluent スコープ `MotionTargetScope`（`ForTarget(target)`）、`MotionHandle.ReplacePrevious(...)`、`ValueTask` 待機（`WaitAsync` / `WaitAllAsync`）。
- **任意アダプタ（`versionDefines` で自動有効化）**:
  - `UnityKits.LitMotionExtensions.R3`（`UNITYKITS_LITMOTIONEXTENSIONS_R3`）: `ObserveMotionRegistered` / `ObserveMotionReplaced` / `ObserveMotionStopped` / `ObserveEntryCount`
  - `UnityKits.LitMotionExtensions.VContainer`（`UNITYKITS_LITMOTIONEXTENSIONS_VCONTAINER`）: `builder.RegisterMotionRegistry()` の Fluent 登録（スコープ破棄時にアクティブモーションを自動キャンセル）
  - `UnityKits.LitMotionExtensions.Debug`（`UNITYKITS_LITMOTIONEXTENSIONS_DEBUG`）: `registry.BindDebug(hub)` によるライブ統計スナップショットと `sweep` / `cancelAll` / `completeAll` コントロール

## 入れ方

UPM で導入する（バージョン `0.4.0`、Unity `6000.6` 以上）。

```json
"com.dreamingdog0529.litmotionextensions": "https://github.com/dreamingdog0529/UnityKits.git?path=/LitMotionExtensions/Unity"
```

## 使い方

### 1. 前回モーションの置換（ゼロアロケーション）

```csharp
using LitMotion;
using LitMotion.Extensions;
using UnityEngine;
using UnityKits.LitMotionExtensions;

// 既定は前回モーションを同期キャンセルして置換
MotionHandle handle = LMotion
    .Create(transform.localScale, Vector3.one * 1.2f, 0.3f)
    .WithEase(Ease.OutQuad)
    .BindToLocalScale(transform)
    .ReplacePrevious(transform, MotionProperty.LocalScale)
    .AddTo(transform);

// 前回モーションを最終状態へスナップ完了させてから置換
LMotion
    .Create(0f, 1f, 0.2f)
    .BindToAlpha(canvasGroup)
    .ReplacePrevious(canvasGroup, MotionProperty.Alpha, ReplaceBehavior.Complete);
```

組み込み `MotionProperty` は 10 種類を用意している：`Position` / `LocalPosition` / `Rotation` / `LocalRotation` / `LocalScale` / `AnchoredPosition` / `SizeDelta` / `Alpha` / `Color` / `FillAmount`。カスタムプロパティは `MotionProperty.Create(nameof(Dissolve))` を `static readonly` フィールドに保持して使う。

### 2. 対象単位の Fluent 制御・非同期待機

```csharp
// 値型スコープ（ゼロアロケーション）で対象上のモーションを制御
MotionRegistry.Default
    .ForTarget(transform)
    .Cancel(MotionProperty.Position)
    .Complete(MotionProperty.LocalScale);

// 対象上のアクティブモーション全完了を ValueTask で待機
await MotionRegistry.Default.ForTarget(transform).WaitAllAsync(destroyCancellationToken);
```

### 3. 独立レジストリ・VContainer / R3 / Debug 連携

```csharp
// VContainer 登録（スコープ破棄時に自動 Dispose）
builder.RegisterMotionRegistry(Lifetime.Scoped)
    .WithInitialSweepThreshold(32)
    .WithMaxReentrancyDepth(16);

// R3 購読（未購読時コスト 0）
registry.ObserveMotionReplaced().Subscribe(e => { ... }).AddTo(disposables);
registry.ObserveEntryCount().Subscribe(count => { ... }).AddTo(disposables);

// DebugHub 連携
registry.BindDebug(debugHub).AddTo(disposables);
```

## 振る舞いと契約

- `ReplacePrevious` は、同一の対象とプロパティに登録されているアクティブな前回モーションを同期的にキャンセル（または `ReplaceBehavior.Complete` 指定時は完了）し、新しいハンドルを登録する。
- LitMotion v2 の `WithImmediateBind(true)`（既定）が有効な場合、新しいモーションの初期値が即時適用された後に前回モーションの停止コールバックが走る。
- `target` が C# `null` の場合は `ArgumentNullException`、`property` が既定値の場合は `ArgumentException` を送出する。
- `target` がネイティブ破棄済みの場合、または渡したハンドルが非アクティブな場合は既存エントリを停止・削除し、新しいハンドルは登録しない。
- `OnCancel` / `OnComplete` からの再入呼び出しは最外側の最新呼び出しが優先され、再入上限を超えると `InvalidOperationException` を送出する。
- 共有 `MotionRegistry.Default` はプレイモード開始時の `RuntimeInitializeLoadType.SubsystemRegistration` で初期化される。`MotionProperty` の採番と名前テーブルは Domain Reload Disabled 環境との整合のためリセットしない。
