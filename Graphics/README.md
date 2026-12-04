# UnityKits.Graphics

解像度、フルスクリーン、画質レベル、VSync、目標フレームレートを保持し、Unity の表示 API へ適用するパッケージ。

## 概要

表示設定の状態を R3 の `ReadOnlyReactiveProperty` で公開し、変更メソッドから Unity の表示設定へ即時適用する。設定値の保存と復元は呼び出し側が担う。

## 入れ方

UPM で導入する。バージョンは `0.2.0`。

```json
"com.dreamingdog0529.graphics": "https://github.com/dreamingdog0529/UnityKits.git?path=/Graphics/Unity"
```

依存は R3 のみ。

## 公開型

名前空間は `UnityKits.Graphics`。公開型は以下の 2 型のみ。

- `IGraphicsService` — 現在の表示設定と候補一覧の参照、および設定変更の契約
- `GraphicsService` — Unity の表示設定を読み取って適用する実装。使い終わったら `Dispose` で破棄する

## 型の関係

```mermaid
classDiagram
    class IGraphicsService {
        +SetResolution(width, height)
        +SetFullScreen(enabled)
        +SetQualityLevel(index)
        +SetVSyncEnabled(enabled)
        +SetTargetFrameRate(frameRate)
    }
    class GraphicsService
    class UnityDisplayApi["Unity 表示 API"]
    IGraphicsService <|.. GraphicsService
    GraphicsService ..> UnityDisplayApi : 即時適用
```

契約は `IGraphicsService` のみで、実装の `GraphicsService` が設定を Unity の表示 API へ即時適用する。

## 使い方

```csharp
using UnityKits.Graphics;

// 設定値の保存と復元はパッケージの担当外で、呼び出し側が担う
using var graphics = new GraphicsService();

// 変更はメソッドを呼んだ時点で Unity の表示設定へ即時適用される
graphics.SetResolution(1920, 1080);
graphics.SetFullScreen(true);
graphics.SetQualityLevel(2);
graphics.SetVSyncEnabled(true);
graphics.SetTargetFrameRate(60);
```

- `SetResolution` は幅・高さが 0 以下のとき `ArgumentOutOfRangeException` を送出する
- `SetQualityLevel` は有効な画質インデックス範囲へクランプする
- `SetTargetFrameRate` は `-1` 未満を無制限の `-1` へ正規化する
- `AvailableResolutions` と `QualityLevelNames` は書き換え不能な読み取り専用リストとして返す
