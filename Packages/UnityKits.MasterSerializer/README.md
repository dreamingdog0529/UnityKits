# UnityKits MasterSerializer

MasterSerializer の Unity 向け連携パッケージ。

## 概要

Runtime では Addressables からマスタデータバイナリを読み込み、`MemoryDatabase` へ渡す `MasterDataProvider<TDatabase>` を提供する。Editor では `MasterDataImporter` と専用のインポーターウィンドウを通じて、CSV または Google Sheets からのテンプレート同期、検証、バイナリビルド、Addressables 登録、CLI 向け `master-schema.json` の出力を行う。

## 入れ方

先に NuGetForUnity で `UnityKits.MasterSerializer` 0.3.0 と利用するストアのパッケージを入れる。そのあと UPM で本パッケージを追加する。

```json
"com.dreamingdog0529.masterserializer": "https://github.com/dreamingdog0529/UnityKits.git?path=/Packages/UnityKits.MasterSerializer"
```

Google Sheets を使うプロジェクトでは、`UnityKits.MasterSerializer.GoogleSheets` 0.3.0 を入れたうえで Scripting Define Symbols に `MASTERSERIALIZER_GOOGLE_SHEETS` を追加する。

## 主な型

### Runtime

名前空間は `UnityKits.MasterSerializer.Unity`。

- `MasterDataProvider<TDatabase>` — Addressables からバイナリを読み込み、構築後にハンドルを解放するローダー
- `MasterDataRuntimeSettings` — Addressables アドレスを保持する ScriptableObject。Create メニューは `MasterSerializer/Runtime Settings`
- `MasterDataLoadException` — 未ロード参照やロード失敗時の例外

### Editor

名前空間は `UnityKits.MasterSerializer.Editor`。

- `IMasterTableRegistryProvider` — ホスト側が実装するテーブルレジストリとビルダーの提供口。プロジェクト内に厳密に 1 つだけ配置する
- `MasterDataImporter` — 同期・検証・ビルド・マニフェスト出力を担うインポーター
- `MasterDataImportSettings` — ストア種別や出力先を保持する ScriptableObject。Create メニューは `MasterSerializer/Import Settings`
- `MasterNamespaceEntry` — 名前空間とスプレッドシート ID の対応項目
- `MasterStoreKind` — ストア種別の列挙型

ウィンドウは `Tools/MasterSerializer/Master Data Importer` から開く。
