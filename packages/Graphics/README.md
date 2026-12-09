# UnityKits.Graphics

解像度・リフレッシュレート・フルスクリーンモード・画質レベル・VSync カウント・目標フレームレートを管理する Unity パッケージ。

## 概要

- **単一コア（`UnityKits.Graphics`）**: Unity 表示 API（`Screen` / `QualitySettings` / `Application`）実装とコア管理ロジックを単一アセンブリに統合。状態は同期プロパティと標準 C# `event Action<T>` で公開する。
- **任意アダプタ**: `R3`（`Observe*` 拡張）、`VContainer`（`RegisterGraphics()`）、`Debug`（`BindDebug(...)`）を `versionDefines` で自動有効化する。
- **バッチ適用 & スナップショット**: `BeginBatch()` により複数の設定変更を 1 回の表示モード切替に集約でき、`CaptureSnapshot()` / `ApplySnapshot(...)` で保存・復元やプリセット切替を簡潔に扱える。

## 入れ方

UPM で導入する。バージョンは `0.3.0`（Unity `6000.6` 対応、必須依存なし）。

```json
"com.dreamingdog0529.graphics": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Graphics/Unity"
```

## アセンブリ構成

| アセンブリ | 配置 | 用途 | 有効化条件 |
|---|---|---|---|
| `UnityKits.Graphics` | `Unity/Runtime/` | コア（値型・継ぎ目・`GraphicsService`・ビルダー・Unity 表示 API 実装） | 常時 |
| `UnityKits.Graphics.R3` | `Unity/Runtime/R3/` | `Observe*` 拡張メソッド群 | `com.cysharp.r3` 導入時 |
| `UnityKits.Graphics.VContainer` | `Unity/Runtime/VContainer/` | `builder.RegisterGraphics()` Fluent 登録 | `jp.hadashikick.vcontainer` 導入時 |
| `UnityKits.Graphics.Debug` | `Unity/Runtime/Debug/` | `graphics.BindDebug(host)` ライブ観測・操作 | `com.dreamingdog0529.debug` 導入時（`System.Text.Json` 利用可能環境前提） |

## 使い方

```csharp
using UnityKits.Graphics;

// 1. 生成（Unity ランタイム）
var graphics = new GraphicsService();

// 2. 即時適用
graphics.SetResolution(1920, 1080);
graphics.SetFullScreenMode(DisplayFullScreenMode.FullScreenWindow);
graphics.SetQualityLevel(2);
graphics.SetVSyncCount(1);
graphics.SetTargetFrameRate(120);

// 3. バッチ適用（解像度と表示モード変更を 1 回の Screen.SetResolution に集約）
using (graphics.BeginBatch())
{
    graphics.SetResolution(2560, 1440);
    graphics.SetFullScreen(true);
    graphics.SetVSyncEnabled(false);
    graphics.SetTargetFrameRate(144);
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
