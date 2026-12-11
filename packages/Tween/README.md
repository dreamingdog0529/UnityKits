# UnityKits.Tween

Pure C# コアの上に Unity アダプタと Godot アダプタを備えた、短く安全な補間アニメーション向けトゥイーンパッケージ。

## パッケージ構成

| レイヤ | プロジェクト / パッケージ | 役割 |
| --- | --- | --- |
| Pure C# コア | `packages/Tween/src/UnityKits.Tween/UnityKits.Tween.csproj` | `TweenRunner`・`TweenHandle`・`TweenSequence`・イージングを提供するエンジン非依存コア |
| Unity アダプタ | `packages/Tween/Unity/` | Unity 6000.6 向け UPM パッケージ。Transform・UI Toolkit・マテリアル向けバインディングと `PlayerLoop` 駆動を統合 |
| Godot アダプタ | `packages/Tween/Godot/UnityKits.Tween.Godot.csproj` | Godot 4 .NET 向けアダプタ。`GodotTweenDriverNode`・`TweenRunnerGodotExtensions` と `Node2D`・`Node3D`・`CanvasItem`・`Control` 向けバインディングを提供 |

## 主な特徴

- **即開始ハンドルチェーン**: `TweenHandle` は `.Play()` の書き忘れを防ぎ、初回 `Tick` まで設定を安全に反映する。
- **定常 0 アロケーション**: 型別フラット配列ストレージ、世代番号付き `readonly struct` ハンドル、組み込みターゲットの enum ディスパッチ、待機ソースプールで構成する。
- **スロット置換の標準内蔵**: `.ReplacePrevious()` で同一対象・同一プロパティの前回トゥイーンを自動キャンセルまたは完了する。`Tween.ForTarget(target)` で対象単位の一括制御と全待機を行う。
- **安全なライフサイクル**: Unity では `UnityEngine.Object` 破棄時の自動キャンセル、`VisualElement` の `CancelOnDetach()`、`PlayerLoop` 駆動、Domain Reload Disabled / CoreCLR に対応する。Godot では `GodotTweenDriverNode` によりアクティブ件数 0 の間はフレーム更新を自動停止する。
- **シーケンス・非同期待機**: `Tween.Sequence()` の `Append`・`Join`・`AppendInterval`・`AppendCallback` に加え、`await handle`、`ToValueTask(ct)`、`ToAwaitable(ct)` に対応する。

## 導入

### Unity UPM

`Packages/manifest.json` に Git URL を追加する。

```json
"com.dreamingdog0529.tween": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Tween/Unity"
```

### Godot 4 .NET

Godot プロジェクトの `.csproj` から `UnityKits.Tween.Godot.csproj` を参照する。ビルド時にリポジトリ直下の `.local-feed` へ NuGet パッケージも生成されるため、ローカルフィード経由でも導入できる。

```xml
<ItemGroup>
  <ProjectReference Include="path/to/packages/Tween/Godot/UnityKits.Tween.Godot.csproj" />
</ItemGroup>
```

## 使い方

### Unity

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

### Godot

`TweenRunnerGodotExtensions.AttachToNode` で `TweenRunner` をホストノードへ接続し、`Node2D`・`Node3D`・`CanvasItem`・`Control` の拡張メソッドで補間を開始する。

```csharp
using System;
using Godot;
using UnityKits.Tween;

public sealed partial class AnimatedPanel : Control
{
    private TweenRunner? _runner;
    private IDisposable? _driverHandle;

    public override void _Ready()
    {
        _runner = new TweenRunner();
        _driverHandle = _runner.AttachToNode(this);

        this.TweenPosition(new Vector2(200f, 120f), 0.3f, _runner)
            .SetEase(Ease.OutCubic)
            .ReplacePrevious();

        this.TweenModulateAlpha(0.5f, 0.25f, _runner)
            .SetEase(Ease.InOutQuad);
    }

    public override void _ExitTree()
    {
        _driverHandle?.Dispose();
        _runner?.Dispose();
    }
}
```

## 必須依存と本体統合機能

Unity UPM パッケージは `com.dreamingdog0529.core` に必須依存する。`UnityKits.Time.TimeChannel` 連携の `handle.WithTimeChannel(channel)` は `UnityKits.Tween` 本体アセンブリに標準統合する。

## 任意アダプタ

対象パッケージ導入時に `versionDefines` で自動有効化する。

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
