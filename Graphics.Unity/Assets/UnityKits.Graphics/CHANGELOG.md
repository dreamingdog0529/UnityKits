# Changelog

## [0.3.0] - 2026-11-29

### Added

- `IGraphicsDisplaySource` と、それを受け取る `GraphicsService` の
  コンストラクタを追加しました。表示状態の取得元を差し替えられます。

### Fixed

- 初期の解像度が、ディスプレイ解像度（`Screen.currentResolution`）ではなく
  実際のウィンドウ寸法で初期化されるようになりました。ウィンドウ表示で
  フルスクリーンへ切り替えたときに、ウィンドウがデスクトップ解像度へ
  広がることがなくなります。
- `AvailableResolutions` と `QualityLevelNames` が、裏付けの `List` へ
  キャストして書き換えられない読み取り専用のコレクションを返すように
  なりました。

## [0.2.0] - 2026-11-29

### Changed

- `IGraphicsApplier` と、適用部分を差し替える `GraphicsService` の
  コンストラクタを公開しました。利用側のテストなどからも差し替えられます。

## [0.1.0] - 2026-11-29

### Added

- `IGraphicsService` / `GraphicsService`: 解像度、表示モード、画質レベル、
  VSync、フレームレート上限の保持と適用を行うサービス。適用部分は
  `IGraphicsApplier` で差し替えられます。
