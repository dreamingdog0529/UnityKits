# UnityKits.Tween

Unity 6000.6 向けに、Transform・UI Toolkit (`VisualElement`)・コンポーネント・マテリアル・任意プロパティを短く安全に補間アニメーションさせるトゥイーンパッケージ。

## 主な特徴

- **即開始ハンドル (`TweenHandle`) チェーン**: `.Play()` の書き忘れを防ぎ、初回 `Tick` まで設定を安全に反映。
- **定常 0 アロケーション**: 型別フラット配列ストレージ＋世代番号付き `readonly struct` ハンドル＋組み込みターゲットの enum ディスパッチ＋待機ソースプール。
- **スロット置換の標準内蔵**: `.ReplacePrevious()` で同一対象・同一プロパティの前回トゥイーンを自動キャンセル／完了。`Tween.ForTarget(target)` で対象単位の一括制御・全待機。
- **安全なライフサイクル**: `UnityEngine.Object` 破棄時の自動キャンセル、`VisualElement` の `CancelOnDetach()`、`PlayerLoop` 駆動（`Update` / `PreLateUpdate` / `FixedUpdate`）、Domain Reload Disabled / CoreCLR 対応。
- **シーケンス・非同期待機**: `Tween.Sequence()`（`Append` / `Join` / `AppendInterval` / `AppendCallback`）、`await handle`、`ToValueTask(ct)`、`ToAwaitable(ct)`。

## 使い方

```csharp
using UnityEngine;
using UnityKits.Tween;

transform.TweenLocalScale(Vector3.one * 1.2f, 0.25f)
    .SetEase(Ease.OutBack)
    .ReplacePrevious();

await canvasGroup.TweenAlpha(0f, 0.3f)
    .SetEase(Ease.InQuad)
    .ToAwaitable(destroyCancellationToken);
```

## 必須依存と本体統合機能

`com.dreamingdog0529.core`（`UnityKits.Core`）に必須依存しており、`UnityKits.Time.TimeChannel` 連携（`handle.WithTimeChannel(channel)`）は `UnityKits.Tween` 本体アセンブリに標準統合されています。

## 任意アダプタ

対象パッケージ導入時に `versionDefines` で自動有効化されます。

| アセンブリ | 対象パッケージ | 主な API |
| --- | --- | --- |
| `UnityKits.Tween.UGUI` | `com.unity.ugui` | `Graphic.TweenColor/Alpha`, `Image.TweenFillAmount` |
| `UnityKits.Tween.R3` | `com.cysharp.r3` | `handle.AddTo(disposables)`, `handle.ObserveCompleted()` |
| `UnityKits.Tween.VContainer` | `jp.hadashikick.vcontainer` | `builder.RegisterTweenRunner(Lifetime.Scoped)` |
| `UnityKits.Tween.Debug` | `com.dreamingdog0529.debug` | `runner.BindDebug(host)` |

## テスト実行

```bash
dotnet test packages/Tween/Tween.slnx -c Release
```
