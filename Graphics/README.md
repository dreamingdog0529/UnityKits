# UnityKits.Graphics

外部依存ゼロの Pure C# コアと任意アダプタ（Unity / R3 / VContainer / Debug）で、解像度・リフレッシュレート・フルスクリーンモード・画質レベル・VSync カウント・目標フレームレートを管理するパッケージ。

## 概要

- **Pure C# コア（`UnityKits.Graphics`）**: `UnityEngine` / `R3` / `VContainer` / `UniTask` への必須依存なし。状態は同期プロパティと標準 C# `event Action<T>` で公開し、設定系メソッドは Fluent API でチェーンできる。
- **任意アダプタ**: `Unity`（`Screen` / `QualitySettings` / `Application` 適用・読み取り）、`R3`（`Observe*` 拡張）、`VContainer`（`RegisterGraphics()`）、`Debug`（`BindDebug(...)`）を `versionDefines` で自動有効化する。
- **バッチ適用 & スナップショット**: `BeginBatch()` により複数の設定変更を 1 回の表示モード切替に集約でき、`CaptureSnapshot()` / `ApplySnapshot(...)` で保存・復元やプリセット切替を簡潔に扱える。

## 入れ方

UPM で導入する。バージョンは `0.3.0`（Unity `6000.6` 対応、必須依存なし）。

```json
"com.dreamingdog0529.graphics": "https://github.com/dreamingdog0529/UnityKits.git?path=/Graphics/Unity"
```

## アセンブリ構成

| アセンブリ | 配置 | 用途 | 有効化条件 |
|---|---|---|---|
| `UnityKits.Graphics` | `Unity/Runtime/` | Pure C# コア（値型・継ぎ目・`GraphicsService`・ビルダー） | 常時 |
| `UnityKits.Graphics.Unity` | `Unity/Runtime/Unity/` | Unity 6000.6 表示 API 実装・変換ヘルパー・`UnityGraphics` | 常時 |
| `UnityKits.Graphics.R3` | `Unity/Runtime/R3/` | `Observe*` 拡張メソッド群 | `com.cysharp.r3` 導入時 |
| `UnityKits.Graphics.VContainer` | `Unity/Runtime/VContainer/` | `builder.RegisterGraphics()` Fluent 登録 | `jp.hadashikick.vcontainer` 導入時 |
| `UnityKits.Graphics.Debug` | `Unity/Runtime/Debug/` | `graphics.BindDebug(hub)` ライブ観測・操作 | `com.dreamingdog0529.debug` 導入時 |

## 使い方

```csharp
using UnityKits.Graphics;
using UnityKits.Graphics.Unity;

// 1. 生成（Unity ランタイム）
var graphics = UnityGraphics.CreateService();

// 2. Fluent API で即時適用
graphics
    .SetResolution(1920, 1080)
    .SetFullScreenMode(DisplayFullScreenMode.FullScreenWindow)
    .SetQualityLevel(2)
    .SetVSyncCount(1)
    .SetTargetFrameRate(120);

// 3. バッチ適用（解像度と表示モード変更を 1 回の Screen.SetResolution に集約）
using (graphics.BeginBatch())
{
    graphics
        .SetResolution(2560, 1440)
        .SetFullScreen(true)
        .SetVSyncEnabled(false)
        .SetTargetFrameRate(144);
}

// 4. スナップショット保存・復元
var saved = graphics.CaptureSnapshot();
graphics.ApplySnapshot(saved.WithTargetFrameRate(60));

// 5. C# イベント購読（コア・R3 非依存）
graphics.ResolutionChanged += res => { /* ... */ };

// 6. R3 任意アダプタ（com.cysharp.r3 導入時）
// graphics.ObserveResolution().Subscribe(res => { ... }).AddTo(disposables);

// 7. VContainer 任意アダプタ（jp.hadashikick.vcontainer 導入時）
// builder.RegisterGraphics()
//     .WithPreferredFullScreenMode(DisplayFullScreenMode.FullScreenWindow)
//     .Configure(g => g.SetVSyncEnabled(true));
```
