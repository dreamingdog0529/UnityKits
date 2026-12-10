# UnityKits.Localization

ICU MessageFormat・アセット分割ロード・キー定数自動生成・言語別フォント選択に対応した Unity 6000.6 向けローカライズ基盤パッケージ

## 主な機能

- **ICU MessageFormat 対応**: `Jeffijoe.MessageFormat` による複数形・序数・分岐・ネスト書式とロケール別フォーマッタキャッシュ
- **2 層アセット構造**: 原文アセット `TextSourceTable` と言語別翻訳アセット `TextTranslationTable` の分離管理
- **参照カウント付きテーブルロード**: `LoadTableAsync` による必要テーブルのみのロードと `TextTableScope.Dispose` による解放
- **フォールバック解決とロールバック付き言語切替**: BCP 47 親ロケール・明示フォールバック・既定フォールバック・原文への段階解決、および失敗時ロールバック保証付き `SetLocaleAsync`
- **言語別フォント選択とフォールバック**: `LocalizationSettings` での言語別 `FontAsset` / `Font`・フォールバックフォント設定と UI Toolkit `BindLocalizedFont` / `BindLocalizedText(..., applyLocaleFont: true)` による自動切替
- **キー定数自動生成と Editor 支援**: ドット区切りキーのネスト静的クラス `TextKey` 定数生成、ICU プレースホルダ整合性検証、翻訳雛形同期、JSON / RFC 4180 CSV 入出力、カスタム Inspector・Audit Window
- **任意アダプタ**: `UnityKits.AssetLoading` / `R3` / `VContainer` / `UnityKits.Debug` 連携を `versionDefines` ガードで自動有効化

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.localization": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Localization/Unity"
```

## 要件

- Unity 6000.6 以上
- NuGet パッケージ `MessageFormat`（`Jeffijoe.MessageFormat.dll`）
